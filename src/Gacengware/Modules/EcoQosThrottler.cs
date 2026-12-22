using System.Diagnostics;
using System.Runtime.InteropServices;
using Gacengware.Core;

namespace Gacengware.Modules;

public sealed record ProcessEntryInfo(int Pid, string ProcessName, DateTime CreationTimeUtc);

public interface IProcessThrottleBackend
{
    IReadOnlyList<ProcessEntryInfo> EnumerateProcesses();
    bool TryThrottle(int pid, out DateTime creationTimeUtc, out uint originalPriorityClass);
    bool TryRestore(int pid, DateTime expectedCreationTimeUtc, uint originalPriorityClass);
}

public sealed class LiveProcessThrottleBackend : IProcessThrottleBackend
{
    private const uint ProcessSetInformation = 0x0200;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    // Windows 11 Task Manager shows the green leaf Efficiency Mode icon for EcoQoS + IDLE_PRIORITY_CLASS.
    private const uint IdlePriorityClass = 0x00000040;
    private const int ProcessPowerThrottlingClass = 4;
    private const uint PowerThrottlingCurrentVersion = 1;
    private const uint PowerThrottlingExecutionSpeed = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime
    {
        public uint Low;
        public uint High;

        public readonly DateTime ToUtcDateTime()
        {
            long ticks = ((long)High << 32) | Low;
            return ticks <= 0 ? DateTime.MinValue : DateTime.FromFileTimeUtc(ticks);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessPowerThrottlingState
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(
        uint dwDesiredAccess,
        [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle,
        int dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetProcessTimes(
        IntPtr hProcess,
        out FileTime lpCreationTime,
        out FileTime lpExitTime,
        out FileTime lpKernelTime,
        out FileTime lpUserTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint GetPriorityClass(IntPtr hProcess);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetPriorityClass(IntPtr hProcess, uint dwPriorityClass);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessInformation(
        IntPtr hProcess,
        int processInformationClass,
        ref ProcessPowerThrottlingState processInformation,
        int processInformationSize);

    public IReadOnlyList<ProcessEntryInfo> EnumerateProcesses()
    {
        var list = new List<ProcessEntryInfo>();
        Process[] procs = Process.GetProcesses();
        foreach (Process p in procs)
        {
            try
            {
                DateTime startUtc = DateTime.MinValue;
                try
                {
                    startUtc = p.StartTime.ToUniversalTime();
                }
                catch
                {
                    // Protected process start time may be inaccessible.
                }

                list.Add(new ProcessEntryInfo(p.Id, p.ProcessName, startUtc));
            }
            catch
            {
                // Process may have exited during enumeration.
            }
            finally
            {
                p.Dispose();
            }
        }
        return list;
    }

    public bool TryThrottle(int pid, out DateTime creationTimeUtc, out uint originalPriorityClass)
    {
        creationTimeUtc = DateTime.MinValue;
        originalPriorityClass = 0;

        IntPtr hProcess = OpenProcess(ProcessSetInformation | ProcessQueryLimitedInformation, false, pid);
        if (hProcess == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            if (!GetProcessTimes(hProcess, out FileTime created, out _, out _, out _))
            {
                return false;
            }

            creationTimeUtc = created.ToUtcDateTime();
            originalPriorityClass = GetPriorityClass(hProcess);
            if (originalPriorityClass == 0)
            {
                return false;
            }

            bool prioOk = SetPriorityClass(hProcess, IdlePriorityClass);
            var ecoState = new ProcessPowerThrottlingState
            {
                Version = PowerThrottlingCurrentVersion,
                ControlMask = PowerThrottlingExecutionSpeed,
                StateMask = PowerThrottlingExecutionSpeed
            };
            bool ecoOk = SetProcessInformation(
                hProcess,
                ProcessPowerThrottlingClass,
                ref ecoState,
                Marshal.SizeOf<ProcessPowerThrottlingState>());

            return prioOk || ecoOk;
        }
        finally
        {
            CloseHandle(hProcess);
        }
    }

    public bool TryRestore(int pid, DateTime expectedCreationTimeUtc, uint originalPriorityClass)
    {
        IntPtr hProcess = OpenProcess(ProcessSetInformation | ProcessQueryLimitedInformation, false, pid);
        if (hProcess == IntPtr.Zero)
        {
            // Process already exited or inaccessible — treat as cleanly skipped.
            return true;
        }

        try
        {
            if (expectedCreationTimeUtc > DateTime.MinValue &&
                GetProcessTimes(hProcess, out FileTime created, out _, out _, out _))
            {
                DateTime actualCreationTimeUtc = created.ToUtcDateTime();
                if (Math.Abs((actualCreationTimeUtc - expectedCreationTimeUtc).TotalMilliseconds) >= 100)
                {
                    // PID was reused by a different process; do NOT touch it.
                    return true;
                }
            }

            var ecoOff = new ProcessPowerThrottlingState
            {
                Version = PowerThrottlingCurrentVersion,
                ControlMask = PowerThrottlingExecutionSpeed,
                StateMask = 0
            };
            _ = SetProcessInformation(
                hProcess,
                ProcessPowerThrottlingClass,
                ref ecoOff,
                Marshal.SizeOf<ProcessPowerThrottlingState>());

            if (originalPriorityClass != 0)
            {
                _ = SetPriorityClass(hProcess, originalPriorityClass);
            }

            return true;
        }
        finally
        {
            CloseHandle(hProcess);
        }
    }
}

public sealed class EcoQosThrottler : IOptimizationModule
{
    public static readonly HashSet<string> HardDenylist = new(StringComparer.OrdinalIgnoreCase)
    {
        "System",
        "Idle",
        "Registry",
        "smss",
        "csrss",
        "wininit",
        "winlogon",
        "services",
        "lsass",
        "svchost",
        "dwm",
        "explorer",
        "audiodg",
        "conhost",
        "fontdrvhost",
        "sihost",
        "ctfmon",
        "RuntimeBroker",
        "Gacengware",
        // Anti-cheat & game launchers/services
        "vgc",
        "vgk",
        "EasyAntiCheat",
        "EasyAntiCheat_EOS",
        "BEService",
        "BEDaisy",
        "FACEIT",
        "FACEITService",
        "steamservice"
    };

    private readonly IProcessThrottleBackend _backend;
    private readonly Logger _logger;

    public string ModuleId => ModuleIds.EcoQos;
    public string DisplayName => "EcoQoS Throttler";
    public bool RequiresAdmin => false;
    public bool IsAvailable => true;

    public EcoQosThrottler(IProcessThrottleBackend backend, Logger logger)
    {
        _backend = backend;
        _logger = logger;
    }

    public static bool IsProcessProtected(string processName, string? activeGameExecutable = null)
    {
        string normalized = ConfigManager.NormalizeExecutableName(processName);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return true;
        }

        if (HardDenylist.Contains(normalized))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(activeGameExecutable) &&
            !string.Equals(activeGameExecutable, "manual", StringComparison.OrdinalIgnoreCase))
        {
            string gameNorm = ConfigManager.NormalizeExecutableName(activeGameExecutable);
            if (string.Equals(normalized, gameNorm, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public ModuleResult CaptureBaseline(SessionContext context, SessionSnapshot snapshot) =>
        ModuleResult.Ok("EcoQoS baselines are recorded per throttled PID during Apply.");

    public ModuleResult Apply(SessionContext context, EffectiveProfile profile, SessionSnapshot snapshot)
    {
        if (!profile.EcoQos.Enabled)
        {
            return ModuleResult.Skip("EcoQoS disabled in profile.");
        }

        var targets = new HashSet<string>(
            profile.EcoQos.TargetProcesses.Select(ConfigManager.NormalizeExecutableName),
            StringComparer.OrdinalIgnoreCase);

        if (targets.Count == 0)
        {
            return ModuleResult.Skip("No target background processes configured.");
        }

        var excluded = new HashSet<string>(
            profile.EcoQos.ExcludedProcesses.Select(ConfigManager.NormalizeExecutableName),
            StringComparer.OrdinalIgnoreCase);

        int ownPid = Environment.ProcessId;
        var alreadyTracked = new HashSet<int>(snapshot.ThrottledProcesses.Select(p => p.Pid));
        int throttledCount = 0;

        foreach (ProcessEntryInfo proc in _backend.EnumerateProcesses())
        {
            if (proc.Pid == ownPid || proc.Pid <= 4 || alreadyTracked.Contains(proc.Pid))
            {
                continue;
            }

            string normName = ConfigManager.NormalizeExecutableName(proc.ProcessName);
            if (!targets.Contains(normName) || excluded.Contains(normName))
            {
                continue;
            }

            if (IsProcessProtected(normName, context.TriggerExecutable))
            {
                continue;
            }

            if (_backend.TryThrottle(proc.Pid, out DateTime createdUtc, out uint origPriority))
            {
                snapshot.ThrottledProcesses.Add(new ThrottledProcessEntry
                {
                    Pid = proc.Pid,
                    CreationTimeUtc = createdUtc,
                    OriginalPriorityClass = origPriority
                });
                alreadyTracked.Add(proc.Pid);
                throttledCount++;
            }
        }

        if (throttledCount > 0 && !snapshot.AppliedModules.Contains(ModuleId, StringComparer.OrdinalIgnoreCase))
        {
            snapshot.AppliedModules.Add(ModuleId);
        }

        return ModuleResult.Ok($"Throttled {throttledCount} background process(es) to EcoQoS.");
    }

    public ModuleResult OnFocusChanged(
        SessionContext context,
        bool isInForeground,
        EffectiveProfile profile,
        SessionSnapshot snapshot) =>
        ModuleResult.Skip("EcoQoS persists across Alt+Tab.");

    public ModuleResult Restore(SessionSnapshot snapshot)
    {
        if (snapshot.ThrottledProcesses.Count == 0)
        {
            return ModuleResult.Skip("No throttled processes to restore.");
        }

        int restored = 0;
        int failed = 0;
        foreach (ThrottledProcessEntry entry in snapshot.ThrottledProcesses)
        {
            if (_backend.TryRestore(entry.Pid, entry.CreationTimeUtc, entry.OriginalPriorityClass))
            {
                restored++;
            }
            else
            {
                failed++;
                _logger.Warn($"Failed to restore PID {entry.Pid} from EcoQoS.");
            }
        }

        return failed == 0
            ? ModuleResult.Ok($"Restored {restored} process(es) from EcoQoS.")
            : ModuleResult.Fail($"Restored {restored}, failed {failed} process(es).");
    }
}

using System.Runtime.InteropServices;
using Gacengware.Core;
using Microsoft.Win32;

namespace Gacengware.Modules;

public sealed record TimerResolutionInfo(
    uint Min100Ns,
    uint Max100Ns,
    uint Current100Ns,
    bool GlobalTimerRequestsEnabled);

public interface IPowerTimerBackend
{
    bool TryGetActiveScheme(out Guid schemeGuid);
    IReadOnlyList<Guid> EnumerateSchemes();
    bool TrySetActiveScheme(Guid schemeGuid);
    bool TryQueryTimerResolution(out TimerResolutionInfo info);
    bool TrySetTimerResolution(uint desired100Ns, bool enable, out uint current100Ns);
}

public sealed class LivePowerTimerBackend : IPowerTimerBackend
{
    private const uint ErrorSuccess = 0;
    private const uint AccessScheme = 16;
    private const int StatusTimerResolutionNotSet = unchecked((int)0xC0000245);

    [DllImport("powrprof.dll")]
    private static extern uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr activePolicyGuid);

    [DllImport("powrprof.dll")]
    private static extern uint PowerSetActiveScheme(IntPtr userRootPowerKey, ref Guid schemeGuid);

    [DllImport("powrprof.dll")]
    private static extern uint PowerEnumerate(
        IntPtr rootPowerKey,
        IntPtr schemeGuid,
        IntPtr subGroupOfPowerSettingsGuid,
        uint accessFlags,
        uint index,
        IntPtr buffer,
        ref uint bufferSize);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);

    [DllImport("ntdll.dll")]
    private static extern int NtQueryTimerResolution(
        out uint minimumResolution,
        out uint maximumResolution,
        out uint currentResolution);

    [DllImport("ntdll.dll")]
    private static extern int NtSetTimerResolution(
        uint desiredResolution,
        [MarshalAs(UnmanagedType.U1)] bool setResolution,
        out uint currentResolution);

    public bool TryGetActiveScheme(out Guid schemeGuid)
    {
        schemeGuid = Guid.Empty;
        IntPtr ptr = IntPtr.Zero;
        try
        {
            if (PowerGetActiveScheme(IntPtr.Zero, out ptr) != ErrorSuccess || ptr == IntPtr.Zero)
            {
                return false;
            }

            schemeGuid = Marshal.PtrToStructure<Guid>(ptr);
            return true;
        }
        finally
        {
            if (ptr != IntPtr.Zero)
            {
                LocalFree(ptr);
            }
        }
    }

    public IReadOnlyList<Guid> EnumerateSchemes()
    {
        var list = new List<Guid>();
        IntPtr buffer = Marshal.AllocHGlobal(16);
        try
        {
            for (uint index = 0; index < 32; index++)
            {
                uint size = 16;
                uint status = PowerEnumerate(
                    IntPtr.Zero,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    AccessScheme,
                    index,
                    buffer,
                    ref size);

                if (status != ErrorSuccess)
                {
                    break;
                }

                list.Add(Marshal.PtrToStructure<Guid>(buffer));
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return list;
    }

    public bool TrySetActiveScheme(Guid schemeGuid) =>
        PowerSetActiveScheme(IntPtr.Zero, ref schemeGuid) == ErrorSuccess;

    public bool TryQueryTimerResolution(out TimerResolutionInfo info)
    {
        info = new TimerResolutionInfo(0, 0, 0, false);
        if (NtQueryTimerResolution(out uint min, out uint max, out uint cur) != 0)
        {
            return false;
        }

        bool globalEnabled = ReadGlobalTimerResolutionRequests();
        info = new TimerResolutionInfo(min, max, cur, globalEnabled);
        return true;
    }

    public bool TrySetTimerResolution(uint desired100Ns, bool enable, out uint current100Ns)
    {
        int status = NtSetTimerResolution(desired100Ns, enable, out current100Ns);
        if (status == 0)
        {
            return true;
        }

        // Already released (e.g. after crash recovery on a fresh process or OS already cleared it).
        return !enable && status == StatusTimerResolutionNotSet;
    }

    private static bool ReadGlobalTimerResolutionRequests()
    {
        try
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\Session Manager\kernel",
                writable: false);
            object? val = key?.GetValue("GlobalTimerResolutionRequests");
            return val is int i && i == 1;
        }
        catch
        {
            return false;
        }
    }
}

public sealed class PowerAndTimer : IOptimizationModule
{
    public static readonly Guid UltimatePerformanceGuid = new("e9a42b02-d5df-448d-aa00-03f14749eb61");
    public static readonly Guid HighPerformanceGuid = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
    public const uint HalfMillisecond100Ns = 5000;

    private readonly IPowerTimerBackend _backend;
    private readonly Logger _logger;

    public string ModuleId => ModuleIds.PowerTimer;
    public string DisplayName => "Power & Timer";
    public bool RequiresAdmin => false;
    public bool IsAvailable => true;

    public PowerAndTimer(IPowerTimerBackend backend, Logger logger)
    {
        _backend = backend;
        _logger = logger;
    }

    public string GetDiagnosticSummary()
    {
        IReadOnlyList<Guid> schemes = _backend.EnumerateSchemes();
        bool hasUltimate = schemes.Contains(UltimatePerformanceGuid);
        bool hasHigh = schemes.Contains(HighPerformanceGuid);
        string active = _backend.TryGetActiveScheme(out Guid cur) ? DescribeScheme(cur) : "Unknown";

        string timerPart;
        if (_backend.TryQueryTimerResolution(out TimerResolutionInfo info))
        {
            string globalNote = info.GlobalTimerRequestsEnabled
                ? "ON"
                : (OsVersionHelper.HasSystemWideTimerByDefault(Environment.OSVersion.Version)
                    ? "System-wide (Win10)"
                    : "Per-Process (Win11 default)");

            timerPart = $"Timer: {info.Current100Ns / 10000.0:F2}ms (min {info.Max100Ns / 10000.0:F2}ms) • GlobalReq: {globalNote}";
        }
        else
        {
            timerPart = "Timer: unavailable";
        }

        string plans = hasUltimate ? "Ultimate + High" : hasHigh ? "High Perf available" : "No High/Ultimate plan";
        return $"Active: {active} ({plans}) | {timerPart}";
    }

    public ModuleResult CaptureBaseline(SessionContext context, SessionSnapshot snapshot)
    {
        if (_backend.TryGetActiveScheme(out Guid current))
        {
            snapshot.OriginalPowerPlanGuid = current.ToString();
            return ModuleResult.Ok($"Captured power scheme {DescribeScheme(current)}.");
        }

        return ModuleResult.Skip("Could not read active power scheme.");
    }

    public ModuleResult Apply(SessionContext context, EffectiveProfile profile, SessionSnapshot snapshot)
    {
        if (!profile.PowerTimer.Enabled)
        {
            return ModuleResult.Skip("Power & Timer disabled in profile.");
        }

        var parts = new List<string>();
        bool anyApplied = false;

        IReadOnlyList<Guid> schemes = _backend.EnumerateSchemes();
        Guid? targetScheme = null;

        if (profile.PowerTimer.PreferUltimatePerformance && schemes.Contains(UltimatePerformanceGuid))
        {
            targetScheme = UltimatePerformanceGuid;
        }
        else if (schemes.Contains(HighPerformanceGuid))
        {
            targetScheme = HighPerformanceGuid;
        }

        if (targetScheme is { } scheme)
        {
            if (_backend.TrySetActiveScheme(scheme))
            {
                anyApplied = true;
                parts.Add($"Plan->{DescribeScheme(scheme)}");
            }
            else
            {
                _logger.Warn($"Failed to switch power plan to {scheme}.");
            }
        }
        else
        {
            parts.Add("No High/Ultimate plan found");
        }

        if (profile.PowerTimer.EnableHighResolutionTimer)
        {
            if (_backend.TrySetTimerResolution(HalfMillisecond100Ns, true, out uint cur))
            {
                snapshot.TimerResolutionActive = true;
                anyApplied = true;
                parts.Add($"Timer->0.5ms (cur {cur / 10000.0:F2}ms)");
            }
            else
            {
                parts.Add("Timer request failed");
            }
        }

        if (anyApplied && !snapshot.AppliedModules.Contains(ModuleId, StringComparer.OrdinalIgnoreCase))
        {
            snapshot.AppliedModules.Add(ModuleId);
        }

        return ModuleResult.Ok(string.Join(" | ", parts));
    }

    public ModuleResult OnFocusChanged(
        SessionContext context,
        bool isInForeground,
        EffectiveProfile profile,
        SessionSnapshot snapshot) =>
        ModuleResult.Skip("Power & Timer persist across Alt+Tab.");

    public ModuleResult Restore(SessionSnapshot snapshot)
    {
        var failures = new List<string>();
        var restored = new List<string>();

        if (snapshot.TimerResolutionActive)
        {
            if (_backend.TrySetTimerResolution(HalfMillisecond100Ns, false, out _))
            {
                restored.Add("Timer released");
            }
            else
            {
                failures.Add("Timer release failed");
            }
        }

        if (!string.IsNullOrWhiteSpace(snapshot.OriginalPowerPlanGuid) &&
            Guid.TryParse(snapshot.OriginalPowerPlanGuid, out Guid originalScheme))
        {
            if (_backend.TrySetActiveScheme(originalScheme))
            {
                restored.Add($"Plan->{DescribeScheme(originalScheme)}");
            }
            else
            {
                failures.Add($"Plan restore ({originalScheme}) failed");
            }
        }

        if (failures.Count > 0)
        {
            return ModuleResult.Fail(string.Join(" | ", failures));
        }

        return restored.Count > 0
            ? ModuleResult.Ok(string.Join(" | ", restored))
            : ModuleResult.Skip("Nothing to restore for Power & Timer.");
    }

    public static string DescribeScheme(Guid guid)
    {
        if (guid == UltimatePerformanceGuid)
        {
            return "Ultimate Performance";
        }
        if (guid == HighPerformanceGuid)
        {
            return "High Performance";
        }
        if (guid == new Guid("381b4222-f694-41f0-9685-ff5bb260df2e"))
        {
            return "Balanced";
        }
        if (guid == new Guid("a1841308-3541-4fab-bc81-f71556f20b4a"))
        {
            return "Power Saver";
        }
        return guid.ToString("D")[..8];
    }
}

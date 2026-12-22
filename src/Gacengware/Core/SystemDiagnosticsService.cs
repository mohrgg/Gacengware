using System.Diagnostics;
using System.Runtime.CompilerServices;
using Gacengware.Interop;
using Gacengware.Modules;

namespace Gacengware.Core;

public sealed class SystemDiagnosticsService
{
    private readonly ConfigManager _config;
    private readonly NvApiVibrance _vibrance;
    private readonly IProcessThrottleBackend _processBackend;
    private readonly IPowerTimerBackend _powerBackend;
    private readonly AudioSwitcher _audio;
    private readonly ISystemServicesBackend _systemBackend;
    private readonly Func<bool> _isHookActive;
    private readonly Func<(bool IsRegistered, string ActiveHotkey, string StatusMessage)> _getHotkeyStatus;
    private readonly Func<bool> _isAdmin;

    public SystemDiagnosticsService(
        ConfigManager config,
        NvApiVibrance vibrance,
        IProcessThrottleBackend processBackend,
        IPowerTimerBackend powerBackend,
        AudioSwitcher audio,
        ISystemServicesBackend systemBackend,
        Func<bool> isHookActive,
        Func<(bool IsRegistered, string ActiveHotkey, string StatusMessage)> getHotkeyStatus,
        Func<bool>? isAdmin = null)
    {
        _config = config;
        _vibrance = vibrance;
        _processBackend = processBackend;
        _powerBackend = powerBackend;
        _audio = audio;
        _systemBackend = systemBackend;
        _isHookActive = isHookActive;
        _getHotkeyStatus = getHotkeyStatus;
        _isAdmin = isAdmin ?? PrivilegeHelper.IsAdministrator;
    }

    public async IAsyncEnumerable<DiagnosticCheckItem> RunFullCheckAsync(
        [EnumeratorCancellation] CancellationToken ct = default,
        int stepDelayMs = 130)
    {
        ProfilesDocument profiles = _config.LoadProfiles();
        GlobalProfile global = profiles.GlobalDefault;

        var checks = new (string Id, string Title, Func<(DiagnosticState State, string Detail)> Run)[]
        {
            ("nvapi", "NVIDIA NVAPI Displays", CheckNvApi),
            ("focus", "Focus Watcher Hook", CheckFocusHook),
            ("ecoqos", "EcoQoS & Denylist", () => CheckEcoQos(global.EcoQos)),
            ("power_timer", "Power Plan & Timer", CheckPowerTimer),
            ("audio", "Core Audio Switcher", () => CheckAudio(global.Audio)),
            ("system_hotkey", "DND, Services & Hotkey", () => CheckSystemAndHotkey(global.SystemServices))
        };

        foreach ((string id, string title, Func<(DiagnosticState State, string Detail)> run) in checks)
        {
            ct.ThrowIfCancellationRequested();
            yield return new DiagnosticCheckItem(id, title, DiagnosticState.Running, "Checking...", 0);

            var sw = Stopwatch.StartNew();
            (DiagnosticState state, string detail) = await Task.Run(run, ct).ConfigureAwait(false);
            sw.Stop();

            if (stepDelayMs > 0)
            {
                await Task.Delay(stepDelayMs, ct).ConfigureAwait(false);
            }

            yield return new DiagnosticCheckItem(id, title, state, detail, sw.Elapsed.TotalMilliseconds);
        }
    }

    private (DiagnosticState, string) CheckNvApi()
    {
        if (!_vibrance.IsAvailable)
        {
            return (DiagnosticState.Failed, _vibrance.StatusMessage);
        }

        IReadOnlyList<NvDisplayInfo> displays = _vibrance.GetDisplays();
        if (displays.Count == 0)
        {
            return (DiagnosticState.Warning, "NVAPI loaded, but no displays returned.");
        }

        string names = string.Join(", ", displays.Select(d => d.DisplayDevice.Replace(@"\\.\DISPLAY", "D")));
        return (DiagnosticState.Passed, $"{displays.Count} display(s) ready ({names}) • DVCEx active");
    }

    private (DiagnosticState, string) CheckFocusHook() =>
        _isHookActive()
            ? (DiagnosticState.Passed, "SetWinEventHook foreground listener active")
            : (DiagnosticState.Warning, "Focus hook is not active");

    private (DiagnosticState, string) CheckEcoQos(EcoQosSettings eco)
    {
        if (!eco.Enabled)
        {
            return (DiagnosticState.Warning, "Disabled in Global Default profile");
        }

        var targets = new HashSet<string>(
            eco.TargetProcesses.Select(ConfigManager.NormalizeExecutableName),
            StringComparer.OrdinalIgnoreCase);

        IReadOnlyList<ProcessEntryInfo> procs = _processBackend.EnumerateProcesses();
        int matchingCount = procs.Count(p => targets.Contains(ConfigManager.NormalizeExecutableName(p.ProcessName)));

        return (
            DiagnosticState.Passed,
            $"{matchingCount} target proc(s) running • {EcoQosThrottler.HardDenylist.Count} protected");
    }

    private (DiagnosticState, string) CheckPowerTimer()
    {
        IReadOnlyList<Guid> schemes = _powerBackend.EnumerateSchemes();
        bool hasUltimate = schemes.Contains(PowerAndTimer.UltimatePerformanceGuid);
        bool hasHigh = schemes.Contains(PowerAndTimer.HighPerformanceGuid);
        string active = _powerBackend.TryGetActiveScheme(out Guid cur) ? PowerAndTimer.DescribeScheme(cur) : "Unknown";

        string timerNote = _powerBackend.TryQueryTimerResolution(out TimerResolutionInfo info)
            ? $"min {info.Max100Ns / 10000.0:F2}ms"
            : "timer unavailable";

        if (hasUltimate || hasHigh)
        {
            string best = hasUltimate ? "Ultimate ready" : "High Perf ready";
            return (DiagnosticState.Passed, $"{active} • {best} • {timerNote}");
        }

        return (DiagnosticState.Warning, $"{active} • No High/Ultimate plan found • {timerNote}");
    }

    private (DiagnosticState, string) CheckAudio(AudioSettings audio)
    {
        if (!_audio.IsAvailable)
        {
            return (DiagnosticState.Failed, "Core Audio COM unavailable");
        }

        IReadOnlyList<AudioDeviceInfo> devices = _audio.GetPlaybackDevices();
        if (!audio.Enabled)
        {
            return (DiagnosticState.Passed, $"{devices.Count} playback device(s) • Switcher off");
        }

        if (string.IsNullOrWhiteSpace(audio.TargetDeviceId))
        {
            return (DiagnosticState.Warning, "Enabled, but no target device selected");
        }

        AudioDeviceInfo? match = devices.FirstOrDefault(d =>
            string.Equals(d.Id, audio.TargetDeviceId, StringComparison.OrdinalIgnoreCase));

        return match is not null
            ? (DiagnosticState.Passed, $"{match.FriendlyName} connected ({devices.Count} total)")
            : (DiagnosticState.Warning, $"Target '{audio.TargetDeviceName ?? "device"}' disconnected");
    }

    private (DiagnosticState, string) CheckSystemAndHotkey(SystemServicesSettings sys)
    {
        bool? toasts = _systemBackend.GetToastsEnabled();
        string dndPart = sys.EnableDoNotDisturb
            ? (toasts == false ? "DND active" : "DND ready")
            : "DND off";

        (bool hkOk, string hkName, _) = _getHotkeyStatus();
        string hkPart = hkOk ? hkName : "hotkey inactive";
        string privPart = _isAdmin() ? "Admin" : "Standard (svc skip)";

        if (!hkOk && !string.IsNullOrWhiteSpace(hkName))
        {
            return (DiagnosticState.Warning, $"{dndPart} • {privPart} • '{hkName}' conflict");
        }

        return (DiagnosticState.Passed, $"{dndPart} • {hkPart} • {privPart}");
    }
}

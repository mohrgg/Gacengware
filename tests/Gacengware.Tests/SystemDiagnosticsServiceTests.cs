using Gacengware.Core;
using Gacengware.Interop;
using Gacengware.Modules;

namespace Gacengware.Tests;

public sealed class SystemDiagnosticsServiceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly Logger _logger;
    private readonly ConfigManager _config;

    public SystemDiagnosticsServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"gacengware-diag-{Guid.NewGuid():N}");
        _logger = new Logger(_tempDir);
        _config = new ConfigManager(_logger, _tempDir);
    }

    [Fact]
    public async Task RunFullCheckAsync_AllHealthy_ReturnsSixPassedChecks()
    {
        ProfilesDocument doc = _config.LoadProfiles();
        doc.GlobalDefault.Audio.Enabled = true;
        doc.GlobalDefault.Audio.TargetDeviceId = "dev-headset";
        doc.GlobalDefault.Audio.TargetDeviceName = "Headset";
        _config.SaveProfiles(doc);

        var nv = new NvApiVibrance(new FakeNvBackend(available: true), _logger);
        var aud = new AudioSwitcher(new FakeAudioBackend(available: true, connected: true), _logger);

        var service = new SystemDiagnosticsService(
            _config,
            nv,
            new FakeProcBackend(),
            new FakePowerBackend(hasHigh: true),
            aud,
            new FakeSysBackend(),
            () => true,
            () => (true, "Ctrl+Alt+G", "Registered"),
            () => true);

        var finals = new Dictionary<string, DiagnosticCheckItem>();
        await foreach (DiagnosticCheckItem item in service.RunFullCheckAsync(stepDelayMs: 0))
        {
            if (item.State != DiagnosticState.Running)
            {
                finals[item.Id] = item;
            }
        }

        Assert.Equal(6, finals.Count);
        Assert.All(finals.Values, check => Assert.Equal(DiagnosticState.Passed, check.State));
    }

    [Fact]
    public async Task RunFullCheckAsync_NvApiDownAndAudioUnplugged_ReportsFailedAndWarning()
    {
        ProfilesDocument doc = _config.LoadProfiles();
        doc.GlobalDefault.Audio.Enabled = true;
        doc.GlobalDefault.Audio.TargetDeviceId = "dev-missing";
        doc.GlobalDefault.Audio.TargetDeviceName = "Missing Headset";
        _config.SaveProfiles(doc);

        var nv = new NvApiVibrance(new FakeNvBackend(available: false), _logger);
        var aud = new AudioSwitcher(new FakeAudioBackend(available: true, connected: false), _logger);

        var service = new SystemDiagnosticsService(
            _config,
            nv,
            new FakeProcBackend(),
            new FakePowerBackend(hasHigh: false),
            aud,
            new FakeSysBackend(),
            () => false,
            () => (false, "Ctrl+Alt+G", "Conflict"),
            () => false);

        var finals = new Dictionary<string, DiagnosticCheckItem>();
        await foreach (DiagnosticCheckItem item in service.RunFullCheckAsync(stepDelayMs: 0))
        {
            if (item.State != DiagnosticState.Running)
            {
                finals[item.Id] = item;
            }
        }

        Assert.Equal(DiagnosticState.Failed, finals["nvapi"].State);
        Assert.Equal(DiagnosticState.Warning, finals["focus"].State);
        Assert.Equal(DiagnosticState.Warning, finals["power_timer"].State);
        Assert.Equal(DiagnosticState.Warning, finals["audio"].State);
        Assert.Equal(DiagnosticState.Warning, finals["system_hotkey"].State);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch { }
    }

    private sealed class FakeNvBackend(bool available) : INvApiBackend
    {
        public bool IsAvailable { get; } = available;
        public string StatusMessage => IsAvailable ? "Ready" : "NVAPI missing";
        public IReadOnlyList<NvDisplayInfo> EnumerateDisplays() => IsAvailable
            ? [new NvDisplayInfo(new IntPtr(1), @"\\.\DISPLAY7", "Monitor 1", 1920, 1080, true, 50, 0, 100, 50)]
            : [];
        public bool TryGetDvcInfo(IntPtr h, out NvDvcInfo info) { info = new NvDvcInfo(50, 0, 100, 50); return IsAvailable; }
        public bool TrySetDvcLevel(IntPtr h, int raw) => IsAvailable;
        public void Dispose() { }
    }

    private sealed class FakeAudioBackend(bool available, bool connected) : IAudioBackend
    {
        public bool IsAvailable { get; } = available;
        public IReadOnlyList<AudioDeviceInfo> EnumeratePlaybackDevices() => connected
            ? [new AudioDeviceInfo("dev-headset", "Headset", false)]
            : [new AudioDeviceInfo("dev-speakers", "Speakers", true)];
        public string? GetDefaultPlaybackDeviceId() => "dev-speakers";
        public bool TrySetDefaultPlaybackDevice(string deviceId) => true;
    }

    private sealed class FakeProcBackend : IProcessThrottleBackend
    {
        public IReadOnlyList<ProcessEntryInfo> EnumerateProcesses() =>
            [new ProcessEntryInfo(100, "chrome", DateTime.UtcNow)];
        public bool TryThrottle(int pid, out DateTime c, out uint p) { c = DateTime.UtcNow; p = 32; return true; }
        public bool TryRestore(int pid, DateTime c, uint p) => true;
    }

    private sealed class FakePowerBackend(bool hasHigh) : IPowerTimerBackend
    {
        private static readonly Guid Balanced = new("381b4222-f694-41f0-9685-ff5bb260df2e");
        public bool TryGetActiveScheme(out Guid schemeGuid) { schemeGuid = Balanced; return true; }
        public IReadOnlyList<Guid> EnumerateSchemes() => hasHigh ? [Balanced, PowerAndTimer.HighPerformanceGuid] : [Balanced];
        public bool TrySetActiveScheme(Guid schemeGuid) => true;
        public bool TryQueryTimerResolution(out TimerResolutionInfo info) { info = new TimerResolutionInfo(156250, 5000, 10000, false); return true; }
        public bool TrySetTimerResolution(uint desired100Ns, bool enable, out uint cur) { cur = 5000; return true; }
    }

    private sealed class FakeSysBackend : ISystemServicesBackend
    {
        public bool? GetToastsEnabled() => true;
        public bool TrySetToastsEnabled(bool enabled) => true;
        public bool TryGetServiceRunning(string serviceName, out bool isRunning) { isRunning = true; return true; }
        public bool TryStopService(string serviceName) => true;
        public bool TryStartService(string serviceName) => true;
        public bool TryControlWallpaperEngine(bool pause) => false;
    }
}

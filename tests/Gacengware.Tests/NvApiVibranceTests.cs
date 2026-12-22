using Gacengware.Core;
using Gacengware.Interop;
using Gacengware.Modules;

namespace Gacengware.Tests;

public sealed class NvApiVibranceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly Logger _logger;

    public NvApiVibranceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"gacengware-nv-{Guid.NewGuid():N}");
        _logger = new Logger(_tempDir);
    }

    [Theory]
    [InlineData(50, 0, 63, 0)]
    [InlineData(100, 0, 63, 63)]
    [InlineData(75, 0, 63, 32)]
    [InlineData(20, 0, 63, 0)]   // clamped to 50%
    [InlineData(150, 0, 63, 63)] // clamped to 100%
    public void PercentToRawLevel_MapsLinearlyAndClamps(int percent, int def, int max, int expectedRaw)
    {
        Assert.Equal(expectedRaw, NvApiVibrance.PercentToRawLevel(percent, def, max));
    }

    [Fact]
    public void RawLevelToPercent_RoundTripsReasonably()
    {
        Assert.Equal(50, NvApiVibrance.RawLevelToPercent(0, 0, 63));
        Assert.Equal(100, NvApiVibrance.RawLevelToPercent(63, 0, 63));
        Assert.Equal(75, NvApiVibrance.RawLevelToPercent(32, 0, 63));
    }

    [Fact]
    public void SelectTargetDisplays_ActiveGameMonitor_TargetsOnlyActiveMonitor()
    {
        var backend = CreateThreeMonitorBackend();
        var settings = new VibranceSettings { TargetMode = VibranceTargetMode.ActiveGameMonitor };

        IReadOnlyList<NvDisplayInfo> selected = NvApiVibrance.SelectTargetDisplays(
            backend.EnumerateDisplays(),
            settings,
            @"\\.\DISPLAY6");

        Assert.Single(selected);
        Assert.Equal(@"\\.\DISPLAY6", selected[0].DisplayDevice);
    }

    [Fact]
    public void SelectTargetDisplays_PrimaryMonitor_TargetsOnlyPrimary()
    {
        var backend = CreateThreeMonitorBackend();
        var settings = new VibranceSettings { TargetMode = VibranceTargetMode.PrimaryMonitor };

        IReadOnlyList<NvDisplayInfo> selected = NvApiVibrance.SelectTargetDisplays(
            backend.EnumerateDisplays(),
            settings,
            @"\\.\DISPLAY6");

        Assert.Single(selected);
        Assert.Equal(@"\\.\DISPLAY7", selected[0].DisplayDevice);
        Assert.True(selected[0].IsPrimary);
    }

    [Fact]
    public void SelectTargetDisplays_SpecificMonitors_SupportsMultipleSelectedMonitors()
    {
        var backend = CreateThreeMonitorBackend();
        var settings = new VibranceSettings
        {
            TargetMode = VibranceTargetMode.SpecificMonitors,
            TargetDisplayDevices = [@"\\.\DISPLAY6", @"\\.\DISPLAY8"]
        };

        IReadOnlyList<NvDisplayInfo> selected = NvApiVibrance.SelectTargetDisplays(
            backend.EnumerateDisplays(),
            settings,
            null);

        Assert.Equal(2, selected.Count);
        Assert.Contains(selected, d => d.DisplayDevice == @"\\.\DISPLAY6");
        Assert.Contains(selected, d => d.DisplayDevice == @"\\.\DISPLAY8");
        Assert.DoesNotContain(selected, d => d.DisplayDevice == @"\\.\DISPLAY7");
    }

    [Fact]
    public void SelectTargetDisplays_AllMonitors_TargetsAllThreeDisplays()
    {
        var backend = CreateThreeMonitorBackend();
        var settings = new VibranceSettings { TargetMode = VibranceTargetMode.AllMonitors };

        IReadOnlyList<NvDisplayInfo> selected = NvApiVibrance.SelectTargetDisplays(
            backend.EnumerateDisplays(),
            settings,
            null);

        Assert.Equal(3, selected.Count);
    }

    [Fact]
    public void Lifecycle_CaptureApplyAltTabRefocusAndRestore_RestoresExactBaselines()
    {
        var backend = CreateThreeMonitorBackend(initialPrimary: 5, initialSecondary: 0, initialThird: 10);
        var module = new NvApiVibrance(backend, _logger, hwnd => hwnd == new IntPtr(10) ? @"\\.\DISPLAY6" : @"\\.\DISPLAY7");

        var context = new SessionContext { TriggerExecutable = "game.exe", GameWindowHandle = new IntPtr(10) };
        var snapshot = new SessionSnapshot();
        var profile = new EffectiveProfile
        {
            ProfileId = "global",
            Name = "Global Default",
            Vibrance = new VibranceSettings
            {
                Enabled = true,
                Percent = 100,
                TargetMode = VibranceTargetMode.ActiveGameMonitor
            },
            EcoQos = new EcoQosSettings(),
            PowerTimer = new PowerTimerSettings(),
            Audio = new AudioSettings(),
            SystemServices = new SystemServicesSettings()
        };

        Assert.True(module.CaptureBaseline(context, snapshot).Success);
        Assert.Equal(3, snapshot.VibranceBaselines.Count);

        // Apply boosts ONLY DISPLAY6 (where game window resides).
        Assert.True(module.Apply(context, profile, snapshot).Success);
        Assert.Equal(63, backend.GetRaw(@"\\.\DISPLAY6"));
        Assert.Equal(5, backend.GetRaw(@"\\.\DISPLAY7"));
        Assert.Equal(10, backend.GetRaw(@"\\.\DISPLAY8"));

        // Alt+Tab restores all displays to baseline.
        Assert.True(module.OnFocusChanged(context, isInForeground: false, profile, snapshot).Success);
        Assert.Equal(0, backend.GetRaw(@"\\.\DISPLAY6"));
        Assert.Equal(5, backend.GetRaw(@"\\.\DISPLAY7"));
        Assert.Equal(10, backend.GetRaw(@"\\.\DISPLAY8"));

        // Refocus boosts DISPLAY6 again.
        Assert.True(module.OnFocusChanged(context, isInForeground: true, profile, snapshot).Success);
        Assert.Equal(63, backend.GetRaw(@"\\.\DISPLAY6"));

        // Restore brings everything back.
        Assert.True(module.Restore(snapshot).Success);
        Assert.Equal(0, backend.GetRaw(@"\\.\DISPLAY6"));
        Assert.Equal(5, backend.GetRaw(@"\\.\DISPLAY7"));
        Assert.Equal(10, backend.GetRaw(@"\\.\DISPLAY8"));
    }

    [Fact]
    public void CrashRecovery_RestoreWorksFromPersistedDisplayDeviceNames()
    {
        var backend = CreateThreeMonitorBackend(initialPrimary: 63, initialSecondary: 63, initialThird: 10);
        var module = new NvApiVibrance(backend, _logger);

        var persistedSnapshot = new SessionSnapshot
        {
            VibranceBaselines =
            [
                new VibranceBaselineEntry { DisplayDevice = @"\\.\DISPLAY7", OriginalRawLevel = 0, DefaultRawLevel = 0, MaxRawLevel = 63 },
                new VibranceBaselineEntry { DisplayDevice = @"\\.\DISPLAY6", OriginalRawLevel = 12, DefaultRawLevel = 0, MaxRawLevel = 63 }
            ]
        };

        ModuleResult res = module.Restore(persistedSnapshot);

        Assert.True(res.Success);
        Assert.Equal(0, backend.GetRaw(@"\\.\DISPLAY7"));
        Assert.Equal(12, backend.GetRaw(@"\\.\DISPLAY6"));
        Assert.Equal(10, backend.GetRaw(@"\\.\DISPLAY8")); // untouched
    }

    [Fact]
    public async Task TestVibranceAsync_BoostsSelectedMonitorThenRestoresExactOriginalLevel()
    {
        var backend = new FakeNvApiBackend(
        [
            new NvDisplayInfo(new IntPtr(1), @"\\.\DISPLAY7", "Monitor 1", 1920, 1080, true, 50, 0, 100, 50),
            new NvDisplayInfo(new IntPtr(2), @"\\.\DISPLAY6", "Monitor 2", 1080, 1920, false, 50, 0, 100, 50)
        ]);
        var module = new NvApiVibrance(backend, _logger);

        Task<string> testTask = module.TestVibranceAsync(
            percent: 100,
            mode: VibranceTargetMode.PrimaryMonitor,
            specificDevices: [],
            duration: TimeSpan.FromMilliseconds(50));

        Assert.Equal(100, backend.GetRaw(@"\\.\DISPLAY7"));
        Assert.Equal(50, backend.GetRaw(@"\\.\DISPLAY6"));

        string message = await testTask;

        Assert.Contains("restored", message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(50, backend.GetRaw(@"\\.\DISPLAY7"));
        Assert.Equal(50, backend.GetRaw(@"\\.\DISPLAY6"));
    }

    private static FakeNvApiBackend CreateThreeMonitorBackend(
        int initialPrimary = 0,
        int initialSecondary = 0,
        int initialThird = 0) => new(
        [
            new NvDisplayInfo(new IntPtr(1), @"\\.\DISPLAY7", "Monitor 1", 1920, 1080, true, initialPrimary, 0, 63, 0),
            new NvDisplayInfo(new IntPtr(2), @"\\.\DISPLAY6", "Monitor 2", 1080, 1920, false, initialSecondary, 0, 63, 0),
            new NvDisplayInfo(new IntPtr(3), @"\\.\DISPLAY8", "Monitor 3", 1920, 1080, false, initialThird, 0, 63, 0)
        ]);

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // Ignore temp cleanup errors.
        }
    }

    private sealed class FakeNvApiBackend : INvApiBackend
    {
        private readonly List<NvDisplayInfo> _displays;
        private readonly Dictionary<IntPtr, int> _levels = [];

        public bool IsAvailable => true;
        public string StatusMessage => "Fake NVAPI";

        public FakeNvApiBackend(List<NvDisplayInfo> displays)
        {
            _displays = displays;
            foreach (NvDisplayInfo d in displays)
            {
                _levels[d.Handle] = d.CurrentRawLevel;
            }
        }

        public IReadOnlyList<NvDisplayInfo> EnumerateDisplays() =>
            _displays.Select(d => d with { CurrentRawLevel = _levels[d.Handle] }).ToList();

        public bool TryGetDvcInfo(IntPtr displayHandle, out NvDvcInfo info)
        {
            NvDisplayInfo? d = _displays.FirstOrDefault(x => x.Handle == displayHandle);
            if (d is null)
            {
                info = new NvDvcInfo(0, 0, 63, 0);
                return false;
            }

            info = new NvDvcInfo(_levels[displayHandle], d.MinRawLevel, d.MaxRawLevel, d.DefaultRawLevel);
            return true;
        }

        public bool TrySetDvcLevel(IntPtr displayHandle, int rawLevel)
        {
            if (!_levels.ContainsKey(displayHandle))
            {
                return false;
            }

            _levels[displayHandle] = rawLevel;
            return true;
        }

        public int GetRaw(string displayDevice)
        {
            NvDisplayInfo d = _displays.First(x => x.DisplayDevice == displayDevice);
            return _levels[d.Handle];
        }

        public void Dispose() { }
    }
}

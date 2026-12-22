using Gacengware.Core;
using Gacengware.Modules;

namespace Gacengware.Tests;

public sealed class PowerAndTimerTests : IDisposable
{
    private static readonly Guid BalancedGuid = new("381b4222-f694-41f0-9685-ff5bb260df2e");
    private readonly string _tempDir;
    private readonly Logger _logger;

    public PowerAndTimerTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"gacengware-pwr-{Guid.NewGuid():N}");
        _logger = new Logger(_tempDir);
    }

    [Fact]
    public void Apply_PrefersUltimatePerformanceWhenInstalled()
    {
        var backend = new FakePowerTimerBackend(
            BalancedGuid,
            [BalancedGuid, PowerAndTimer.HighPerformanceGuid, PowerAndTimer.UltimatePerformanceGuid]);
        var module = new PowerAndTimer(backend, _logger);

        var snapshot = new SessionSnapshot();
        var profile = CreateProfile(preferUltimate: true, enableTimer: true);

        Assert.True(module.CaptureBaseline(new SessionContext(), snapshot).Success);
        Assert.True(module.Apply(new SessionContext(), profile, snapshot).Success);

        Assert.Equal(PowerAndTimer.UltimatePerformanceGuid, backend.ActiveScheme);
        Assert.True(backend.TimerEnabled);
        Assert.True(snapshot.TimerResolutionActive);
    }

    [Fact]
    public void Apply_FallsBackToHighPerformanceWhenUltimateMissing()
    {
        var backend = new FakePowerTimerBackend(
            BalancedGuid,
            [BalancedGuid, PowerAndTimer.HighPerformanceGuid]);
        var module = new PowerAndTimer(backend, _logger);

        var snapshot = new SessionSnapshot();
        var profile = CreateProfile(preferUltimate: true, enableTimer: false);

        Assert.True(module.CaptureBaseline(new SessionContext(), snapshot).Success);
        Assert.True(module.Apply(new SessionContext(), profile, snapshot).Success);

        Assert.Equal(PowerAndTimer.HighPerformanceGuid, backend.ActiveScheme);
        Assert.False(backend.TimerEnabled);
        Assert.False(snapshot.TimerResolutionActive);
    }

    [Fact]
    public void Restore_RestoresOriginalPowerPlanAndDisablesTimer()
    {
        var backend = new FakePowerTimerBackend(
            BalancedGuid,
            [BalancedGuid, PowerAndTimer.HighPerformanceGuid]);
        var module = new PowerAndTimer(backend, _logger);

        var snapshot = new SessionSnapshot();
        var profile = CreateProfile(preferUltimate: true, enableTimer: true);

        _ = module.CaptureBaseline(new SessionContext(), snapshot);
        _ = module.Apply(new SessionContext(), profile, snapshot);
        Assert.Equal(PowerAndTimer.HighPerformanceGuid, backend.ActiveScheme);
        Assert.True(backend.TimerEnabled);

        ModuleResult res = module.Restore(snapshot);

        Assert.True(res.Success);
        Assert.Equal(BalancedGuid, backend.ActiveScheme);
        Assert.False(backend.TimerEnabled);
    }

    [Fact]
    public void Restore_SucceedsWhenTimerAlreadyReleasedAfterCrashRecovery()
    {
        var backend = new FakePowerTimerBackend(
            BalancedGuid,
            [BalancedGuid, PowerAndTimer.HighPerformanceGuid])
        {
            SimulateTimerAlreadyReleased = true
        };
        var module = new PowerAndTimer(backend, _logger);

        var snapshot = new SessionSnapshot
        {
            OriginalPowerPlanGuid = BalancedGuid.ToString(),
            TimerResolutionActive = true
        };

        ModuleResult res = module.Restore(snapshot);

        Assert.True(res.Success);
        Assert.Equal(BalancedGuid, backend.ActiveScheme);
    }

    private static EffectiveProfile CreateProfile(bool preferUltimate, bool enableTimer) => new()
    {
        ProfileId = "global",
        Name = "Global Default",
        Vibrance = new VibranceSettings(),
        EcoQos = new EcoQosSettings(),
        PowerTimer = new PowerTimerSettings
        {
            Enabled = true,
            PreferUltimatePerformance = preferUltimate,
            EnableHighResolutionTimer = enableTimer
        },
        Audio = new AudioSettings(),
        SystemServices = new SystemServicesSettings()
    };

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

    private sealed class FakePowerTimerBackend(Guid activeScheme, List<Guid> available) : IPowerTimerBackend
    {
        public Guid ActiveScheme { get; private set; } = activeScheme;
        public bool TimerEnabled { get; private set; }
        public bool SimulateTimerAlreadyReleased { get; set; }

        public bool TryGetActiveScheme(out Guid schemeGuid)
        {
            schemeGuid = ActiveScheme;
            return true;
        }

        public IReadOnlyList<Guid> EnumerateSchemes() => available;

        public bool TrySetActiveScheme(Guid schemeGuid)
        {
            ActiveScheme = schemeGuid;
            return true;
        }

        public bool TryQueryTimerResolution(out TimerResolutionInfo info)
        {
            info = new TimerResolutionInfo(156250, 5000, TimerEnabled ? 5000u : 156250u, false);
            return true;
        }

        public bool TrySetTimerResolution(uint desired100Ns, bool enable, out uint current100Ns)
        {
            if (!enable && SimulateTimerAlreadyReleased)
            {
                current100Ns = 156250;
                return true; // Mirrors LivePowerTimerBackend handling STATUS_TIMER_RESOLUTION_NOT_SET.
            }

            TimerEnabled = enable;
            current100Ns = enable ? desired100Ns : 156250;
            return true;
        }
    }
}

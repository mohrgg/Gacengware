using Gacengware.Core;
using Gacengware.Modules;

namespace Gacengware.Tests;

public sealed class SystemServicesTests : IDisposable
{
    private readonly string _tempDir;
    private readonly Logger _logger;

    public SystemServicesTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"gacengware-sys-{Guid.NewGuid():N}");
        _logger = new Logger(_tempDir);
    }

    [Fact]
    public void Dnd_SuppressesWhenOriginallyEnabledAndRestoresOnExit()
    {
        var backend = new FakeSystemBackend(toastsEnabled: true);
        var module = new SystemServices(backend, _logger, () => true);

        var snapshot = new SessionSnapshot();
        var profile = CreateProfile(dnd: true, services: []);

        Assert.True(module.CaptureBaseline(new SessionContext(), snapshot).Success);
        Assert.False(snapshot.OriginalDndState);

        Assert.True(module.Apply(new SessionContext(), profile, snapshot).Success);
        Assert.False(backend.ToastsEnabled);

        Assert.True(module.Restore(snapshot).Success);
        Assert.True(backend.ToastsEnabled);
    }

    [Fact]
    public void Dnd_DoesNotReEnableNotificationsIfUserAlreadyHadDndOn()
    {
        var backend = new FakeSystemBackend(toastsEnabled: false);
        var module = new SystemServices(backend, _logger, () => true);

        var snapshot = new SessionSnapshot();
        var profile = CreateProfile(dnd: true, services: []);

        _ = module.CaptureBaseline(new SessionContext(), snapshot);
        Assert.True(snapshot.OriginalDndState);

        _ = module.Apply(new SessionContext(), profile, snapshot);
        _ = module.Restore(snapshot);

        Assert.False(backend.ToastsEnabled);
    }

    [Fact]
    public void Services_SkippedGracefullyForStandardUserWhileDndStillApplies()
    {
        var backend = new FakeSystemBackend(toastsEnabled: true);
        backend.Services["WSearch"] = true;
        var module = new SystemServices(backend, _logger, () => false);

        var snapshot = new SessionSnapshot();
        var profile = CreateProfile(dnd: true, services: ["WSearch"]);

        _ = module.CaptureBaseline(new SessionContext(), snapshot);
        ModuleResult res = module.Apply(new SessionContext(), profile, snapshot);

        Assert.True(res.Success);
        Assert.False(backend.ToastsEnabled); // DND applied even as standard user
        Assert.True(backend.Services["WSearch"]); // Service untouched
        Assert.Empty(snapshot.PausedServices);
    }

    [Theory]
    [InlineData("WinDefend")]
    [InlineData("RpcSs")]
    [InlineData("AudioSrv")]
    [InlineData("vgc")]
    [InlineData("EasyAntiCheat_EOS")]
    public void Services_CriticalDenylistBlocksSystemAndAntiCheatServices(string serviceName)
    {
        Assert.False(SystemServices.IsServiceAllowed(serviceName));
    }

    [Fact]
    public void Services_OnlyRestartsServicesThatWereOriginallyRunning()
    {
        var backend = new FakeSystemBackend(toastsEnabled: true);
        backend.Services["WSearch"] = true;
        backend.Services["SysMain"] = false; // already stopped

        var module = new SystemServices(backend, _logger, () => true);
        var snapshot = new SessionSnapshot();
        var profile = CreateProfile(dnd: false, services: ["WSearch", "SysMain", "WinDefend"]);

        _ = module.CaptureBaseline(new SessionContext(), snapshot);
        _ = module.Apply(new SessionContext(), profile, snapshot);

        Assert.False(backend.Services["WSearch"]);
        Assert.False(backend.Services["SysMain"]);
        Assert.Single(snapshot.PausedServices);
        Assert.Equal("WSearch", snapshot.PausedServices[0].ServiceName);

        Assert.True(module.Restore(snapshot).Success);
        Assert.True(backend.Services["WSearch"]);
        Assert.False(backend.Services["SysMain"]); // stayed stopped!
    }

    private static EffectiveProfile CreateProfile(bool dnd, List<string> services) => new()
    {
        ProfileId = "global",
        Name = "Global Default",
        Vibrance = new VibranceSettings(),
        EcoQos = new EcoQosSettings(),
        PowerTimer = new PowerTimerSettings(),
        Audio = new AudioSettings(),
        SystemServices = new SystemServicesSettings
        {
            Enabled = true,
            EnableDoNotDisturb = dnd,
            PauseWallpaperEngine = false,
            PauseWindowsServices = services
        }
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

    private sealed class FakeSystemBackend(bool toastsEnabled) : ISystemServicesBackend
    {
        public bool ToastsEnabled { get; private set; } = toastsEnabled;
        public Dictionary<string, bool> Services { get; } = new(StringComparer.OrdinalIgnoreCase);

        public bool? GetToastsEnabled() => ToastsEnabled;

        public bool TrySetToastsEnabled(bool enabled)
        {
            ToastsEnabled = enabled;
            return true;
        }

        public bool TryGetServiceRunning(string serviceName, out bool isRunning) =>
            Services.TryGetValue(serviceName, out isRunning);

        public bool TryStopService(string serviceName)
        {
            if (!Services.ContainsKey(serviceName))
            {
                return false;
            }
            Services[serviceName] = false;
            return true;
        }

        public bool TryStartService(string serviceName)
        {
            if (!Services.ContainsKey(serviceName))
            {
                return false;
            }
            Services[serviceName] = true;
            return true;
        }

        public bool TryControlWallpaperEngine(bool pause) => false;
    }
}

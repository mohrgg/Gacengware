using Gacengware.Core;
using Gacengware.Interop;
using Gacengware.Modules;

namespace Gacengware.Tests;

public sealed class AudioSwitcherTests : IDisposable
{
    private readonly string _tempDir;
    private readonly Logger _logger;

    public AudioSwitcherTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"gacengware-aud-{Guid.NewGuid():N}");
        _logger = new Logger(_tempDir);
    }

    [Fact]
    public void ApplyAndRestore_SwitchesToTargetDeviceAndRestoresOriginal()
    {
        var backend = new FakeAudioBackend(
        [
            new AudioDeviceInfo("dev-speakers", "Speakers", true),
            new AudioDeviceInfo("dev-headset", "Gaming Headset", false)
        ], "dev-speakers");
        var module = new AudioSwitcher(backend, _logger);

        var snapshot = new SessionSnapshot();
        var profile = CreateProfile("dev-headset", "Gaming Headset");

        Assert.True(module.CaptureBaseline(new SessionContext(), snapshot).Success);
        Assert.Equal("dev-speakers", snapshot.OriginalAudioDeviceId);

        Assert.True(module.Apply(new SessionContext(), profile, snapshot).Success);
        Assert.Equal("dev-headset", backend.DefaultDeviceId);

        Assert.True(module.Restore(snapshot).Success);
        Assert.Equal("dev-speakers", backend.DefaultDeviceId);
    }

    [Fact]
    public void Apply_SkipsGracefullyWhenTargetDeviceUnplugged()
    {
        var backend = new FakeAudioBackend(
        [
            new AudioDeviceInfo("dev-speakers", "Speakers", true)
        ], "dev-speakers");
        var module = new AudioSwitcher(backend, _logger);

        var snapshot = new SessionSnapshot();
        var profile = CreateProfile("dev-missing-headset", "Missing Headset");

        ModuleResult res = module.Apply(new SessionContext(), profile, snapshot);

        Assert.True(res.Success);
        Assert.True(res.Skipped);
        Assert.Equal("dev-speakers", backend.DefaultDeviceId);
    }

    private static EffectiveProfile CreateProfile(string targetId, string targetName) => new()
    {
        ProfileId = "global",
        Name = "Global Default",
        Vibrance = new VibranceSettings(),
        EcoQos = new EcoQosSettings(),
        PowerTimer = new PowerTimerSettings(),
        Audio = new AudioSettings { Enabled = true, TargetDeviceId = targetId, TargetDeviceName = targetName },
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

    private sealed class FakeAudioBackend(List<AudioDeviceInfo> devices, string defaultId) : IAudioBackend
    {
        public bool IsAvailable => true;
        public string? DefaultDeviceId { get; private set; } = defaultId;

        public IReadOnlyList<AudioDeviceInfo> EnumeratePlaybackDevices() =>
            devices.Select(d => d with { IsDefault = d.Id == DefaultDeviceId }).ToList();

        public string? GetDefaultPlaybackDeviceId() => DefaultDeviceId;

        public bool TrySetDefaultPlaybackDevice(string deviceId)
        {
            if (!devices.Any(d => d.Id == deviceId))
            {
                return false;
            }

            DefaultDeviceId = deviceId;
            return true;
        }
    }
}

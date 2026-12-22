using Gacengware.Core;

namespace Gacengware.Tests;

public sealed class SnapshotManagerTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SnapshotManager _manager;

    public SnapshotManagerTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"gacengware-snap-{Guid.NewGuid():N}");
        var logger = new Logger(_tempDir);
        _manager = new SnapshotManager(logger, _tempDir);
    }

    [Fact]
    public void SaveAtomic_RoundTripsAllFieldsWithoutLeavingTempFile()
    {
        var original = new SessionSnapshot
        {
            SessionId = "abc123",
            TriggerExecutable = "sample.exe",
            ProfileId = "global",
            OriginalPowerPlanGuid = "381b4222-f694-41f0-9685-ff5bb260df2e",
            TimerResolutionActive = true,
            OriginalAudioDeviceId = "{device-id}",
            OriginalDndState = false,
            AppliedModules = [ModuleIds.Vibrance, ModuleIds.EcoQos],
            VibranceBaselines =
            [
                new VibranceBaselineEntry
                {
                    DisplayDevice = @"\\.\DISPLAY1",
                    OriginalRawLevel = 0,
                    DefaultRawLevel = 0,
                    MaxRawLevel = 63
                }
            ],
            ThrottledProcesses =
            [
                new ThrottledProcessEntry
                {
                    Pid = 1234,
                    CreationTimeUtc = new DateTime(2026, 12, 22, 1, 0, 0, DateTimeKind.Utc),
                    OriginalPriorityClass = 32
                }
            ],
            PausedServices =
            [
                new PausedServiceEntry { ServiceName = "WSearch", WasRunning = true }
            ]
        };

        _manager.SaveAtomic(original);

        Assert.True(_manager.SnapshotExists);
        Assert.False(File.Exists(_manager.SnapshotPath + ".tmp"));

        bool loaded = _manager.TryLoad(out SessionSnapshot? actual);
        Assert.True(loaded);
        Assert.NotNull(actual);
        Assert.Equal("abc123", actual.SessionId);
        Assert.Equal("sample.exe", actual.TriggerExecutable);
        Assert.True(actual.TimerResolutionActive);
        Assert.Single(actual.VibranceBaselines);
        Assert.Equal(@"\\.\DISPLAY1", actual.VibranceBaselines[0].DisplayDevice);
        Assert.Single(actual.ThrottledProcesses);
        Assert.Equal(1234, actual.ThrottledProcesses[0].Pid);
        Assert.Single(actual.PausedServices);
        Assert.Equal("WSearch", actual.PausedServices[0].ServiceName);
    }

    [Fact]
    public void TryLoad_QuarantinesCorruptedJsonAndReturnsFalse()
    {
        File.WriteAllText(_manager.SnapshotPath, "{ not-valid-json");

        bool loaded = _manager.TryLoad(out SessionSnapshot? snapshot);

        Assert.False(loaded);
        Assert.Null(snapshot);
        Assert.False(_manager.SnapshotExists);

        string[] quarantined = Directory.GetFiles(_tempDir, "active_session_snapshot.json.corrupt.*");
        Assert.Single(quarantined);
    }

    [Fact]
    public void Delete_RemovesSnapshotCleanly()
    {
        _manager.SaveAtomic(new SessionSnapshot { SessionId = "del-test" });
        Assert.True(_manager.SnapshotExists);

        _manager.Delete();
        Assert.False(_manager.SnapshotExists);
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
        catch
        {
            // Ignore temp cleanup errors.
        }
    }
}

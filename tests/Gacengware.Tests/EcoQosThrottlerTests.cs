using Gacengware.Core;
using Gacengware.Modules;

namespace Gacengware.Tests;

public sealed class EcoQosThrottlerTests : IDisposable
{
    private readonly string _tempDir;
    private readonly Logger _logger;

    public EcoQosThrottlerTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"gacengware-eco-{Guid.NewGuid():N}");
        _logger = new Logger(_tempDir);
    }

    [Theory]
    [InlineData("csrss")]
    [InlineData("dwm.exe")]
    [InlineData("audiodg")]
    [InlineData("vgc")]
    [InlineData("EasyAntiCheat")]
    [InlineData("Gacengware")]
    public void HardDenylist_BlocksCriticalWindowsAndAntiCheatProcesses(string processName)
    {
        Assert.True(EcoQosThrottler.IsProcessProtected(processName));
    }

    [Fact]
    public void Apply_ThrottlesTargetProcessesSkipsActiveGameAndExcluded()
    {
        var t0 = new DateTime(2026, 12, 22, 1, 0, 0, DateTimeKind.Utc);
        var backend = new FakeThrottleBackend(
        [
            new ProcessEntryInfo(101, "chrome", t0),
            new ProcessEntryInfo(102, "discord", t0),
            new ProcessEntryInfo(103, "mygame", t0),
            new ProcessEntryInfo(104, "dwm", t0)
        ]);
        var module = new EcoQosThrottler(backend, _logger);

        var context = new SessionContext { TriggerExecutable = "mygame.exe" };
        var snapshot = new SessionSnapshot();
        var profile = CreateProfile(["chrome", "discord", "mygame", "dwm"], excluded: ["discord"]);

        ModuleResult res = module.Apply(context, profile, snapshot);

        Assert.True(res.Success);
        Assert.Equal([101], backend.ThrottledPids);
        Assert.Single(snapshot.ThrottledProcesses);
        Assert.Equal(101, snapshot.ThrottledProcesses[0].Pid);
        Assert.Contains(ModuleIds.EcoQos, snapshot.AppliedModules);
    }

    [Fact]
    public void Restore_RestoresMatchingPidAndSkipsReusedPidWithDifferentCreationTime()
    {
        var origTime = new DateTime(2026, 12, 22, 1, 0, 0, DateTimeKind.Utc);
        var newTime = new DateTime(2026, 12, 22, 2, 0, 0, DateTimeKind.Utc);
        var backend = new FakeThrottleBackend(
        [
            new ProcessEntryInfo(201, "chrome", origTime),
            new ProcessEntryInfo(202, "notepad", newTime) // reused PID
        ]);
        var module = new EcoQosThrottler(backend, _logger);

        var snapshot = new SessionSnapshot
        {
            ThrottledProcesses =
            [
                new ThrottledProcessEntry { Pid = 201, CreationTimeUtc = origTime, OriginalPriorityClass = 32 },
                new ThrottledProcessEntry { Pid = 202, CreationTimeUtc = origTime, OriginalPriorityClass = 32 }
            ]
        };

        ModuleResult res = module.Restore(snapshot);

        Assert.True(res.Success);
        Assert.Equal([201], backend.RestoredPids);
        Assert.Contains(202, backend.SkippedReusedPids);
    }

    private static EffectiveProfile CreateProfile(List<string> targets, List<string> excluded) => new()
    {
        ProfileId = "global",
        Name = "Global Default",
        Vibrance = new VibranceSettings(),
        EcoQos = new EcoQosSettings { Enabled = true, TargetProcesses = targets, ExcludedProcesses = excluded },
        PowerTimer = new PowerTimerSettings(),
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

    private sealed class FakeThrottleBackend(List<ProcessEntryInfo> procs) : IProcessThrottleBackend
    {
        public List<int> ThrottledPids { get; } = [];
        public List<int> RestoredPids { get; } = [];
        public List<int> SkippedReusedPids { get; } = [];

        public IReadOnlyList<ProcessEntryInfo> EnumerateProcesses() => procs;

        public bool TryThrottle(int pid, out DateTime creationTimeUtc, out uint originalPriorityClass)
        {
            ProcessEntryInfo? match = procs.FirstOrDefault(p => p.Pid == pid);
            if (match is null)
            {
                creationTimeUtc = DateTime.MinValue;
                originalPriorityClass = 0;
                return false;
            }

            ThrottledPids.Add(pid);
            creationTimeUtc = match.CreationTimeUtc;
            originalPriorityClass = 32;
            return true;
        }

        public bool TryRestore(int pid, DateTime expectedCreationTimeUtc, uint originalPriorityClass)
        {
            ProcessEntryInfo? match = procs.FirstOrDefault(p => p.Pid == pid);
            if (match is null)
            {
                return true;
            }

            if (Math.Abs((match.CreationTimeUtc - expectedCreationTimeUtc).TotalMilliseconds) >= 100)
            {
                SkippedReusedPids.Add(pid);
                return true;
            }

            RestoredPids.Add(pid);
            return true;
        }
    }
}

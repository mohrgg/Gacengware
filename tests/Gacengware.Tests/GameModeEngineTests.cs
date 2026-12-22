using Gacengware.Core;

namespace Gacengware.Tests;

public sealed class GameModeEngineTests : IDisposable
{
    private readonly string _tempDir;
    private readonly Logger _logger;
    private readonly ConfigManager _config;
    private readonly SnapshotManager _snapshot;

    public GameModeEngineTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"gacengware-eng-{Guid.NewGuid():N}");
        _logger = new Logger(_tempDir);
        _config = new ConfigManager(_logger, _tempDir);
        _snapshot = new SnapshotManager(_logger, _tempDir);
    }

    [Fact]
    public async Task ManualToggle_OnSavesSnapshotThenOffRestoresAndDeletesSnapshot()
    {
        var events = new List<string>();
        var vibrance = new RecordingFakeModule(ModuleIds.Vibrance, "Vibrance", events, _snapshot);
        var ecoQos = new RecordingFakeModule(ModuleIds.EcoQos, "EcoQoS", events, _snapshot);

        using var engine = new GameModeEngine(_config, _snapshot, _logger, [vibrance, ecoQos], isAdminOverride: true);

        await engine.ToggleManualModeAsync();
        EngineStatusSnapshot active = engine.GetStatus();

        Assert.Equal(GameModeState.ActiveInGame, active.State);
        Assert.True(active.IsManualMode);
        Assert.True(_snapshot.SnapshotExists);
        Assert.True(vibrance.SawSnapshotBeforeApply);
        Assert.True(ecoQos.SawSnapshotBeforeApply);

        await engine.ToggleManualModeAsync();
        EngineStatusSnapshot idle = engine.GetStatus();

        Assert.Equal(GameModeState.Idle, idle.State);
        Assert.False(idle.IsManualMode);
        Assert.False(_snapshot.SnapshotExists);
        Assert.Equal(1, vibrance.RestoreCount);
        Assert.Equal(1, ecoQos.RestoreCount);
    }

    [Fact]
    public async Task RecoverIfNeeded_RestoresOrphanSnapshotAndDeletesIt()
    {
        _snapshot.SaveAtomic(new SessionSnapshot
        {
            SessionId = "orphan-1",
            TriggerExecutable = "crashed-game.exe",
            AppliedModules = [ModuleIds.Vibrance]
        });

        var vibrance = new RecordingFakeModule(ModuleIds.Vibrance, "Vibrance", [], _snapshot);
        using var engine = new GameModeEngine(_config, _snapshot, _logger, [vibrance], isAdminOverride: true);

        await engine.RecoverIfNeededAsync();

        Assert.Equal(1, vibrance.RestoreCount);
        Assert.False(_snapshot.SnapshotExists);
        Assert.False(engine.GetStatus().NeedsRecovery);
        Assert.Equal(GameModeState.Idle, engine.GetStatus().State);
    }

    [Fact]
    public async Task RestoreFailure_IsIsolatedAndSetsNeedsRecoveryUntilRetrySucceeds()
    {
        var vibrance = new RecordingFakeModule(ModuleIds.Vibrance, "Vibrance", [], _snapshot)
        {
            ThrowOnRestore = true
        };
        var ecoQos = new RecordingFakeModule(ModuleIds.EcoQos, "EcoQoS", [], _snapshot);

        using var engine = new GameModeEngine(_config, _snapshot, _logger, [vibrance, ecoQos], isAdminOverride: true);

        await engine.SetManualModeAsync(true);
        await engine.SetManualModeAsync(false);

        Assert.Equal(1, vibrance.RestoreCount);
        Assert.Equal(1, ecoQos.RestoreCount); // Still restored even though vibrance threw.
        Assert.True(_snapshot.SnapshotExists);
        Assert.True(engine.GetStatus().NeedsRecovery);

        // Retry succeeds once error clears.
        vibrance.ThrowOnRestore = false;
        await engine.RestoreAllNowAsync();

        Assert.False(_snapshot.SnapshotExists);
        Assert.False(engine.GetStatus().NeedsRecovery);
        Assert.Equal(GameModeState.Idle, engine.GetStatus().State);
    }

    [Fact]
    public async Task AutoDetect_FocusTransitionsUpdateStateAndNotifyModules()
    {
        ProfilesDocument doc = _config.LoadProfiles();
        doc.Overrides.Add(new GameProfileOverride
        {
            ProfileId = "demo-game",
            Name = "Demo Game",
            MatchExecutables = ["demogame.exe"]
        });
        _config.SaveProfiles(doc);

        var vibrance = new RecordingFakeModule(ModuleIds.Vibrance, "Vibrance", [], _snapshot);
        using var engine = new GameModeEngine(_config, _snapshot, _logger, [vibrance], isAdminOverride: true);

        await engine.OnGameFocusChangedAsync("demogame.exe", new IntPtr(100));
        Assert.Equal(GameModeState.ActiveInGame, engine.GetStatus().State);
        Assert.Equal("Demo Game", engine.GetStatus().ActiveProfileName);

        await engine.OnGameFocusChangedAsync("chrome.exe", new IntPtr(200));
        Assert.Equal(GameModeState.GameBackground, engine.GetStatus().State);
        Assert.Equal([false], vibrance.FocusEvents);

        await engine.OnGameFocusChangedAsync("demogame.exe", new IntPtr(100));
        Assert.Equal(GameModeState.ActiveInGame, engine.GetStatus().State);
        Assert.Equal([false, true], vibrance.FocusEvents);

        await engine.OnTrackedGameExitedAsync(immediate: true);
        Assert.Equal(GameModeState.Idle, engine.GetStatus().State);
        Assert.False(_snapshot.SnapshotExists);
    }

    [Fact]
    public async Task ToggleQuickTile_PersistsChangesAcrossReload()
    {
        using var engine = new GameModeEngine(_config, _snapshot, _logger, [], isAdminOverride: true);

        AppSettings beforeSettings = _config.LoadSettings();
        ProfilesDocument beforeProfiles = _config.LoadProfiles();

        await engine.ToggleQuickTileAsync(ModuleIds.AutoDetect);
        await engine.ToggleQuickTileAsync(ModuleIds.Vibrance);
        await engine.ToggleQuickTileAsync(ModuleIds.EcoQos);
        await engine.ToggleQuickTileAsync(ModuleIds.PowerTimer);
        await engine.ToggleQuickTileAsync(ModuleIds.Audio);
        await engine.ToggleQuickTileAsync(ModuleIds.SystemServices);

        var reloadedConfig = new ConfigManager(_logger, _tempDir);
        AppSettings afterSettings = reloadedConfig.LoadSettings();
        ProfilesDocument afterProfiles = reloadedConfig.LoadProfiles();

        Assert.Equal(!beforeSettings.AutoDetectEnabled, afterSettings.AutoDetectEnabled);
        Assert.Equal(!beforeProfiles.GlobalDefault.Vibrance.Enabled, afterProfiles.GlobalDefault.Vibrance.Enabled);
        Assert.Equal(!beforeProfiles.GlobalDefault.EcoQos.Enabled, afterProfiles.GlobalDefault.EcoQos.Enabled);
        Assert.Equal(!beforeProfiles.GlobalDefault.PowerTimer.Enabled, afterProfiles.GlobalDefault.PowerTimer.Enabled);
        Assert.Equal(!beforeProfiles.GlobalDefault.Audio.Enabled, afterProfiles.GlobalDefault.Audio.Enabled);
        Assert.Equal(!beforeProfiles.GlobalDefault.SystemServices.Enabled, afterProfiles.GlobalDefault.SystemServices.Enabled);
    }

    [Fact]
    public async Task ManualMode_IgnoresBackgroundFocusChanges()
    {
        var vibrance = new RecordingFakeModule(ModuleIds.Vibrance, "Vibrance", [], _snapshot);
        using var engine = new GameModeEngine(_config, _snapshot, _logger, [vibrance], isAdminOverride: true);

        await engine.SetManualModeAsync(true);
        await engine.OnGameFocusChangedAsync("chrome.exe", new IntPtr(200));

        Assert.Equal(GameModeState.ActiveInGame, engine.GetStatus().State);
        Assert.Empty(vibrance.FocusEvents);
    }

    [Fact]
    public async Task StandardUser_SkipsAdminOnlyModulesWithoutFailingSession()
    {
        var vibrance = new RecordingFakeModule(ModuleIds.Vibrance, "Vibrance", [], _snapshot, requiresAdmin: false);
        var sysSvc = new RecordingFakeModule(ModuleIds.SystemServices, "DND & Services", [], _snapshot, requiresAdmin: true);

        using var engine = new GameModeEngine(_config, _snapshot, _logger, [vibrance, sysSvc], isAdminOverride: false);

        await engine.SetManualModeAsync(true);

        Assert.Equal(GameModeState.ActiveInGame, engine.GetStatus().State);
        Assert.Equal(1, vibrance.ApplyCount);
        Assert.Equal(0, sysSvc.ApplyCount);
    }

    [Fact]
    public async Task Cooldown_CancelsWhenGameRefocusesBeforeExpiry()
    {
        AppSettings settings = _config.LoadSettings();
        settings.CooldownSeconds = 2;
        _config.SaveSettings(settings);

        ProfilesDocument doc = _config.LoadProfiles();
        doc.Overrides.Add(new GameProfileOverride
        {
            ProfileId = "demo-game",
            Name = "Demo Game",
            MatchExecutables = ["demogame.exe"]
        });
        _config.SaveProfiles(doc);

        var vibrance = new RecordingFakeModule(ModuleIds.Vibrance, "Vibrance", [], _snapshot);
        using var engine = new GameModeEngine(_config, _snapshot, _logger, [vibrance], isAdminOverride: true);

        await engine.OnGameFocusChangedAsync("demogame.exe", new IntPtr(100));
        await engine.OnTrackedGameExitedAsync(immediate: false);
        Assert.Equal(GameModeState.Cooldown, engine.GetStatus().State);

        await engine.OnGameFocusChangedAsync("demogame.exe", new IntPtr(100));
        await Task.Delay(250);

        Assert.Equal(GameModeState.ActiveInGame, engine.GetStatus().State);
        Assert.Equal(0, vibrance.RestoreCount);
    }

    [Fact]
    public async Task CrashRecovery_EndToEndAcrossNewEngineInstance()
    {
        var module1 = new RecordingFakeModule(ModuleIds.Vibrance, "Vibrance", [], _snapshot);
        using (var engine1 = new GameModeEngine(_config, _snapshot, _logger, [module1], isAdminOverride: true))
        {
            await engine1.SetManualModeAsync(true);
            Assert.True(_snapshot.SnapshotExists);
        }

        // Simulate abrupt restart on the same data directory with a fresh engine & module.
        var module2 = new RecordingFakeModule(ModuleIds.Vibrance, "Vibrance", [], _snapshot);
        using var engine2 = new GameModeEngine(_config, _snapshot, _logger, [module2], isAdminOverride: true);

        await engine2.RecoverIfNeededAsync();

        Assert.Equal(1, module2.RestoreCount);
        Assert.False(_snapshot.SnapshotExists);
        Assert.False(engine2.GetStatus().NeedsRecovery);
        Assert.Equal(GameModeState.Idle, engine2.GetStatus().State);
    }

    [Fact]
    public async Task AutoDetect_TriggersOnWatchedExecutableUsingGlobalDefault()
    {
        ProfilesDocument doc = _config.LoadProfiles();
        doc.WatchedExecutables.Add("anygame.exe");
        _config.SaveProfiles(doc);

        var vibrance = new RecordingFakeModule(ModuleIds.Vibrance, "Vibrance", [], _snapshot);
        using var engine = new GameModeEngine(_config, _snapshot, _logger, [vibrance], isAdminOverride: true);

        await engine.OnGameFocusChangedAsync("anygame.exe", new IntPtr(555));
        Assert.Equal(GameModeState.ActiveInGame, engine.GetStatus().State);
        Assert.Equal("Global Default", engine.GetStatus().ActiveProfileName);
        Assert.True(engine.ShouldTrackGameExit);

        await engine.OnGameFocusChangedAsync("discord.exe", new IntPtr(777));
        Assert.Equal(GameModeState.GameBackground, engine.GetStatus().State);
        Assert.Equal([false], vibrance.FocusEvents);

        await engine.OnGameFocusChangedAsync("anygame.exe", new IntPtr(555));
        Assert.Equal(GameModeState.ActiveInGame, engine.GetStatus().State);
        Assert.Equal([false, true], vibrance.FocusEvents);
    }

    [Fact]
    public async Task ManualTurnOn_DoesNotPromoteFailedRecoverySnapshot()
    {
        var vibrance = new RecordingFakeModule(ModuleIds.Vibrance, "Vibrance", [], _snapshot)
        {
            ThrowOnRestore = true
        };
        using var engine = new GameModeEngine(_config, _snapshot, _logger, [vibrance], isAdminOverride: true);

        await engine.SetManualModeAsync(true);
        Assert.Equal(1, vibrance.ApplyCount);

        // Turn OFF fails restore -> NeedsRecovery=true, State=Idle.
        await engine.SetManualModeAsync(false);
        Assert.True(engine.GetStatus().NeedsRecovery);
        Assert.Equal(GameModeState.Idle, engine.GetStatus().State);

        // Turn ON while still failing must NOT promote the stale snapshot.
        await engine.SetManualModeAsync(true);
        Assert.True(engine.GetStatus().NeedsRecovery);
        Assert.Equal(GameModeState.Idle, engine.GetStatus().State);
        Assert.Equal(1, vibrance.ApplyCount);

        // Once error clears, Turn ON cleanly recovers the orphan snapshot and starts a fresh session.
        vibrance.ThrowOnRestore = false;
        await engine.SetManualModeAsync(true);
        Assert.False(engine.GetStatus().NeedsRecovery);
        Assert.Equal(GameModeState.ActiveInGame, engine.GetStatus().State);
        Assert.Equal(2, vibrance.ApplyCount);
    }

    [Fact]
    public async Task Cooldown_ExpiresAndRestoresBaselineAfterConfiguredSeconds()
    {
        AppSettings settings = _config.LoadSettings();
        settings.CooldownSeconds = 1;
        _config.SaveSettings(settings);

        ProfilesDocument doc = _config.LoadProfiles();
        doc.WatchedExecutables.Add("timedgame.exe");
        _config.SaveProfiles(doc);

        var vibrance = new RecordingFakeModule(ModuleIds.Vibrance, "Vibrance", [], _snapshot);
        using var engine = new GameModeEngine(_config, _snapshot, _logger, [vibrance], isAdminOverride: true);

        await engine.OnGameFocusChangedAsync("timedgame.exe", new IntPtr(321));
        Assert.Equal(GameModeState.ActiveInGame, engine.GetStatus().State);

        await engine.OnTrackedGameExitedAsync(immediate: false);
        Assert.Equal(GameModeState.Cooldown, engine.GetStatus().State);

        await Task.Delay(1350);

        Assert.Equal(GameModeState.Idle, engine.GetStatus().State);
        Assert.Equal(1, vibrance.RestoreCount);
        Assert.False(_snapshot.SnapshotExists);
    }

    [Fact]
    public async Task ToggleQuickTile_BlocksOptimizationModulesWhileSessionActive()
    {
        var vibrance = new RecordingFakeModule(ModuleIds.Vibrance, "Vibrance", [], _snapshot);
        using var engine = new GameModeEngine(_config, _snapshot, _logger, [vibrance], isAdminOverride: true);

        ProfilesDocument beforeProfiles = _config.LoadProfiles();
        await engine.SetManualModeAsync(true);
        Assert.True(engine.GetStatus().AreModulesLocked);

        // All 5 optimization modules must be blocked while active.
        await engine.ToggleQuickTileAsync(ModuleIds.Vibrance);
        await engine.ToggleQuickTileAsync(ModuleIds.EcoQos);
        await engine.ToggleQuickTileAsync(ModuleIds.PowerTimer);
        await engine.ToggleQuickTileAsync(ModuleIds.Audio);
        await engine.ToggleQuickTileAsync(ModuleIds.SystemServices);

        ProfilesDocument duringProfiles = _config.LoadProfiles();
        Assert.Equal(beforeProfiles.GlobalDefault.Vibrance.Enabled, duringProfiles.GlobalDefault.Vibrance.Enabled);
        Assert.Equal(beforeProfiles.GlobalDefault.EcoQos.Enabled, duringProfiles.GlobalDefault.EcoQos.Enabled);
        Assert.Equal(beforeProfiles.GlobalDefault.PowerTimer.Enabled, duringProfiles.GlobalDefault.PowerTimer.Enabled);
        Assert.Equal(beforeProfiles.GlobalDefault.Audio.Enabled, duringProfiles.GlobalDefault.Audio.Enabled);
        Assert.Equal(beforeProfiles.GlobalDefault.SystemServices.Enabled, duringProfiles.GlobalDefault.SystemServices.Enabled);

        // Auto-detect toggle remains allowed while active.
        bool autoBefore = _config.LoadSettings().AutoDetectEnabled;
        await engine.ToggleQuickTileAsync(ModuleIds.AutoDetect);
        Assert.Equal(!autoBefore, _config.LoadSettings().AutoDetectEnabled);

        // Turning off Game Mode unlocks module toggles again.
        await engine.SetManualModeAsync(false);
        Assert.False(engine.GetStatus().AreModulesLocked);
        await engine.ToggleQuickTileAsync(ModuleIds.Vibrance);
        Assert.Equal(!beforeProfiles.GlobalDefault.Vibrance.Enabled, _config.LoadProfiles().GlobalDefault.Vibrance.Enabled);
    }

    [Fact]
    public async Task ActiveGameInfo_TracksExecutablePathDisplayNameAndLastModuleResults()
    {
        ProfilesDocument doc = _config.LoadProfiles();
        doc.WatchedExecutables.Add("cs2.exe");
        _config.SaveProfiles(doc);

        var vibrance = new RecordingFakeModule(ModuleIds.Vibrance, "Vibrance", [], _snapshot);
        using var engine = new GameModeEngine(_config, _snapshot, _logger, [vibrance], isAdminOverride: true);

        await engine.OnGameFocusChangedAsync(
            "cs2.exe",
            new IntPtr(999),
            @"C:\Games\CS2\cs2.exe",
            "Counter-Strike 2");

        EngineStatusSnapshot status = engine.GetStatus();
        Assert.Equal(GameModeState.ActiveInGame, status.State);
        Assert.Equal("Counter-Strike 2", status.ActiveGameDisplayName);
        Assert.Equal(@"C:\Games\CS2\cs2.exe", status.TriggerExecutablePath);
        Assert.True(status.AreModulesLocked);
        Assert.True(status.LastModuleResults.ContainsKey(ModuleIds.Vibrance));

        await engine.OnTrackedGameExitedAsync(immediate: true);
        EngineStatusSnapshot idle = engine.GetStatus();
        Assert.Null(idle.ActiveGameDisplayName);
        Assert.Null(idle.TriggerExecutablePath);
        Assert.Empty(idle.LastModuleResults);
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

    private sealed class RecordingFakeModule(
        string moduleId,
        string displayName,
        List<string> events,
        SnapshotManager snapshotManager,
        bool requiresAdmin = false) : IOptimizationModule
    {
        public string ModuleId { get; } = moduleId;
        public string DisplayName { get; } = displayName;
        public bool RequiresAdmin { get; } = requiresAdmin;
        public bool IsAvailable => true;

        public bool SawSnapshotBeforeApply { get; private set; }
        public int ApplyCount { get; private set; }
        public int RestoreCount { get; private set; }
        public bool ThrowOnRestore { get; set; }
        public List<bool> FocusEvents { get; } = [];

        public ModuleResult CaptureBaseline(SessionContext context, SessionSnapshot snapshot)
        {
            events.Add($"baseline:{ModuleId}");
            return ModuleResult.Ok();
        }

        public ModuleResult Apply(SessionContext context, EffectiveProfile profile, SessionSnapshot snapshot)
        {
            SawSnapshotBeforeApply = snapshotManager.SnapshotExists;
            ApplyCount++;
            snapshot.AppliedModules.Add(ModuleId);
            events.Add($"apply:{ModuleId}");
            return ModuleResult.Ok();
        }

        public ModuleResult OnFocusChanged(
            SessionContext context,
            bool isInForeground,
            EffectiveProfile profile,
            SessionSnapshot snapshot)
        {
            FocusEvents.Add(isInForeground);
            events.Add($"focus:{ModuleId}:{isInForeground}");
            return ModuleResult.Ok();
        }

        public ModuleResult Restore(SessionSnapshot snapshot)
        {
            RestoreCount++;
            events.Add($"restore:{ModuleId}");
            if (ThrowOnRestore)
            {
                throw new InvalidOperationException("Simulated restore failure");
            }
            return ModuleResult.Ok();
        }
    }
}

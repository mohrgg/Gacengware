namespace Gacengware.Core;

public sealed class GameModeEngine : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ConfigManager _config;
    private readonly SnapshotManager _snapshotManager;
    private readonly Logger _logger;
    private readonly IReadOnlyList<IOptimizationModule> _modules;
    private readonly bool _isAdmin;

    private AppSettings _settings;
    private ProfilesDocument _profiles;
    private GameModeState _state = GameModeState.Idle;
    private bool _isManualMode;
    private bool _needsRecovery;
    private string? _triggerExecutable;
    private string? _triggerExecutablePath;
    private string? _activeGameDisplayName;
    private IntPtr _gameWindowHandle;
    private SessionSnapshot? _activeSnapshot;
    private EffectiveProfile _activeProfile;
    private readonly Dictionary<string, string> _lastModuleResults = new(StringComparer.OrdinalIgnoreCase);
    private string _lastStatusMessage = "Standby — system at baseline.";
    private CancellationTokenSource? _cooldownCts;
    private bool _disposed;

    public event Action<EngineStatusSnapshot>? StatusChanged;

    public bool ShouldTrackGameExit =>
        _state != GameModeState.Idle && !_isManualMode && !string.IsNullOrWhiteSpace(_triggerExecutable);

    public string? ActiveTriggerExecutable => _triggerExecutable;

    public GameModeEngine(
        ConfigManager config,
        SnapshotManager snapshotManager,
        Logger logger,
        IReadOnlyList<IOptimizationModule> modules,
        bool? isAdminOverride = null)
    {
        _config = config;
        _snapshotManager = snapshotManager;
        _logger = logger;
        _modules = modules;
        _isAdmin = isAdminOverride ?? PrivilegeHelper.IsAdministrator();

        _settings = _config.LoadSettings();
        _profiles = _config.LoadProfiles();
        _activeProfile = ConfigManager.ResolveProfile(_profiles, null);
    }

    public EngineStatusSnapshot GetStatus()
    {
        var availability = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (IOptimizationModule module in _modules)
        {
            availability[module.ModuleId] = module.IsAvailable;
        }

        return new EngineStatusSnapshot
        {
            State = _state,
            IsManualMode = _isManualMode,
            AutoDetectEnabled = _settings.AutoDetectEnabled,
            SmartAutoDetectEnabled = _settings.SmartAutoDetectEnabled,
            ActiveProfileName = _activeProfile.Name,
            TriggerExecutable = _triggerExecutable,
            TriggerExecutablePath = _triggerExecutablePath,
            ActiveGameDisplayName = _activeGameDisplayName,
            NeedsRecovery = _needsRecovery,
            LastStatusMessage = _lastStatusMessage,
            IsAdmin = _isAdmin,
            EffectiveProfile = ConfigManager.ResolveProfile(_profiles, _triggerExecutable),
            ModuleAvailability = availability,
            LastModuleResults = new Dictionary<string, string>(_lastModuleResults, StringComparer.OrdinalIgnoreCase)
        };
    }

    public async Task RecoverIfNeededAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!_snapshotManager.TryLoad(out SessionSnapshot? orphan) || orphan is null)
            {
                return;
            }

            _logger.Warn($"Crash recovery triggered for session '{orphan.SessionId}' (trigger: {orphan.TriggerExecutable}).");
            RestoreResult result = RestoreModulesFromSnapshot(orphan);

            if (result.AllSucceeded)
            {
                _snapshotManager.Delete();
                _activeSnapshot = null;
                _needsRecovery = false;
                _state = GameModeState.Idle;
                _isManualMode = false;
                _triggerExecutable = null;
                _triggerExecutablePath = null;
                _activeGameDisplayName = null;
                _gameWindowHandle = IntPtr.Zero;
                _lastModuleResults.Clear();
                _lastStatusMessage = "Recovered previous session cleanly.";
                _logger.Info("Startup crash recovery completed cleanly.");
            }
            else
            {
                _activeSnapshot = orphan;
                _needsRecovery = true;
                _state = GameModeState.Idle;
                _lastStatusMessage = $"Recovery incomplete: {string.Join("; ", result.Failures)}";
                _logger.Error($"Startup crash recovery incomplete: {_lastStatusMessage}");
            }
        }
        finally
        {
            _gate.Release();
        }

        RaiseStatusChanged();
    }

    public Task ToggleManualModeAsync() => SetManualModeAsync(!_isManualMode);

    public async Task SetManualModeAsync(bool enable)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            CancelCooldownLocked();

            if (enable)
            {
                if (_state == GameModeState.ActiveInGame && _isManualMode)
                {
                    return;
                }

                // If a previous rollback failed, retry restoring it before starting a fresh session.
                if (_needsRecovery && _activeSnapshot is not null)
                {
                    RestoreResult retryResult = RestoreModulesFromSnapshot(_activeSnapshot);
                    if (!retryResult.AllSucceeded)
                    {
                        _lastStatusMessage = $"Recovery still incomplete: {string.Join("; ", retryResult.Failures)}";
                        _logger.Error($"Cannot start new session: {_lastStatusMessage}");
                        return;
                    }

                    _snapshotManager.Delete();
                    _activeSnapshot = null;
                    _needsRecovery = false;
                    _state = GameModeState.Idle;
                    _triggerExecutable = null;
                    _triggerExecutablePath = null;
                    _activeGameDisplayName = null;
                    _gameWindowHandle = IntPtr.Zero;
                    _lastModuleResults.Clear();
                    _activeProfile = ConfigManager.ResolveProfile(_profiles, null);
                }

                // If auto session was already active, promote it to manual so it stays on.
                if (_activeSnapshot is not null && !_needsRecovery && _state != GameModeState.Idle)
                {
                    _isManualMode = true;
                    _state = GameModeState.ActiveInGame;
                    _lastStatusMessage = "Manual Game Mode active.";
                    _logger.Info("Promoted active session to manual Game Mode.");
                    ApplyFocusChangeLocked(inForeground: true);
                }
                else
                {
                    StartSessionLocked(triggerExecutable: "manual", windowHandle: IntPtr.Zero, isManual: true);
                }
            }
            else
            {
                _isManualMode = false;
                if (_activeSnapshot is not null)
                {
                    EndSessionLocked("Manual Game Mode stopped — baseline restored.");
                }
                else
                {
                    _state = GameModeState.Idle;
                    _triggerExecutable = null;
                    _lastStatusMessage = "Standby — system at baseline.";
                }
            }
        }
        finally
        {
            _gate.Release();
        }

        RaiseStatusChanged();
    }

    public async Task OnGameFocusChangedAsync(
        string? executableName,
        IntPtr windowHandle,
        string? executablePath = null,
        string? displayName = null,
        bool isFullscreenOnMonitor = false)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!_settings.AutoDetectEnabled || _isManualMode)
            {
                return;
            }

            bool isMatchedGame = SmartGameDetector.IsDetectedAsGame(
                executableName,
                executablePath,
                isFullscreenOnMonitor,
                _profiles,
                _settings.SmartAutoDetectEnabled);

            if (isMatchedGame)
            {
                CancelCooldownLocked();
                string exe = executableName!;
                _gameWindowHandle = windowHandle;

                if (_activeSnapshot is null)
                {
                    StartSessionLocked(exe, windowHandle, isManual: false, executablePath, displayName);
                }
                else if (_state != GameModeState.ActiveInGame)
                {
                    _triggerExecutable = exe;
                    _triggerExecutablePath = executablePath ?? _triggerExecutablePath;
                    _activeGameDisplayName = string.IsNullOrWhiteSpace(displayName)
                        ? (_activeGameDisplayName ?? ConfigManager.NormalizeExecutableName(exe))
                        : displayName;
                    _activeProfile = ConfigManager.ResolveProfile(_profiles, exe);
                    _state = GameModeState.ActiveInGame;
                    _lastStatusMessage = $"{_activeGameDisplayName} active in foreground.";
                    ApplyFocusChangeLocked(inForeground: true);
                }
            }
            else if (_activeSnapshot is not null && _state == GameModeState.ActiveInGame)
            {
                _state = GameModeState.GameBackground;
                _lastStatusMessage = $"{_activeGameDisplayName ?? _activeProfile.Name} in background (Alt+Tab).";
                ApplyFocusChangeLocked(inForeground: false);
            }
        }
        finally
        {
            _gate.Release();
        }

        RaiseStatusChanged();
    }

    public async Task OnTrackedGameExitedAsync(bool immediate = false)
    {
        CancellationToken? waitToken = null;
        int cooldownSeconds = 0;

        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_isManualMode || _activeSnapshot is null)
            {
                return;
            }

            cooldownSeconds = _settings.CooldownSeconds;
            if (immediate || cooldownSeconds <= 0)
            {
                CancelCooldownLocked();
                EndSessionLocked("Game exited — baseline restored.");
            }
            else
            {
                CancelCooldownLocked();
                _state = GameModeState.Cooldown;
                _lastStatusMessage = $"Game exited — restoring in {cooldownSeconds}s.";
                _cooldownCts = new CancellationTokenSource();
                waitToken = _cooldownCts.Token;
            }
        }
        finally
        {
            _gate.Release();
        }

        RaiseStatusChanged();

        if (waitToken is { } token)
        {
            _ = RunCooldownAsync(cooldownSeconds, token);
        }
    }

    public async Task RestoreAllNowAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            CancelCooldownLocked();
            _isManualMode = false;

            SessionSnapshot? snapshot = _activeSnapshot;
            if (snapshot is null)
            {
                _snapshotManager.TryLoad(out snapshot);
            }

            if (snapshot is null)
            {
                _state = GameModeState.Idle;
                _triggerExecutable = null;
                _triggerExecutablePath = null;
                _activeGameDisplayName = null;
                _gameWindowHandle = IntPtr.Zero;
                _needsRecovery = false;
                _lastModuleResults.Clear();
                _lastStatusMessage = "System already at baseline.";
                _activeProfile = ConfigManager.ResolveProfile(_profiles, null);
                return;
            }

            RestoreResult result = RestoreModulesFromSnapshot(snapshot);
            if (result.AllSucceeded)
            {
                _snapshotManager.Delete();
                _activeSnapshot = null;
                _state = GameModeState.Idle;
                _triggerExecutable = null;
                _triggerExecutablePath = null;
                _activeGameDisplayName = null;
                _gameWindowHandle = IntPtr.Zero;
                _needsRecovery = false;
                _lastModuleResults.Clear();
                _activeProfile = ConfigManager.ResolveProfile(_profiles, null);
                _lastStatusMessage = "All settings restored to baseline.";
                _logger.Info("RestoreAllNow completed cleanly.");
            }
            else
            {
                _activeSnapshot = snapshot;
                _needsRecovery = true;
                _lastStatusMessage = $"Partial restore: {string.Join("; ", result.Failures)}";
                _logger.Error($"RestoreAllNow incomplete: {_lastStatusMessage}");
            }
        }
        finally
        {
            _gate.Release();
        }

        RaiseStatusChanged();
    }

    public async Task ToggleQuickTileAsync(string tileId)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_state != GameModeState.Idle && tileId != ModuleIds.AutoDetect)
            {
                _lastStatusMessage = "Turn off Game Mode to change active modules.";
                _logger.Info($"Blocked toggle for '{tileId}' while session is active ({_state}).");
                return;
            }

            switch (tileId)
            {
                case ModuleIds.AutoDetect:
                    _settings.AutoDetectEnabled = !_settings.AutoDetectEnabled;
                    _config.SaveSettings(_settings);
                    _lastStatusMessage = _settings.AutoDetectEnabled
                        ? "Auto-detect enabled."
                        : "Auto-detect paused (manual mode only).";
                    break;

                case ModuleIds.Vibrance:
                    _profiles.GlobalDefault.Vibrance.Enabled = !_profiles.GlobalDefault.Vibrance.Enabled;
                    _config.SaveProfiles(_profiles);
                    _lastStatusMessage = $"Vibrance {(_profiles.GlobalDefault.Vibrance.Enabled ? "enabled" : "disabled")}.";
                    break;

                case ModuleIds.EcoQos:
                    _profiles.GlobalDefault.EcoQos.Enabled = !_profiles.GlobalDefault.EcoQos.Enabled;
                    _config.SaveProfiles(_profiles);
                    _lastStatusMessage = $"EcoQoS {(_profiles.GlobalDefault.EcoQos.Enabled ? "enabled" : "disabled")}.";
                    break;

                case ModuleIds.PowerTimer:
                    _profiles.GlobalDefault.PowerTimer.Enabled = !_profiles.GlobalDefault.PowerTimer.Enabled;
                    _config.SaveProfiles(_profiles);
                    _lastStatusMessage = $"Power & Timer {(_profiles.GlobalDefault.PowerTimer.Enabled ? "enabled" : "disabled")}.";
                    break;

                case ModuleIds.Audio:
                    _profiles.GlobalDefault.Audio.Enabled = !_profiles.GlobalDefault.Audio.Enabled;
                    _config.SaveProfiles(_profiles);
                    _lastStatusMessage = $"Audio Switcher {(_profiles.GlobalDefault.Audio.Enabled ? "enabled" : "disabled")}.";
                    break;

                case ModuleIds.SystemServices:
                    _profiles.GlobalDefault.SystemServices.Enabled = !_profiles.GlobalDefault.SystemServices.Enabled;
                    _config.SaveProfiles(_profiles);
                    _lastStatusMessage = $"DND & Services {(_profiles.GlobalDefault.SystemServices.Enabled ? "enabled" : "disabled")}.";
                    break;
            }

            _activeProfile = ConfigManager.ResolveProfile(_profiles, _triggerExecutable);
        }
        finally
        {
            _gate.Release();
        }

        RaiseStatusChanged();
    }

    public void ReloadConfig()
    {
        _gate.Wait();
        try
        {
            _settings = _config.LoadSettings();
            _profiles = _config.LoadProfiles();
            _activeProfile = ConfigManager.ResolveProfile(_profiles, _isManualMode ? null : _triggerExecutable);
            _lastStatusMessage = "Configuration updated.";
        }
        finally
        {
            _gate.Release();
        }
        RaiseStatusChanged();
    }

    private void StartSessionLocked(
        string triggerExecutable,
        IntPtr windowHandle,
        bool isManual,
        string? executablePath = null,
        string? displayName = null)
    {
        _triggerExecutable = triggerExecutable;
        _triggerExecutablePath = isManual ? null : executablePath;
        _activeGameDisplayName = isManual
            ? "Manual Session"
            : (string.IsNullOrWhiteSpace(displayName) ? ConfigManager.NormalizeExecutableName(triggerExecutable) : displayName);
        _gameWindowHandle = windowHandle;
        _isManualMode = isManual;
        _activeProfile = ConfigManager.ResolveProfile(_profiles, isManual ? null : triggerExecutable);
        _lastModuleResults.Clear();

        var context = new SessionContext
        {
            TriggerExecutable = triggerExecutable,
            TriggerExecutablePath = _triggerExecutablePath,
            ActiveGameDisplayName = _activeGameDisplayName,
            GameWindowHandle = windowHandle,
            IsManualMode = isManual,
            ActiveProfileName = _activeProfile.Name
        };

        var snapshot = new SessionSnapshot
        {
            SessionId = Guid.NewGuid().ToString("N"),
            CreatedAtUtc = DateTime.UtcNow,
            TriggerExecutable = triggerExecutable,
            ProfileId = _activeProfile.ProfileId
        };

        // 1. Capture baselines before mutating any system setting.
        foreach (IOptimizationModule module in _modules)
        {
            if (!_activeProfile.IsModuleEnabled(module.ModuleId) || !module.IsAvailable)
            {
                continue;
            }

            if (module.RequiresAdmin && !_isAdmin)
            {
                _logger.Info($"Skipping admin-only baseline for '{module.ModuleId}' (standard user).");
                continue;
            }

            try
            {
                ModuleResult res = module.CaptureBaseline(context, snapshot);
                _logger.Info($"Baseline [{module.ModuleId}]: {res.Message}");
            }
            catch (Exception ex)
            {
                _logger.Error($"CaptureBaseline threw in '{module.ModuleId}'.", ex);
            }
        }

        // 2. Persist snapshot atomically BEFORE applying any change.
        _snapshotManager.SaveAtomic(snapshot);
        _activeSnapshot = snapshot;

        // 3. Apply modules in isolation.
        var appliedCount = 0;
        var failures = new List<string>();
        foreach (IOptimizationModule module in _modules)
        {
            if (!_activeProfile.IsModuleEnabled(module.ModuleId) || !module.IsAvailable)
            {
                continue;
            }

            if (module.RequiresAdmin && !_isAdmin)
            {
                continue;
            }

            try
            {
                ModuleResult res = module.Apply(context, _activeProfile, snapshot);
                if (res.Success && !res.Skipped)
                {
                    appliedCount++;
                    _lastModuleResults[module.ModuleId] = FormatShortModuleResult(module.ModuleId, res.Message);
                }
                else if (res.Skipped)
                {
                    _lastModuleResults[module.ModuleId] = "Skipped";
                }
                else
                {
                    failures.Add(module.DisplayName);
                    _lastModuleResults[module.ModuleId] = "Failed";
                }
                _logger.Info($"Apply [{module.ModuleId}]: {res.Message}");
            }
            catch (Exception ex)
            {
                failures.Add(module.DisplayName);
                _logger.Error($"Apply threw in '{module.ModuleId}'.", ex);
            }
        }

        // 4. Persist dynamic data gathered during Apply (e.g., throttled PIDs / paused services).
        _snapshotManager.SaveAtomic(snapshot);

        _state = GameModeState.ActiveInGame;
        _needsRecovery = false;
        _lastStatusMessage = failures.Count == 0
            ? $"Game Mode active ({appliedCount} modules)."
            : $"Active ({appliedCount} ok, failed: {string.Join(", ", failures)}).";
        _logger.Info($"Session '{snapshot.SessionId}' started ({triggerExecutable}). {_lastStatusMessage}");
    }

    private void EndSessionLocked(string successMessage)
    {
        SessionSnapshot? snapshot = _activeSnapshot;
        if (snapshot is null)
        {
            _state = GameModeState.Idle;
            _triggerExecutable = null;
            _triggerExecutablePath = null;
            _activeGameDisplayName = null;
            _gameWindowHandle = IntPtr.Zero;
            _lastModuleResults.Clear();
            _activeProfile = ConfigManager.ResolveProfile(_profiles, null);
            _lastStatusMessage = successMessage;
            return;
        }

        RestoreResult result = RestoreModulesFromSnapshot(snapshot);
        if (result.AllSucceeded)
        {
            _snapshotManager.Delete();
            _activeSnapshot = null;
            _state = GameModeState.Idle;
            _triggerExecutable = null;
            _triggerExecutablePath = null;
            _activeGameDisplayName = null;
            _gameWindowHandle = IntPtr.Zero;
            _needsRecovery = false;
            _lastModuleResults.Clear();
            _activeProfile = ConfigManager.ResolveProfile(_profiles, null);
            _lastStatusMessage = successMessage;
            _logger.Info($"Session '{snapshot.SessionId}' ended cleanly.");
        }
        else
        {
            _state = GameModeState.Idle;
            _needsRecovery = true;
            _lastStatusMessage = $"Rollback incomplete: {string.Join("; ", result.Failures)}";
            _logger.Error($"Session '{snapshot.SessionId}' rollback incomplete: {_lastStatusMessage}");
        }
    }

    private void ApplyFocusChangeLocked(bool inForeground)
    {
        if (_activeSnapshot is null)
        {
            return;
        }

        var context = new SessionContext
        {
            TriggerExecutable = _triggerExecutable ?? "manual",
            GameWindowHandle = _gameWindowHandle,
            IsManualMode = _isManualMode,
            ActiveProfileName = _activeProfile.Name
        };

        foreach (IOptimizationModule module in _modules)
        {
            if (!_activeProfile.IsModuleEnabled(module.ModuleId) || !module.IsAvailable)
            {
                continue;
            }

            try
            {
                ModuleResult res = module.OnFocusChanged(context, inForeground, _activeProfile, _activeSnapshot);
                if (module.ModuleId == ModuleIds.Vibrance && res.Success && !res.Skipped)
                {
                    _lastModuleResults[ModuleIds.Vibrance] = inForeground
                        ? FormatShortModuleResult(ModuleIds.Vibrance, res.Message)
                        : "Alt+Tab baseline";
                }
            }
            catch (Exception ex)
            {
                _logger.Error($"OnFocusChanged threw in '{module.ModuleId}'.", ex);
            }
        }
    }

    private RestoreResult RestoreModulesFromSnapshot(SessionSnapshot snapshot)
    {
        var failures = new List<string>();
        foreach (IOptimizationModule module in _modules)
        {
            try
            {
                ModuleResult res = module.Restore(snapshot);
                if (!res.Success)
                {
                    failures.Add($"{module.DisplayName}: {res.Message}");
                }
                _logger.Info($"Restore [{module.ModuleId}]: {res.Message}");
            }
            catch (Exception ex)
            {
                failures.Add($"{module.DisplayName}: {ex.Message}");
                _logger.Error($"Restore threw in '{module.ModuleId}'.", ex);
            }
        }

        return new RestoreResult(failures.Count == 0, failures);
    }

    private static string FormatShortModuleResult(string moduleId, string message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return "Active";
        }

        return moduleId switch
        {
            ModuleIds.Vibrance when message.Contains("Set ") => message.Split(" on ")[0].Replace("Set ", "") + " active",
            ModuleIds.EcoQos when message.StartsWith("Throttled ") => message.Replace("Throttled ", "").Replace(" background process(es) to EcoQoS.", " procs"),
            ModuleIds.PowerTimer when message.Contains("Ultimate") => "Ultimate + timer",
            ModuleIds.PowerTimer when message.Contains("High Performance") => "High Perf active",
            ModuleIds.Audio when message.Contains('\'') => ExtractBetweenQuotes(message) ?? "Switched",
            ModuleIds.SystemServices when message.Contains("DND ON") => "DND active",
            _ => "Active"
        };
    }

    private static string? ExtractBetweenQuotes(string text)
    {
        int first = text.IndexOf('\'');
        int second = first >= 0 ? text.IndexOf('\'', first + 1) : -1;
        if (first >= 0 && second > first)
        {
            string val = text[(first + 1)..second];
            return val.Length > 18 ? val[..16] + "…" : val;
        }
        return null;
    }

    private bool HasMatchingProfileInMemory(string executableName) =>
        ConfigManager.IsWatchedExecutable(_profiles, executableName);

    private async Task RunCooldownAsync(int cooldownSeconds, CancellationToken token)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(cooldownSeconds), token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (token.IsCancellationRequested || _state != GameModeState.Cooldown || _isManualMode)
            {
                return;
            }

            EndSessionLocked("Cooldown complete — baseline restored.");
        }
        finally
        {
            _gate.Release();
        }

        RaiseStatusChanged();
    }

    private void CancelCooldownLocked()
    {
        if (_cooldownCts is null)
        {
            return;
        }

        try
        {
            _cooldownCts.Cancel();
        }
        catch
        {
            // Ignore cancellation races.
        }
        finally
        {
            _cooldownCts.Dispose();
            _cooldownCts = null;
        }
    }

    private void RaiseStatusChanged()
    {
        Action<EngineStatusSnapshot>? handler = StatusChanged;
        if (handler is null)
        {
            return;
        }

        handler.Invoke(GetStatus());
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CancelCooldownLocked();
        _gate.Dispose();
    }

    private readonly record struct RestoreResult(bool AllSucceeded, List<string> Failures);
}

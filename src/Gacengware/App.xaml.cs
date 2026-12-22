using System.Threading;
using System.Windows;
using Gacengware.Core;
using Gacengware.Interop;
using Gacengware.Modules;
using Gacengware.Styles;
using Gacengware.Tray;

namespace Gacengware;

public partial class App : Application
{
    private const string MutexName = @"Local\Gacengware_SingleInstance";

    private Mutex? _singleInstanceMutex;
    private Logger? _logger;
    private NvApiVibrance? _vibranceModule;
    private PowerAndTimer? _powerModule;
    private AudioSwitcher? _audioModule;
    private ProcessFocusWatcher? _focusWatcher;
    private GlobalHotkeyManager? _hotkeyManager;
    private GameModeEngine? _engine;
    private TrayIconController? _tray;
    private bool _isExiting;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(initiallyOwned: true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            MessageBox.Show(
                "Gacengware is already running in the system tray.",
                "Gacengware",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown();
            return;
        }

        AccentThemeHelper.ApplySystemAccent(Resources);

        _logger = new Logger();
        _logger.Info("Gacengware v0.1.0-beta starting...");

        var config = new ConfigManager(_logger);
        var snapshotManager = new SnapshotManager(_logger);

        var nvBackend = new LiveNvApiBackend(_logger);
        _vibranceModule = new NvApiVibrance(nvBackend, _logger, ownsBackend: true);

        var processBackend = new LiveProcessThrottleBackend();
        var ecoQosModule = new EcoQosThrottler(processBackend, _logger);

        var powerBackend = new LivePowerTimerBackend();
        _powerModule = new PowerAndTimer(powerBackend, _logger);
        _logger.Info($"Power/Timer: {_powerModule.GetDiagnosticSummary()}");

        _audioModule = new AudioSwitcher(new LiveAudioBackend(_logger), _logger);

        var systemBackend = new LiveSystemServicesBackend(_logger);
        var systemServicesModule = new SystemServices(systemBackend, _logger);

        IReadOnlyList<IOptimizationModule> modules =
        [
            _vibranceModule,
            ecoQosModule,
            _powerModule,
            _audioModule,
            systemServicesModule
        ];

        _engine = new GameModeEngine(config, snapshotManager, _logger, modules);
        await _engine.RecoverIfNeededAsync();

        _focusWatcher = new ProcessFocusWatcher(_engine, _logger);
        _focusWatcher.Start();

        _hotkeyManager = new GlobalHotkeyManager(_logger);
        _hotkeyManager.HotkeyPressed += () => _ = _engine.ToggleManualModeAsync();
        _hotkeyManager.RegisterOrUpdate(config.LoadSettings().ManualHotkey);

        var diagnostics = new SystemDiagnosticsService(
            config,
            _vibranceModule,
            processBackend,
            powerBackend,
            _audioModule,
            systemBackend,
            () => _focusWatcher.IsHookActive,
            () => (_hotkeyManager.IsRegistered, _hotkeyManager.ActiveHotkey, _hotkeyManager.StatusMessage));

        _tray = new TrayIconController(
            _engine,
            config,
            _vibranceModule,
            _powerModule,
            _audioModule,
            _hotkeyManager,
            diagnostics,
            _logger,
            () => _ = ExitSafelyAsync());

        _logger.Info($"Gacengware ready. OS={OsVersionHelper.DescribeOs()}, Admin={PrivilegeHelper.IsAdministrator()}, DataDir={config.BaseDirectory}");
    }

    private async Task ExitSafelyAsync()
    {
        if (_isExiting)
        {
            return;
        }

        _isExiting = true;
        _logger?.Info("Gacengware shutting down...");

        _hotkeyManager?.Dispose();
        _hotkeyManager = null;

        _focusWatcher?.Dispose();
        _focusWatcher = null;

        if (_engine is not null)
        {
            await _engine.RestoreAllNowAsync();
        }

        _tray?.Dispose();
        _tray = null;
        _engine?.Dispose();
        _engine = null;
        _vibranceModule?.Dispose();
        _vibranceModule = null;
        _singleInstanceMutex?.ReleaseMutex();
        _singleInstanceMutex?.Dispose();
        _singleInstanceMutex = null;

        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _hotkeyManager?.Dispose();
        _focusWatcher?.Dispose();
        _tray?.Dispose();
        _engine?.Dispose();
        _vibranceModule?.Dispose();
        if (_singleInstanceMutex is not null)
        {
            try
            {
                _singleInstanceMutex.ReleaseMutex();
            }
            catch
            {
                // Ignore if mutex was not owned or already released.
            }
            _singleInstanceMutex.Dispose();
        }

        base.OnExit(e);
    }
}

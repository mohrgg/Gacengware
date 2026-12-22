using System.Diagnostics;
using System.IO;
using System.Windows;
using Gacengware.Core;
using Gacengware.Modules;
using Gacengware.Views;
using WinForms = System.Windows.Forms;

namespace Gacengware.Tray;

public sealed class TrayIconController : IDisposable
{
    private readonly GameModeEngine _engine;
    private readonly ConfigManager _config;
    private readonly NvApiVibrance _vibranceModule;
    private readonly PowerAndTimer _powerModule;
    private readonly AudioSwitcher _audioModule;
    private readonly GlobalHotkeyManager _hotkeyManager;
    private readonly SystemDiagnosticsService _diagnostics;
    private readonly Logger _logger;
    private readonly Action _exitAction;
    private readonly StatusIconFactory _iconFactory = new();
    private readonly WinForms.NotifyIcon _notifyIcon;
    private readonly WinForms.ToolStripMenuItem _headerItem;
    private readonly WinForms.ToolStripMenuItem _toggleItem;
    private readonly WinForms.ToolStripMenuItem _restoreItem;

    private FlyoutWindow? _flyout;
    private SettingsWindow? _settingsWindow;
    private bool _disposed;

    public TrayIconController(
        GameModeEngine engine,
        ConfigManager config,
        NvApiVibrance vibranceModule,
        PowerAndTimer powerModule,
        AudioSwitcher audioModule,
        GlobalHotkeyManager hotkeyManager,
        SystemDiagnosticsService diagnostics,
        Logger logger,
        Action exitAction)
    {
        _engine = engine;
        _config = config;
        _vibranceModule = vibranceModule;
        _powerModule = powerModule;
        _audioModule = audioModule;
        _hotkeyManager = hotkeyManager;
        _diagnostics = diagnostics;
        _logger = logger;
        _exitAction = exitAction;

        var menu = new WinForms.ContextMenuStrip();
        _headerItem = new WinForms.ToolStripMenuItem("Standby — Ready") { Enabled = false };
        menu.Items.Add(_headerItem);
        menu.Items.Add(new WinForms.ToolStripSeparator());

        menu.Items.Add("Open Quick Flyout", null, (_, _) => ToggleFlyout());
        menu.Items.Add("Settings...", null, (_, _) => OpenSettings(0));
        menu.Items.Add("Verify Systems", null, (_, _) => OpenSettings(3));

        _toggleItem = new WinForms.ToolStripMenuItem("Enable Game Mode", null, async (_, _) =>
        {
            await _engine.ToggleManualModeAsync();
        });
        menu.Items.Add(_toggleItem);

        _restoreItem = new WinForms.ToolStripMenuItem("Restore All Now", null, async (_, _) =>
        {
            await _engine.RestoreAllNowAsync();
        });
        menu.Items.Add(_restoreItem);

        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("Open Data Folder", null, (_, _) => OpenDataFolder());
        menu.Items.Add("Exit Gacengware", null, (_, _) => _exitAction());

        EngineStatusSnapshot initial = _engine.GetStatus();
        _notifyIcon = new WinForms.NotifyIcon
        {
            Icon = _iconFactory.GetIcon(initial),
            Text = BuildTooltip(initial),
            ContextMenuStrip = menu,
            Visible = true
        };

        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == WinForms.MouseButtons.Left)
            {
                ToggleFlyout();
            }
        };

        _engine.StatusChanged += OnEngineStatusChanged;
        UpdateTrayState(initial);
    }

    public void ToggleFlyout()
    {
        Application.Current.Dispatcher.Invoke(() =>
        {
            if (_flyout is not null)
            {
                _flyout.CloseSafely();
                _flyout = null;
                return;
            }

            _flyout = new FlyoutWindow(
                _engine,
                _config,
                _vibranceModule,
                _hotkeyManager,
                _diagnostics,
                OpenSettings,
                OpenDataFolder,
                _exitAction);
            _flyout.Closed += (_, _) =>
            {
                _flyout = null;
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, blocking: false);
            };
            _flyout.Show();
            _flyout.Activate();
        });
    }

    public void OpenSettings(int initialPageIndex = 0)
    {
        Application.Current.Dispatcher.Invoke(() =>
        {
            _flyout?.CloseSafely();
            _flyout = null;

            if (_settingsWindow is not null)
            {
                _settingsWindow.NavigateToPage(initialPageIndex);
                _settingsWindow.Activate();
                return;
            }

            _settingsWindow = new SettingsWindow(
                _engine,
                _config,
                _vibranceModule,
                _powerModule,
                _audioModule,
                _hotkeyManager,
                _diagnostics,
                initialPageIndex);
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            _settingsWindow.Show();
            _settingsWindow.Activate();
        });
    }

    private void OnEngineStatusChanged(EngineStatusSnapshot status)
    {
        if (_disposed || Application.Current is null)
        {
            return;
        }

        Application.Current.Dispatcher.BeginInvoke(() => UpdateTrayState(status));
    }

    private void UpdateTrayState(EngineStatusSnapshot status)
    {
        if (_disposed)
        {
            return;
        }

        _notifyIcon.Icon = _iconFactory.GetIcon(status);
        _notifyIcon.Text = BuildTooltip(status);

        _headerItem.Text = status.NeedsRecovery
            ? "Recovery needed"
            : status.State switch
            {
                GameModeState.ActiveInGame => $"Active: {status.ActiveGameDisplayName ?? "Game Mode"}",
                GameModeState.GameBackground => $"Background: {status.ActiveGameDisplayName ?? "Game"}",
                GameModeState.Cooldown => $"Cooldown: {status.ActiveGameDisplayName ?? "Game"}",
                _ => "Standby — Ready"
            };

        string hkSuffix = _hotkeyManager.IsRegistered && !string.IsNullOrWhiteSpace(_hotkeyManager.ActiveHotkey)
            ? $" ({_hotkeyManager.ActiveHotkey})"
            : string.Empty;
        _toggleItem.Text = (status.IsManualMode ? "Disable Game Mode" : "Enable Game Mode") + hkSuffix;
        _restoreItem.Text = status.NeedsRecovery ? "Retry Restore All (!)" : "Restore All Now";
    }

    private void OpenDataFolder()
    {
        try
        {
            Directory.CreateDirectory(_config.BaseDirectory);
            Process.Start(new ProcessStartInfo
            {
                FileName = _config.BaseDirectory,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            _logger.Error("Failed to open data folder.", ex);
        }
    }

    private static string BuildTooltip(EngineStatusSnapshot status)
    {
        string game = status.ActiveGameDisplayName ?? string.Empty;
        string full = status.NeedsRecovery
            ? "Gacengware — Recovery needed"
            : status.State switch
            {
                GameModeState.ActiveInGame when !string.IsNullOrWhiteSpace(game) => $"Gacengware — {game} (Active)",
                GameModeState.ActiveInGame => "Gacengware — Active",
                GameModeState.GameBackground when !string.IsNullOrWhiteSpace(game) => $"Gacengware — {game} (Alt+Tab)",
                GameModeState.GameBackground => "Gacengware — Background",
                GameModeState.Cooldown => "Gacengware — Cooldown",
                _ => "Gacengware — Standby"
            };

        return full.Length <= 63 ? full : full[..63];
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _engine.StatusChanged -= OnEngineStatusChanged;
        _flyout?.CloseSafely();
        _flyout = null;
        _settingsWindow?.Close();
        _settingsWindow = null;
        _notifyIcon.Visible = false;
        _notifyIcon.ContextMenuStrip?.Dispose();
        _notifyIcon.Dispose();
        _iconFactory.Dispose();
    }
}

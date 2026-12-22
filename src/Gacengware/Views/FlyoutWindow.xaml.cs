using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Gacengware.Core;
using Gacengware.Modules;
using Gacengware.Tray;

namespace Gacengware.Views;

public partial class FlyoutWindow : Window
{
    private readonly GameModeEngine _engine;
    private readonly ConfigManager _config;
    private readonly NvApiVibrance _vibranceModule;
    private readonly GlobalHotkeyManager _hotkeyManager;
    private readonly SystemDiagnosticsService _diagnostics;
    private readonly Action<int> _openSettings;
    private readonly Action _openDataFolder;
    private readonly Action _exitAction;

    private readonly ObservableCollection<VerifyRowViewModel> _verifyRows = [];
    private CancellationTokenSource? _verifyCts;
    private bool _isVerifying;
    private bool _isClosing;
    private bool _updatingSwitch;

    public FlyoutWindow(
        GameModeEngine engine,
        ConfigManager config,
        NvApiVibrance vibranceModule,
        GlobalHotkeyManager hotkeyManager,
        SystemDiagnosticsService diagnostics,
        Action<int> openSettings,
        Action openDataFolder,
        Action exitAction)
    {
        _engine = engine;
        _config = config;
        _vibranceModule = vibranceModule;
        _hotkeyManager = hotkeyManager;
        _diagnostics = diagnostics;
        _openSettings = openSettings;
        _openDataFolder = openDataFolder;
        _exitAction = exitAction;

        InitializeComponent();
        if (!OsVersionHelper.IsWindows11)
        {
            // Windows 10 Action Center flyouts use crisp flush 90° edges (no DWM rounded mask).
            OuterFrameBorder.CornerRadius = new CornerRadius(0);
        }
        VerifyItemsControl.ItemsSource = _verifyRows;

        SourceInitialized += (_, _) => Interop.Win32Dwm.ApplyWindows11FlyoutStyle(this);
        Closed += (_, _) =>
        {
            _verifyCts?.Cancel();
            _verifyCts?.Dispose();
            _verifyCts = null;
            _engine.StatusChanged -= OnEngineStatusChanged;
        };

        _engine.StatusChanged += OnEngineStatusChanged;
        RenderStatus(_engine.GetStatus());
    }

    public void CloseSafely()
    {
        if (_isClosing)
        {
            return;
        }

        _isClosing = true;
        try
        {
            Close();
        }
        catch
        {
            // Ignore close races.
        }
    }

    private void Window_Loaded(object sender, RoutedEventArgs e) => PositionNearTray();

    private void Window_Deactivated(object sender, EventArgs e)
    {
        if (!_isVerifying)
        {
            CloseSafely();
        }
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            CloseSafely();
        }
    }

    private void PositionNearTray()
    {
        Rect workArea = SystemParameters.WorkArea;
        Left = workArea.Right - ActualWidth - 12;
        Top = workArea.Bottom - ActualHeight - 12;
    }

    private void OnEngineStatusChanged(EngineStatusSnapshot status)
    {
        if (_isClosing)
        {
            return;
        }

        Dispatcher.BeginInvoke(() => RenderStatus(status));
    }

    private void RenderStatus(EngineStatusSnapshot status)
    {
        // Top status dot & label
        if (status.NeedsRecovery)
        {
            StatusDot.Fill = BrushRes("StatusCriticalBrush");
            StatusSubText.Text = "Recovery needed";
            RecoveryBanner.Visibility = Visibility.Visible;
            RecoveryBannerText.Text = status.LastStatusMessage;
        }
        else
        {
            RecoveryBanner.Visibility = Visibility.Collapsed;
            switch (status.State)
            {
                case GameModeState.ActiveInGame:
                    StatusDot.Fill = BrushRes("StatusSuccessBrush");
                    StatusSubText.Text = "Active";
                    break;
                case GameModeState.GameBackground:
                    StatusDot.Fill = BrushRes("StatusWarningBrush");
                    StatusSubText.Text = "In background";
                    break;
                case GameModeState.Cooldown:
                    StatusDot.Fill = BrushRes("StatusWarningBrush");
                    StatusSubText.Text = "Cooldown";
                    break;
                default:
                    StatusDot.Fill = BrushRes("TextTertiaryBrush");
                    StatusSubText.Text = "Standby";
                    break;
            }
        }

        // Master pill switch
        _updatingSwitch = true;
        MasterToggleSwitch.IsChecked = status.IsManualMode || status.State == GameModeState.ActiveInGame || status.State == GameModeState.GameBackground;
        _updatingSwitch = false;

        // Hero Active Game Banner + Icon
        if (status.State != GameModeState.Idle)
        {
            string gameName = status.ActiveGameDisplayName ?? status.ActiveProfileName;
            ActiveGameTitleText.Text = gameName;

            if (!string.IsNullOrWhiteSpace(status.TriggerExecutablePath))
            {
                ImageSource? icon = AppIconExtractor.GetIconForExecutable(status.TriggerExecutablePath);
                if (icon is not null)
                {
                    ActiveGameIconImage.Source = icon;
                    ActiveGameIconImage.Visibility = Visibility.Visible;
                    ActiveGameFallbackGlyph.Visibility = Visibility.Collapsed;
                }
                else
                {
                    ActiveGameIconImage.Visibility = Visibility.Collapsed;
                    ActiveGameFallbackGlyph.Visibility = Visibility.Visible;
                }
            }
            else
            {
                ActiveGameIconImage.Visibility = Visibility.Collapsed;
                ActiveGameFallbackGlyph.Visibility = Visibility.Visible;
            }

            string exeLabel = string.Equals(status.TriggerExecutable, "manual", StringComparison.OrdinalIgnoreCase)
                ? "Manual session"
                : status.TriggerExecutable ?? "Active";
            ActiveGameDetailText.Text = $"{exeLabel} • {status.ActiveProfileName}";
        }
        else
        {
            ActiveGameIconImage.Visibility = Visibility.Collapsed;
            ActiveGameFallbackGlyph.Visibility = Visibility.Visible;
            ActiveGameTitleText.Text = "Ready to Play";
            int watchedCount = _config.LoadProfiles().WatchedExecutables.Count;
            ActiveGameDetailText.Text = status.AutoDetectEnabled
                ? status.SmartAutoDetectEnabled
                    ? (watchedCount > 0 ? $"Smart detect + {watchedCount} pinned" : "Smart auto-detect active")
                    : (watchedCount > 0 ? $"Watching {watchedCount} game{(watchedCount == 1 ? "" : "s")}" : "No games added yet")
                : "Manual mode only";
        }

        // Module lock UX
        bool locked = status.AreModulesLocked;
        LockPill.Visibility = locked ? Visibility.Visible : Visibility.Collapsed;
        string lockTip = "Turn off Game Mode to change active modules.";

        EffectiveProfile profile = status.EffectiveProfile;
        IReadOnlyDictionary<string, string> live = status.LastModuleResults;

        // Tile 1: Auto-Detect (always unlocked)
        ApplyTileVisual(TileAutoDetect, TileAutoDetectIcon, TileAutoDetectTitle, TileAutoDetectSub, status.AutoDetectEnabled);
        TileAutoDetectSub.Text = status.AutoDetectEnabled ? "Watching" : "Manual only";
        TileAutoDetect.ToolTip = "Toggle automatic game detection";

        // Tile 2: Vibrance
        ApplyTileVisual(TileVibrance, TileVibranceIcon, TileVibranceTitle, TileVibranceSub, profile.Vibrance.Enabled);
        TileVibrance.IsEnabled = !locked;
        TileVibrance.ToolTip = locked ? lockTip : "Toggle NVIDIA Digital Vibrance";
        TileVibranceSub.Text = locked && live.TryGetValue(ModuleIds.Vibrance, out string? vLive)
            ? vLive
            : $"{profile.Vibrance.Percent}% • {ShortTargetLabel(profile.Vibrance.TargetMode)}";

        // Tile 3: EcoQoS
        ApplyTileVisual(TileEcoQos, TileEcoQosIcon, TileEcoQosTitle, TileEcoQosSub, profile.EcoQos.Enabled);
        TileEcoQos.IsEnabled = !locked;
        TileEcoQos.ToolTip = locked ? lockTip : "Toggle EcoQoS background throttling";
        TileEcoQosSub.Text = locked && live.TryGetValue(ModuleIds.EcoQos, out string? eLive)
            ? eLive
            : $"{profile.EcoQos.TargetProcesses.Count} apps";

        // Tile 4: Power & Timer
        ApplyTileVisual(TilePowerTimer, TilePowerTimerIcon, TilePowerTimerTitle, TilePowerTimerSub, profile.PowerTimer.Enabled);
        TilePowerTimer.IsEnabled = !locked;
        TilePowerTimer.ToolTip = locked ? lockTip : "Toggle Power Plan & 0.5 ms Timer";
        TilePowerTimerSub.Text = locked && live.TryGetValue(ModuleIds.PowerTimer, out string? pLive)
            ? pLive
            : (profile.PowerTimer.EnableHighResolutionTimer ? "High Perf + 0.5ms" : "High Perf");

        // Tile 5: Audio
        ApplyTileVisual(TileAudio, TileAudioIcon, TileAudioTitle, TileAudioSub, profile.Audio.Enabled);
        TileAudio.IsEnabled = !locked;
        TileAudio.ToolTip = locked ? lockTip : "Toggle Audio Output Switcher";
        string audioName = profile.Audio.TargetDeviceName ?? "";
        TileAudioSub.Text = locked && live.TryGetValue(ModuleIds.Audio, out string? aLive)
            ? aLive
            : (string.IsNullOrWhiteSpace(audioName) ? "Not set" : (audioName.Length > 16 ? audioName[..14] + "…" : audioName));

        // Tile 6: DND & Services
        ApplyTileVisual(TileSystemServices, TileSystemServicesIcon, TileSystemServicesTitle, TileSystemServicesSub, profile.SystemServices.Enabled);
        TileSystemServices.IsEnabled = !locked;
        TileSystemServices.ToolTip = locked ? lockTip : "Toggle Do Not Disturb & Services";
        TileSystemServicesSub.Text = locked && live.TryGetValue(ModuleIds.SystemServices, out string? sLive)
            ? sLive
            : $"{(profile.SystemServices.EnableDoNotDisturb ? "DND" : "No DND")} + {profile.SystemServices.PauseWindowsServices.Count} svc";

        // Bottom meta
        string priv = status.IsAdmin ? "Admin" : "Standard";
        string hk = _hotkeyManager.IsRegistered && !string.IsNullOrWhiteSpace(_hotkeyManager.ActiveHotkey)
            ? $" • {_hotkeyManager.ActiveHotkey}"
            : string.Empty;
        FooterMetaText.Text = $"{priv}{hk}";
    }

    private void ApplyTileVisual(Button tile, TextBlock icon, TextBlock title, TextBlock sub, bool isOn)
    {
        if (isOn)
        {
            tile.Background = BrushRes("AccentFillBrush");
            tile.BorderBrush = BrushRes("AccentFillBrush");
            Brush fg = BrushRes("AccentFillForegroundBrush");
            icon.Foreground = fg;
            title.Foreground = fg;
            sub.Foreground = fg;
            sub.Opacity = 0.82;
        }
        else
        {
            tile.Background = BrushRes("SurfaceCardBrush");
            tile.BorderBrush = BrushRes("SurfaceStrokeBrush");
            icon.Foreground = BrushRes("TextSecondaryBrush");
            title.Foreground = BrushRes("TextPrimaryBrush");
            sub.Foreground = BrushRes("TextTertiaryBrush");
            sub.Opacity = 1.0;
        }
    }

    private static string ShortTargetLabel(VibranceTargetMode mode) => mode switch
    {
        VibranceTargetMode.PrimaryMonitor => "Primary",
        VibranceTargetMode.AllMonitors => "All mon",
        VibranceTargetMode.SpecificMonitors => "Selected",
        _ => "Game mon"
    };

    private async void MasterToggleSwitch_Click(object sender, RoutedEventArgs e)
    {
        if (_updatingSwitch)
        {
            return;
        }

        await _engine.ToggleManualModeAsync();
    }

    private async void Tile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tileId })
        {
            await _engine.ToggleQuickTileAsync(tileId);
        }
    }

    private async void VerifyButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isVerifying)
        {
            return;
        }

        _isVerifying = true;
        VerifyButton.IsEnabled = false;
        VerifyDrawer.Visibility = Visibility.Visible;
        VerifySummaryText.Text = "Verifying subsystems...";
        _verifyRows.Clear();

        var storyboard = (Storyboard)FindResource("VerifyBarAnimation");
        VerifyProgressBar.Visibility = Visibility.Visible;
        storyboard.Begin(this, isControllable: true);

        _verifyCts?.Cancel();
        _verifyCts?.Dispose();
        _verifyCts = new CancellationTokenSource();

        var totalSw = Stopwatch.StartNew();
        int passed = 0;
        int total = 0;

        try
        {
            await foreach (DiagnosticCheckItem item in _diagnostics.RunFullCheckAsync(_verifyCts.Token, stepDelayMs: 130))
            {
                VerifyRowViewModel? existing = _verifyRows.FirstOrDefault(r => r.Id == item.Id);
                if (existing is null)
                {
                    existing = new VerifyRowViewModel(item.Id, item.Title);
                    _verifyRows.Add(existing);
                }

                existing.Update(item.State, item.Detail);
                if (item.State is DiagnosticState.Passed or DiagnosticState.Warning or DiagnosticState.Failed)
                {
                    total++;
                    if (item.State == DiagnosticState.Passed)
                    {
                        passed++;
                    }
                }
            }

            totalSw.Stop();
            VerifySummaryText.Text = $"{passed}/{total} systems verified • {totalSw.Elapsed.TotalSeconds:F1}s";
        }
        catch (OperationCanceledException)
        {
            // Flyout closed during verification.
        }
        finally
        {
            storyboard.Stop(this);
            VerifyProgressBar.Visibility = Visibility.Collapsed;
            _isVerifying = false;
            VerifyButton.IsEnabled = true;
            PositionNearTray();
        }
    }

    private void CloseVerifyDrawer_Click(object sender, RoutedEventArgs e)
    {
        _verifyCts?.Cancel();
        VerifyDrawer.Visibility = Visibility.Collapsed;
        PositionNearTray();
    }

    private async void RestoreAll_Click(object sender, RoutedEventArgs e) =>
        await _engine.RestoreAllNowAsync();

    private void OpenDataFolder_Click(object sender, RoutedEventArgs e)
    {
        _openDataFolder();
        CloseSafely();
    }

    private void AddGame_Click(object sender, RoutedEventArgs e)
    {
        CloseSafely();
        _openSettings(1);
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        CloseSafely();
        _openSettings(0);
    }

    private void ExitButton_Click(object sender, RoutedEventArgs e)
    {
        CloseSafely();
        _exitAction();
    }

    private Brush BrushRes(string key) => (Brush)FindResource(key);

    private sealed class VerifyRowViewModel(string id, string title) : System.ComponentModel.INotifyPropertyChanged
    {
        private string _glyph = "\uEA3A";
        private string _detail = "Checking...";
        private Brush _statusBrush = (Brush)Application.Current.FindResource("AccentBrush");

        public string Id { get; } = id;
        public string Title { get; } = title;

        public string Glyph
        {
            get => _glyph;
            private set { _glyph = value; OnChanged(nameof(Glyph)); }
        }

        public string Detail
        {
            get => _detail;
            private set { _detail = value; OnChanged(nameof(Detail)); }
        }

        public Brush StatusBrush
        {
            get => _statusBrush;
            private set { _statusBrush = value; OnChanged(nameof(StatusBrush)); }
        }

        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

        public void Update(DiagnosticState state, string detail)
        {
            Detail = detail;
            (Glyph, StatusBrush) = state switch
            {
                DiagnosticState.Passed => ("\uE73E", (Brush)Application.Current.FindResource("StatusSuccessBrush")),
                DiagnosticState.Warning => ("\uE7BA", (Brush)Application.Current.FindResource("StatusWarningBrush")),
                DiagnosticState.Failed => ("\uE711", (Brush)Application.Current.FindResource("StatusCriticalBrush")),
                _ => ("\uEA3A", (Brush)Application.Current.FindResource("AccentBrush"))
            };
        }

        private void OnChanged(string name) =>
            PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(name));
    }
}

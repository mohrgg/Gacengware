using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Gacengware.Core;
using Gacengware.Interop;
using Gacengware.Modules;

namespace Gacengware.Views;

public partial class SettingsWindow : Window
{
    private readonly GameModeEngine _engine;
    private readonly ConfigManager _config;
    private readonly NvApiVibrance _vibranceModule;
    private readonly PowerAndTimer _powerModule;
    private readonly AudioSwitcher _audioModule;
    private readonly GlobalHotkeyManager _hotkeyManager;
    private readonly SystemDiagnosticsService _diagnostics;
    private readonly AppSettings _settings;
    private readonly ProfilesDocument _profiles;

    private IReadOnlyList<NvDisplayInfo> _displays = [];
    private IReadOnlyList<AudioDeviceOption> _audioOptions = [];
    private readonly List<(string DisplayDevice, CheckBox Box)> _monitorChecks = [];
    private readonly ObservableCollection<DiagRowViewModel> _diagRows = [];
    private CancellationTokenSource? _verifyCts;
    private bool _isTesting;
    private bool _isVerifying;

    public SettingsWindow(
        GameModeEngine engine,
        ConfigManager config,
        NvApiVibrance vibranceModule,
        PowerAndTimer powerModule,
        AudioSwitcher audioModule,
        GlobalHotkeyManager hotkeyManager,
        SystemDiagnosticsService diagnostics,
        int initialPageIndex = 0)
    {
        _engine = engine;
        _config = config;
        _vibranceModule = vibranceModule;
        _powerModule = powerModule;
        _audioModule = audioModule;
        _hotkeyManager = hotkeyManager;
        _diagnostics = diagnostics;
        _settings = _config.LoadSettings();
        _profiles = _config.LoadProfiles();

        InitializeComponent();
        SettingsVerifyItems.ItemsSource = _diagRows;

        SourceInitialized += (_, _) => Win32Dwm.ApplyWindows11FlyoutStyle(this);
        Closed += (_, _) =>
        {
            _verifyCts?.Cancel();
            _verifyCts?.Dispose();
            _verifyCts = null;
        };

        InitializeTargetModeCombos();
        LoadValuesIntoUi();
        RefreshMonitors();
        RefreshRunningApps();
        RefreshAudioDevices();
        RefreshPrivilegeControls();

        ActiveSessionInfoBar.Visibility = _engine.GetStatus().AreModulesLocked
            ? Visibility.Visible
            : Visibility.Collapsed;

        NavigateToPage(initialPageIndex);
    }

    public void NavigateToPage(int pageIndex)
    {
        int idx = Math.Clamp(pageIndex, 0, 3);
        PageDisplays.Visibility = idx == 0 ? Visibility.Visible : Visibility.Collapsed;
        PageGames.Visibility = idx == 1 ? Visibility.Visible : Visibility.Collapsed;
        PageSystem.Visibility = idx == 2 ? Visibility.Visible : Visibility.Collapsed;
        PageVerify.Visibility = idx == 3 ? Visibility.Visible : Visibility.Collapsed;

        NavDisplays.IsChecked = idx == 0;
        NavGames.IsChecked = idx == 1;
        NavSystem.IsChecked = idx == 2;
        NavVerify.IsChecked = idx == 3;
    }

    private void NavItem_Checked(object sender, RoutedEventArgs e)
    {
        if (PageDisplays is null)
        {
            return;
        }

        if (sender is RadioButton { Tag: string raw } && int.TryParse(raw, out int idx))
        {
            NavigateToPage(idx);
        }
    }

    private void InitializeTargetModeCombos()
    {
        var items = new[]
        {
            new ModeOption(VibranceTargetMode.ActiveGameMonitor, "Active Game Monitor"),
            new ModeOption(VibranceTargetMode.PrimaryMonitor, "Primary Monitor"),
            new ModeOption(VibranceTargetMode.SpecificMonitors, "Specific Monitors"),
            new ModeOption(VibranceTargetMode.AllMonitors, "All Monitors")
        };

        TargetModeCombo.ItemsSource = items;
        TargetModeCombo.DisplayMemberPath = nameof(ModeOption.Label);
        TargetModeCombo.SelectedValuePath = nameof(ModeOption.Mode);

        OverrideModeCombo.ItemsSource = items;
        OverrideModeCombo.DisplayMemberPath = nameof(ModeOption.Label);
        OverrideModeCombo.SelectedValuePath = nameof(ModeOption.Mode);
        OverrideModeCombo.SelectedValue = VibranceTargetMode.ActiveGameMonitor;
    }

    private void LoadValuesIntoUi()
    {
        VibranceEnabledSwitch.IsChecked = _profiles.GlobalDefault.Vibrance.Enabled;
        VibranceSlider.Value = Math.Clamp(_profiles.GlobalDefault.Vibrance.Percent, 50, 100);
        VibranceValueText.Text = $"{(int)Math.Round(VibranceSlider.Value)}%";
        TargetModeCombo.SelectedValue = _profiles.GlobalDefault.Vibrance.TargetMode;

        AutoDetectEnabledSwitch.IsChecked = _settings.AutoDetectEnabled;
        SmartAutoDetectSwitch.IsChecked = _settings.SmartAutoDetectEnabled;
        CooldownTextBox.Text = _settings.CooldownSeconds.ToString();
        ManualHotkeyTextBox.Text = _settings.ManualHotkey;
        HotkeyStatusText.Text = _hotkeyManager.IsRegistered
            ? $"Active ({_hotkeyManager.ActiveHotkey})"
            : "Not active";
        HotkeyStatusText.ToolTip = _hotkeyManager.StatusMessage;
        HotkeyStatusText.Foreground = _hotkeyManager.IsRegistered
            ? (Brush)FindResource("StatusSuccessBrush")
            : (Brush)FindResource("StatusWarningBrush");

        EcoQosEnabledSwitch.IsChecked = _profiles.GlobalDefault.EcoQos.Enabled;
        EcoQosTargetsTextBox.Text = string.Join(", ", _profiles.GlobalDefault.EcoQos.TargetProcesses);
        EcoQosExcludedTextBox.Text = string.Join(", ", _profiles.GlobalDefault.EcoQos.ExcludedProcesses);

        PowerTimerEnabledSwitch.IsChecked = _profiles.GlobalDefault.PowerTimer.Enabled;
        PreferUltimateCheck.IsChecked = _profiles.GlobalDefault.PowerTimer.PreferUltimatePerformance;
        HighResTimerCheck.IsChecked = _profiles.GlobalDefault.PowerTimer.EnableHighResolutionTimer;
        PowerTimerDiagText.Text = _powerModule.GetDiagnosticSummary();

        AudioEnabledSwitch.IsChecked = _profiles.GlobalDefault.Audio.Enabled;

        SystemServicesEnabledSwitch.IsChecked = _profiles.GlobalDefault.SystemServices.Enabled;
        DndEnabledCheck.IsChecked = _profiles.GlobalDefault.SystemServices.EnableDoNotDisturb;
        PauseWallpaperEngineCheck.IsChecked = _profiles.GlobalDefault.SystemServices.PauseWallpaperEngine;
        PauseServicesTextBox.Text = string.Join(", ", _profiles.GlobalDefault.SystemServices.PauseWindowsServices);

        RefreshWatchedExesList();
        RefreshOverridesList();
        UpdateSpecificMonitorCheckEnablement();
    }

    private void RefreshMonitors()
    {
        if (!_vibranceModule.IsAvailable)
        {
            NvApiStatusText.Text = _vibranceModule.StatusMessage;
            NvApiStatusText.Foreground = (Brush)FindResource("StatusCriticalBrush");
            TestVibranceButton.IsEnabled = false;
            DetectedDisplaysList.ItemsSource = Array.Empty<DisplayRow>();
            SpecificMonitorsPanel.Children.Clear();
            _monitorChecks.Clear();
            return;
        }

        _displays = _vibranceModule.GetDisplays();
        NvApiStatusText.Text = $"NVIDIA NVAPI active • {_displays.Count} display{(_displays.Count == 1 ? "" : "s")} detected";
        NvApiStatusText.Foreground = (Brush)FindResource("StatusSuccessBrush");
        TestVibranceButton.IsEnabled = _displays.Count > 0;

        DetectedDisplaysList.ItemsSource = _displays.Select(d =>
        {
            int curPct = NvApiVibrance.RawLevelToPercent(d.CurrentRawLevel, d.DefaultRawLevel, d.MaxRawLevel);
            string tag = d.IsPrimary ? "Primary" : d.OrientationLabel;
            return new DisplayRow($"{d.FriendlyName}  —  {d.DisplayDevice}  •  {d.Width}×{d.Height} ({tag})  •  DVC {curPct}%");
        }).ToList();

        var selectedSet = new HashSet<string>(
            _profiles.GlobalDefault.Vibrance.TargetDisplayDevices,
            StringComparer.OrdinalIgnoreCase);

        SpecificMonitorsPanel.Children.Clear();
        _monitorChecks.Clear();
        foreach (NvDisplayInfo d in _displays)
        {
            string tag = d.IsPrimary ? "Primary" : d.OrientationLabel;
            var box = new CheckBox
            {
                Style = (Style)FindResource("FluentCheckBoxStyle"),
                Content = $"{d.FriendlyName} — {d.DisplayDevice} ({d.Width}×{d.Height}, {tag})",
                IsChecked = selectedSet.Contains(d.DisplayDevice),
                Margin = new Thickness(0, 3, 0, 3)
            };
            SpecificMonitorsPanel.Children.Add(box);
            _monitorChecks.Add((d.DisplayDevice, box));
        }

        UpdateSpecificMonitorCheckEnablement();
    }

    private void RefreshRunningApps()
    {
        List<RunningAppInfo> apps = Win32Native.GetRunningDesktopApps();
        RunningAppsCombo.ItemsSource = apps;
        if (apps.Count > 0)
        {
            RunningAppsCombo.SelectedIndex = 0;
        }
    }

    private void RefreshAudioDevices()
    {
        IReadOnlyList<AudioDeviceInfo> devices = _audioModule.GetPlaybackDevices();
        _audioOptions = devices
            .Select(d => new AudioDeviceOption(d.Id, d.FriendlyName, d.IsDefault ? $"{d.FriendlyName} (Current Default)" : d.FriendlyName))
            .ToList();

        AudioDevicesCombo.ItemsSource = _audioOptions;
        string? savedId = _profiles.GlobalDefault.Audio.TargetDeviceId;
        AudioDeviceOption? match = _audioOptions.FirstOrDefault(o =>
            string.Equals(o.Id, savedId, StringComparison.OrdinalIgnoreCase));

        if (match is not null)
        {
            AudioDevicesCombo.SelectedItem = match;
        }
        else if (_audioOptions.Count > 0)
        {
            AudioDevicesCombo.SelectedIndex = 0;
        }
    }

    private void RefreshPrivilegeControls()
    {
        bool isAdmin = PrivilegeHelper.IsAdministrator();
        PrivilegeStatusText.Text = isAdmin
            ? "Administrator (Windows Services enabled)"
            : "Standard User (Windows Services skipped)";
        RestartAdminButton.Visibility = isAdmin ? Visibility.Collapsed : Visibility.Visible;

        bool autostartInstalled = PrivilegeHelper.IsElevatedAutostartInstalled();
        AutostartToggleButton.Content = autostartInstalled
            ? "Remove Elevated Autostart"
            : "Install Elevated Autostart";
    }

    private void RefreshWatchedExesList()
    {
        WatchedExesListBox.ItemsSource = null;
        WatchedExesListBox.ItemsSource = _profiles.WatchedExecutables
            .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private void RefreshOverridesList()
    {
        OverridesListBox.ItemsSource = null;
        OverridesListBox.ItemsSource = _profiles.Overrides
            .Select(o => new OverrideRow(
                o.ProfileId,
                $"{string.Join(", ", o.MatchExecutables)} → Vibrance {(o.Vibrance?.Percent ?? _profiles.GlobalDefault.Vibrance.Percent)}% ({o.Vibrance?.TargetMode ?? _profiles.GlobalDefault.Vibrance.TargetMode})"))
            .ToList();
        OverridesListBox.DisplayMemberPath = nameof(OverrideRow.Summary);
    }

    private void UpdateSpecificMonitorCheckEnablement()
    {
        bool isSpecific = TargetModeCombo.SelectedValue is VibranceTargetMode.SpecificMonitors;
        foreach ((_, CheckBox box) in _monitorChecks)
        {
            box.IsEnabled = isSpecific;
        }
    }

    private List<string> GetCheckedSpecificDisplays() =>
        _monitorChecks
            .Where(pair => pair.Box.IsChecked == true)
            .Select(pair => pair.DisplayDevice)
            .ToList();

    private void RefreshMonitors_Click(object sender, RoutedEventArgs e) => RefreshMonitors();

    private void VibranceSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (VibranceValueText is not null)
        {
            VibranceValueText.Text = $"{(int)Math.Round(e.NewValue)}%";
        }
    }

    private void TargetModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        UpdateSpecificMonitorCheckEnablement();

    private async void TestVibrance_Click(object sender, RoutedEventArgs e)
    {
        if (_isTesting)
        {
            return;
        }

        _isTesting = true;
        TestVibranceButton.IsEnabled = false;
        TestVibranceButton.Content = "Testing (3s)...";
        TestVibranceStatusText.Text = "Applying test level...";

        try
        {
            int percent = (int)Math.Round(VibranceSlider.Value);
            var mode = TargetModeCombo.SelectedValue is VibranceTargetMode m
                ? m
                : VibranceTargetMode.ActiveGameMonitor;
            IntPtr hwnd = new WindowInteropHelper(this).Handle;

            string result = await _vibranceModule.TestVibranceAsync(
                percent,
                mode,
                GetCheckedSpecificDisplays(),
                TimeSpan.FromSeconds(3),
                hwnd);

            TestVibranceStatusText.Text = result;
        }
        finally
        {
            _isTesting = false;
            TestVibranceButton.IsEnabled = _vibranceModule.IsAvailable && _displays.Count > 0;
            TestVibranceButton.Content = "Test Vibrance (3s)";
        }
    }

    private void RefreshRunningApps_Click(object sender, RoutedEventArgs e) => RefreshRunningApps();

    private void AddRunningApp_Click(object sender, RoutedEventArgs e)
    {
        if (RunningAppsCombo.SelectedItem is RunningAppInfo app)
        {
            AddWatchedExe(app.ExecutableName);
        }
    }

    private void AddManualExe_Click(object sender, RoutedEventArgs e)
    {
        string raw = ManualExeTextBox.Text.Trim();
        if (!string.IsNullOrEmpty(raw))
        {
            AddWatchedExe(raw);
            ManualExeTextBox.Clear();
        }
    }

    private void AddWatchedExe(string rawExe)
    {
        string normalized = ConfigManager.NormalizeExecutableName(rawExe);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return;
        }

        string exeFile = $"{normalized}.exe";
        bool exists = _profiles.WatchedExecutables.Any(x =>
            string.Equals(ConfigManager.NormalizeExecutableName(x), normalized, StringComparison.OrdinalIgnoreCase));

        if (!exists)
        {
            _profiles.WatchedExecutables.Add(exeFile);
            RefreshWatchedExesList();
            FooterStatusText.Text = $"Added '{exeFile}' (click Save Changes).";
        }
        else
        {
            FooterStatusText.Text = $"'{exeFile}' is already watched.";
        }
    }

    private void RemoveWatchedExe_Click(object sender, RoutedEventArgs e)
    {
        if (WatchedExesListBox.SelectedItem is not string selected)
        {
            return;
        }

        _profiles.WatchedExecutables.RemoveAll(x =>
            string.Equals(x, selected, StringComparison.OrdinalIgnoreCase));
        RefreshWatchedExesList();
        FooterStatusText.Text = $"Removed '{selected}' (click Save Changes).";
    }

    private void SaveOverride_Click(object sender, RoutedEventArgs e)
    {
        string rawExe = OverrideExeTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(rawExe))
        {
            FooterStatusText.Text = "Enter an executable name for the override.";
            return;
        }

        if (!int.TryParse(OverridePercentTextBox.Text.Trim(), out int pct))
        {
            FooterStatusText.Text = "Vibrance % must be 50–100.";
            return;
        }

        pct = Math.Clamp(pct, 50, 100);
        string normalized = ConfigManager.NormalizeExecutableName(rawExe);
        string exeFile = $"{normalized}.exe";
        var mode = OverrideModeCombo.SelectedValue is VibranceTargetMode m
            ? m
            : VibranceTargetMode.ActiveGameMonitor;

        _profiles.Overrides.RemoveAll(o =>
            o.MatchExecutables.Any(x =>
                string.Equals(ConfigManager.NormalizeExecutableName(x), normalized, StringComparison.OrdinalIgnoreCase)));

        _profiles.Overrides.Add(new GameProfileOverride
        {
            ProfileId = $"override-{normalized.ToLowerInvariant()}",
            Name = normalized,
            MatchExecutables = [exeFile],
            Vibrance = new VibranceSettings
            {
                Enabled = true,
                Percent = pct,
                TargetMode = mode,
                TargetDisplayDevices = GetCheckedSpecificDisplays()
            }
        });

        OverrideExeTextBox.Clear();
        RefreshOverridesList();
        FooterStatusText.Text = $"Saved override for '{exeFile}' (click Save Changes).";
    }

    private void DeleteOverride_Click(object sender, RoutedEventArgs e)
    {
        if (OverridesListBox.SelectedItem is not OverrideRow row)
        {
            return;
        }

        _profiles.Overrides.RemoveAll(o => o.ProfileId == row.ProfileId);
        RefreshOverridesList();
        FooterStatusText.Text = "Deleted override (click Save Changes).";
    }

    private void RefreshAudioDevices_Click(object sender, RoutedEventArgs e) => RefreshAudioDevices();

    private void RestartAdmin_Click(object sender, RoutedEventArgs e)
    {
        if (PrivilegeHelper.RestartAsAdministrator())
        {
            Application.Current.Shutdown();
        }
        else
        {
            FooterStatusText.Text = "Elevation cancelled or failed.";
        }
    }

    private void AutostartToggle_Click(object sender, RoutedEventArgs e)
    {
        bool installed = PrivilegeHelper.IsElevatedAutostartInstalled();
        string msg;
        if (installed)
        {
            _ = PrivilegeHelper.RemoveElevatedAutostart(out msg);
        }
        else
        {
            _ = PrivilegeHelper.InstallElevatedAutostart(out msg);
        }

        FooterStatusText.Text = msg;
        RefreshPrivilegeControls();
    }

    private async void RunVerifyPage_Click(object sender, RoutedEventArgs e)
    {
        if (_isVerifying)
        {
            return;
        }

        _isVerifying = true;
        RunVerifyPageButton.IsEnabled = false;
        RunVerifyPageButton.Content = "Verifying...";
        SettingsVerifySummaryText.Text = "Running live checks across all subsystems...";
        _diagRows.Clear();

        _verifyCts?.Cancel();
        _verifyCts?.Dispose();
        _verifyCts = new CancellationTokenSource();

        var totalSw = Stopwatch.StartNew();
        int passed = 0;
        int total = 0;

        try
        {
            await foreach (DiagnosticCheckItem item in _diagnostics.RunFullCheckAsync(_verifyCts.Token, stepDelayMs: 140))
            {
                DiagRowViewModel? existing = _diagRows.FirstOrDefault(r => r.Id == item.Id);
                if (existing is null)
                {
                    existing = new DiagRowViewModel(item.Id, item.Title);
                    _diagRows.Add(existing);
                }

                existing.Update(item.State, item.Detail, item.ElapsedMs);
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
            SettingsVerifySummaryText.Text = $"{passed}/{total} systems verified in {totalSw.Elapsed.TotalSeconds:F2}s (non-destructive).";
        }
        catch (OperationCanceledException)
        {
            // Window closed during check.
        }
        finally
        {
            _isVerifying = false;
            RunVerifyPageButton.IsEnabled = true;
            RunVerifyPageButton.Content = "Run Verification";
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        _profiles.GlobalDefault.Vibrance.Enabled = VibranceEnabledSwitch.IsChecked == true;
        _profiles.GlobalDefault.Vibrance.Percent = (int)Math.Round(VibranceSlider.Value);
        _profiles.GlobalDefault.Vibrance.TargetMode = TargetModeCombo.SelectedValue is VibranceTargetMode m
            ? m
            : VibranceTargetMode.ActiveGameMonitor;
        _profiles.GlobalDefault.Vibrance.TargetDisplayDevices = GetCheckedSpecificDisplays();

        _profiles.GlobalDefault.EcoQos.Enabled = EcoQosEnabledSwitch.IsChecked == true;
        _profiles.GlobalDefault.EcoQos.TargetProcesses = ParseCommaList(EcoQosTargetsTextBox.Text);
        _profiles.GlobalDefault.EcoQos.ExcludedProcesses = ParseCommaList(EcoQosExcludedTextBox.Text);

        _profiles.GlobalDefault.PowerTimer.Enabled = PowerTimerEnabledSwitch.IsChecked == true;
        _profiles.GlobalDefault.PowerTimer.PreferUltimatePerformance = PreferUltimateCheck.IsChecked == true;
        _profiles.GlobalDefault.PowerTimer.EnableHighResolutionTimer = HighResTimerCheck.IsChecked == true;

        _profiles.GlobalDefault.Audio.Enabled = AudioEnabledSwitch.IsChecked == true;
        if (AudioDevicesCombo.SelectedItem is AudioDeviceOption selectedAudio)
        {
            _profiles.GlobalDefault.Audio.TargetDeviceId = selectedAudio.Id;
            _profiles.GlobalDefault.Audio.TargetDeviceName = selectedAudio.FriendlyName;
        }

        _profiles.GlobalDefault.SystemServices.Enabled = SystemServicesEnabledSwitch.IsChecked == true;
        _profiles.GlobalDefault.SystemServices.EnableDoNotDisturb = DndEnabledCheck.IsChecked == true;
        _profiles.GlobalDefault.SystemServices.PauseWallpaperEngine = PauseWallpaperEngineCheck.IsChecked == true;
        _profiles.GlobalDefault.SystemServices.PauseWindowsServices = ParseCommaList(PauseServicesTextBox.Text);

        _settings.AutoDetectEnabled = AutoDetectEnabledSwitch.IsChecked == true;
        _settings.SmartAutoDetectEnabled = SmartAutoDetectSwitch.IsChecked == true;
        if (int.TryParse(CooldownTextBox.Text.Trim(), out int cooldown))
        {
            _settings.CooldownSeconds = Math.Clamp(cooldown, 0, 120);
        }

        string rawHotkey = ManualHotkeyTextBox.Text.Trim();
        if (!string.IsNullOrEmpty(rawHotkey))
        {
            if (!HotkeyParser.TryParse(rawHotkey, out _, out _, out string normalizedHotkey))
            {
                FooterStatusText.Text = "Invalid hotkey (example: Ctrl+Alt+G, Ctrl+Shift+F9).";
                NavigateToPage(1);
                return;
            }
            _settings.ManualHotkey = normalizedHotkey;
        }
        else
        {
            _settings.ManualHotkey = string.Empty;
        }

        _config.SaveSettings(_settings);
        _config.SaveProfiles(_profiles);
        _hotkeyManager.RegisterOrUpdate(_settings.ManualHotkey);
        _engine.ReloadConfig();
        Close();
    }

    private static List<string> ParseCommaList(string raw) =>
        raw.Split([',', ';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    private sealed record ModeOption(VibranceTargetMode Mode, string Label)
    {
        public override string ToString() => Label;
    }
    private sealed record DisplayRow(string Summary);
    private sealed record OverrideRow(string ProfileId, string Summary);
    private sealed record AudioDeviceOption(string Id, string FriendlyName, string DisplayLabel)
    {
        public override string ToString() => DisplayLabel;
    }

    private sealed class DiagRowViewModel(string id, string title) : System.ComponentModel.INotifyPropertyChanged
    {
        private string _glyph = "\uEA3A";
        private string _detail = "Checking...";
        private string _timingText = string.Empty;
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

        public string TimingText
        {
            get => _timingText;
            private set { _timingText = value; OnChanged(nameof(TimingText)); }
        }

        public Brush StatusBrush
        {
            get => _statusBrush;
            private set { _statusBrush = value; OnChanged(nameof(StatusBrush)); }
        }

        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

        public void Update(DiagnosticState state, string detail, double elapsedMs)
        {
            Detail = detail;
            TimingText = state == DiagnosticState.Running ? "" : $"{elapsedMs:F0} ms";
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

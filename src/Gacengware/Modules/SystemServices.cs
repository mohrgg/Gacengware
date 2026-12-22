using System.Diagnostics;
using System.ServiceProcess;
using Gacengware.Core;
using Microsoft.Win32;

namespace Gacengware.Modules;

public interface ISystemServicesBackend
{
    bool? GetToastsEnabled();
    bool TrySetToastsEnabled(bool enabled);
    bool TryGetServiceRunning(string serviceName, out bool isRunning);
    bool TryStopService(string serviceName);
    bool TryStartService(string serviceName);
    bool TryControlWallpaperEngine(bool pause);
}

public sealed class LiveSystemServicesBackend : ISystemServicesBackend
{
    private const string NotificationsKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings";
    private const string ToastsValueName = "NOC_GLOBAL_SETTING_TOASTS_ENABLED";

    private readonly Logger _logger;

    public LiveSystemServicesBackend(Logger logger)
    {
        _logger = logger;
    }

    public bool? GetToastsEnabled()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(NotificationsKeyPath, writable: false);
            object? val = key?.GetValue(ToastsValueName);
            if (val is null)
            {
                return null; // Not set yet -> Windows default is enabled (true).
            }

            return Convert.ToInt32(val) != 0;
        }
        catch (Exception ex)
        {
            _logger.Warn($"Failed to read notification setting: {ex.Message}");
            return null;
        }
    }

    public bool TrySetToastsEnabled(bool enabled)
    {
        try
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(NotificationsKeyPath, writable: true);
            key.SetValue(ToastsValueName, enabled ? 1 : 0, RegistryValueKind.DWord);
            return true;
        }
        catch (Exception ex)
        {
            _logger.Error($"Failed to set toast notifications enabled={enabled}.", ex);
            return false;
        }
    }

    public bool TryGetServiceRunning(string serviceName, out bool isRunning)
    {
        isRunning = false;
        try
        {
            using var sc = new ServiceController(serviceName);
            isRunning = sc.Status == ServiceControllerStatus.Running;
            return true;
        }
        catch (Exception ex)
        {
            _logger.Warn($"Service query failed for '{serviceName}': {ex.Message}");
            return false;
        }
    }

    public bool TryStopService(string serviceName)
    {
        try
        {
            using var sc = new ServiceController(serviceName);
            if (sc.Status == ServiceControllerStatus.Stopped ||
                sc.Status == ServiceControllerStatus.StopPending)
            {
                return true;
            }

            if (!sc.CanStop)
            {
                return false;
            }

            sc.Stop();
            sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(5));
            return true;
        }
        catch (Exception ex)
        {
            _logger.Warn($"Failed to stop service '{serviceName}': {ex.Message}");
            return false;
        }
    }

    public bool TryStartService(string serviceName)
    {
        try
        {
            using var sc = new ServiceController(serviceName);
            if (sc.Status == ServiceControllerStatus.Running ||
                sc.Status == ServiceControllerStatus.StartPending)
            {
                return true;
            }

            sc.Start();
            sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(5));
            return true;
        }
        catch (Exception ex)
        {
            _logger.Warn($"Failed to start service '{serviceName}': {ex.Message}");
            return false;
        }
    }

    public bool TryControlWallpaperEngine(bool pause)
    {
        foreach (string procName in new[] { "wallpaper64", "wallpaper32" })
        {
            Process[] matches = Process.GetProcessesByName(procName);
            if (matches.Length == 0)
            {
                continue;
            }

            try
            {
                string? exePath = matches[0].MainModule?.FileName;
                if (string.IsNullOrWhiteSpace(exePath))
                {
                    continue;
                }

                string cmd = pause ? "-control pause" : "-control play";
                Process.Start(new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = cmd,
                    CreateNoWindow = true,
                    UseShellExecute = false
                })?.Dispose();
                return true;
            }
            catch (Exception ex)
            {
                _logger.Warn($"Wallpaper Engine control ({(pause ? "pause" : "play")}) failed: {ex.Message}");
            }
            finally
            {
                foreach (Process p in matches)
                {
                    p.Dispose();
                }
            }
        }

        return false;
    }
}

public sealed class SystemServices : IOptimizationModule
{
    public static readonly HashSet<string> CriticalServiceDenylist = new(StringComparer.OrdinalIgnoreCase)
    {
        "RpcSs",
        "DcomLaunch",
        "WinDefend",
        "SecurityHealthService",
        "EventLog",
        "Dhcp",
        "Dnscache",
        "NlaSvc",
        "AudioSrv",
        "AudioEndpointBuilder",
        "BFE",
        "MpsSvc",
        "PlugPlay",
        "Power",
        "ProfSvc",
        "SamSs",
        "Schedule",
        "SystemEventsBroker",
        "UserManager",
        "Winmgmt",
        "vgc",
        "BEService",
        "EasyAntiCheat",
        "EasyAntiCheat_EOS"
    };

    private readonly ISystemServicesBackend _backend;
    private readonly Logger _logger;
    private readonly Func<bool> _isAdminProvider;

    public string ModuleId => ModuleIds.SystemServices;
    public string DisplayName => "DND & Services";
    // Internally handles admin check ONLY for Windows Services so DND/Wallpaper Engine work for Standard Users.
    public bool RequiresAdmin => false;
    public bool IsAvailable => true;

    public SystemServices(
        ISystemServicesBackend backend,
        Logger logger,
        Func<bool>? isAdminProvider = null)
    {
        _backend = backend;
        _logger = logger;
        _isAdminProvider = isAdminProvider ?? PrivilegeHelper.IsAdministrator;
    }

    public static bool IsServiceAllowed(string serviceName) =>
        !string.IsNullOrWhiteSpace(serviceName) && !CriticalServiceDenylist.Contains(serviceName.Trim());

    public ModuleResult CaptureBaseline(SessionContext context, SessionSnapshot snapshot)
    {
        bool? toastsEnabled = _backend.GetToastsEnabled();
        // OriginalDndState = true means notifications were ALREADY suppressed before Gacengware started.
        snapshot.OriginalDndState = toastsEnabled == false;
        return ModuleResult.Ok($"Captured DND baseline (alreadySuppressed={snapshot.OriginalDndState}).");
    }

    public ModuleResult Apply(SessionContext context, EffectiveProfile profile, SessionSnapshot snapshot)
    {
        if (!profile.SystemServices.Enabled)
        {
            return ModuleResult.Skip("DND & Services disabled in profile.");
        }

        var actions = new List<string>();
        bool anyApplied = false;

        // 1. Do Not Disturb (user-mode HKCU)
        if (profile.SystemServices.EnableDoNotDisturb && snapshot.OriginalDndState != true)
        {
            if (_backend.TrySetToastsEnabled(false))
            {
                anyApplied = true;
                actions.Add("DND ON");
            }
        }

        // 2. Wallpaper Engine CLI pause (user-mode)
        if (profile.SystemServices.PauseWallpaperEngine)
        {
            if (_backend.TryControlWallpaperEngine(pause: true))
            {
                snapshot.WallpaperEngineWasPausedByUs = true;
                anyApplied = true;
                actions.Add("Wallpaper paused");
            }
        }

        // 3. Windows Services (admin-only)
        if (profile.SystemServices.PauseWindowsServices.Count > 0)
        {
            if (!_isAdminProvider())
            {
                actions.Add("Services skipped (Standard User)");
            }
            else
            {
                foreach (string rawName in profile.SystemServices.PauseWindowsServices)
                {
                    string svc = rawName.Trim();
                    if (!IsServiceAllowed(svc))
                    {
                        _logger.Warn($"Blocked critical service '{svc}' from being paused.");
                        continue;
                    }

                    if (_backend.TryGetServiceRunning(svc, out bool isRunning) && isRunning)
                    {
                        if (_backend.TryStopService(svc))
                        {
                            snapshot.PausedServices.Add(new PausedServiceEntry
                            {
                                ServiceName = svc,
                                WasRunning = true
                            });
                            anyApplied = true;
                            actions.Add($"Paused {svc}");
                        }
                    }
                }
            }
        }

        if (anyApplied && !snapshot.AppliedModules.Contains(ModuleId, StringComparer.OrdinalIgnoreCase))
        {
            snapshot.AppliedModules.Add(ModuleId);
        }

        return actions.Count > 0
            ? ModuleResult.Ok(string.Join(" | ", actions))
            : ModuleResult.Skip("No DND/service actions applied.");
    }

    public ModuleResult OnFocusChanged(
        SessionContext context,
        bool isInForeground,
        EffectiveProfile profile,
        SessionSnapshot snapshot) =>
        ModuleResult.Skip("DND & Services persist across Alt+Tab.");

    public ModuleResult Restore(SessionSnapshot snapshot)
    {
        var actions = new List<string>();
        var failures = new List<string>();

        if (snapshot.OriginalDndState == false)
        {
            if (_backend.TrySetToastsEnabled(true))
            {
                actions.Add("DND OFF");
            }
            else
            {
                failures.Add("DND restore failed");
            }
        }

        if (snapshot.WallpaperEngineWasPausedByUs)
        {
            if (_backend.TryControlWallpaperEngine(pause: false))
            {
                actions.Add("Wallpaper resumed");
            }
        }

        if (snapshot.PausedServices.Count > 0)
        {
            if (!_isAdminProvider())
            {
                failures.Add("Admin required to restart paused services");
            }
            else
            {
                foreach (PausedServiceEntry entry in snapshot.PausedServices)
                {
                    if (!entry.WasRunning)
                    {
                        continue;
                    }

                    if (_backend.TryStartService(entry.ServiceName))
                    {
                        actions.Add($"Started {entry.ServiceName}");
                    }
                    else
                    {
                        failures.Add($"Failed to start {entry.ServiceName}");
                    }
                }
            }
        }

        if (failures.Count > 0)
        {
            return ModuleResult.Fail(string.Join(" | ", failures));
        }

        return actions.Count > 0
            ? ModuleResult.Ok(string.Join(" | ", actions))
            : ModuleResult.Skip("Nothing to restore for DND & Services.");
    }
}

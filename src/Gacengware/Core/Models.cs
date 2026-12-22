using System.Text.Json.Serialization;

namespace Gacengware.Core;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GameModeState
{
    Idle,
    ActiveInGame,
    GameBackground,
    Cooldown
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum VibranceTargetMode
{
    ActiveGameMonitor,
    PrimaryMonitor,
    SpecificMonitors,
    AllMonitors
}

public sealed class VibranceSettings
{
    public bool Enabled { get; set; } = true;
    public int Percent { get; set; } = 85;
    public VibranceTargetMode TargetMode { get; set; } = VibranceTargetMode.ActiveGameMonitor;
    public List<string> TargetDisplayDevices { get; set; } = [];

    public VibranceSettings Clone() => new()
    {
        Enabled = Enabled,
        Percent = Percent,
        TargetMode = TargetMode,
        TargetDisplayDevices = [.. TargetDisplayDevices]
    };
}

public sealed class EcoQosSettings
{
    public bool Enabled { get; set; } = true;
    public List<string> TargetProcesses { get; set; } =
    [
        "chrome",
        "msedge",
        "firefox",
        "discord",
        "spotify",
        "wallpaper64"
    ];
    public List<string> ExcludedProcesses { get; set; } = [];

    public EcoQosSettings Clone() => new()
    {
        Enabled = Enabled,
        TargetProcesses = [.. TargetProcesses],
        ExcludedProcesses = [.. ExcludedProcesses]
    };
}

public sealed class PowerTimerSettings
{
    public bool Enabled { get; set; } = true;
    public bool PreferUltimatePerformance { get; set; } = true;
    public bool EnableHighResolutionTimer { get; set; } = true;

    public PowerTimerSettings Clone() => new()
    {
        Enabled = Enabled,
        PreferUltimatePerformance = PreferUltimatePerformance,
        EnableHighResolutionTimer = EnableHighResolutionTimer
    };
}

public sealed class AudioSettings
{
    public bool Enabled { get; set; } = false;
    public string? TargetDeviceId { get; set; }
    public string? TargetDeviceName { get; set; }

    public AudioSettings Clone() => new()
    {
        Enabled = Enabled,
        TargetDeviceId = TargetDeviceId,
        TargetDeviceName = TargetDeviceName
    };
}

public sealed class SystemServicesSettings
{
    public bool Enabled { get; set; } = true;
    public bool EnableDoNotDisturb { get; set; } = true;
    public List<string> PauseWindowsServices { get; set; } = ["WSearch"];
    public bool PauseWallpaperEngine { get; set; } = true;
    public bool PauseOneDrive { get; set; } = false;

    public SystemServicesSettings Clone() => new()
    {
        Enabled = Enabled,
        EnableDoNotDisturb = EnableDoNotDisturb,
        PauseWindowsServices = [.. PauseWindowsServices],
        PauseWallpaperEngine = PauseWallpaperEngine,
        PauseOneDrive = PauseOneDrive
    };
}

public sealed class GlobalProfile
{
    public string ProfileId { get; set; } = "global";
    public string Name { get; set; } = "Global Default";
    public VibranceSettings Vibrance { get; set; } = new();
    public EcoQosSettings EcoQos { get; set; } = new();
    public PowerTimerSettings PowerTimer { get; set; } = new();
    public AudioSettings Audio { get; set; } = new();
    public SystemServicesSettings SystemServices { get; set; } = new();
}

public sealed class GameProfileOverride
{
    public string ProfileId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public List<string> MatchExecutables { get; set; } = [];
    public VibranceSettings? Vibrance { get; set; }
    public EcoQosSettings? EcoQos { get; set; }
    public PowerTimerSettings? PowerTimer { get; set; }
    public AudioSettings? Audio { get; set; }
    public SystemServicesSettings? SystemServices { get; set; }
}

public sealed class EffectiveProfile
{
    public required string ProfileId { get; init; }
    public required string Name { get; init; }
    public required VibranceSettings Vibrance { get; init; }
    public required EcoQosSettings EcoQos { get; init; }
    public required PowerTimerSettings PowerTimer { get; init; }
    public required AudioSettings Audio { get; init; }
    public required SystemServicesSettings SystemServices { get; init; }

    public bool IsModuleEnabled(string moduleId) => moduleId switch
    {
        ModuleIds.Vibrance => Vibrance.Enabled,
        ModuleIds.EcoQos => EcoQos.Enabled,
        ModuleIds.PowerTimer => PowerTimer.Enabled,
        ModuleIds.Audio => Audio.Enabled,
        ModuleIds.SystemServices => SystemServices.Enabled,
        _ => false
    };
}

public static class ModuleIds
{
    public const string Vibrance = "vibrance";
    public const string EcoQos = "ecoqos";
    public const string PowerTimer = "power_timer";
    public const string Audio = "audio";
    public const string SystemServices = "system_services";
    public const string AutoDetect = "auto_detect";
}

public sealed class ProfilesDocument
{
    public int SchemaVersion { get; set; } = 1;
    public List<string> WatchedExecutables { get; set; } = [];
    public List<string> IgnoredExecutables { get; set; } = [];
    public GlobalProfile GlobalDefault { get; set; } = new();
    public List<GameProfileOverride> Overrides { get; set; } = [];
}

public sealed record RunningAppInfo(
    string ExecutableName,
    string WindowTitle,
    int Pid,
    string? DisplayDevice)
{
    public string DisplayLabel => $"{WindowTitle} ({ExecutableName})";
    public override string ToString() => DisplayLabel;
}

public sealed record NvDvcInfo(
    int CurrentLevel,
    int MinLevel,
    int MaxLevel,
    int DefaultLevel);

public sealed record NvDisplayInfo(
    IntPtr Handle,
    string DisplayDevice,
    string FriendlyName,
    int Width,
    int Height,
    bool IsPrimary,
    int CurrentRawLevel,
    int MinRawLevel,
    int MaxRawLevel,
    int DefaultRawLevel)
{
    public string OrientationLabel => Height > Width ? "Portrait" : "Landscape";
}

public sealed class AppSettings
{
    public int SchemaVersion { get; set; } = 1;
    public bool AutoDetectEnabled { get; set; } = true;
    public bool SmartAutoDetectEnabled { get; set; } = true;
    public bool StartWithWindows { get; set; } = false;
    public int CooldownSeconds { get; set; } = 12;
    public string ManualHotkey { get; set; } = "Ctrl+Alt+G";
}

public sealed class VibranceBaselineEntry
{
    public string DisplayDevice { get; set; } = string.Empty;
    public int OriginalRawLevel { get; set; }
    public int DefaultRawLevel { get; set; }
    public int MaxRawLevel { get; set; }
}

public sealed class ThrottledProcessEntry
{
    public int Pid { get; set; }
    public DateTime CreationTimeUtc { get; set; }
    public uint OriginalPriorityClass { get; set; }
}

public sealed class PausedServiceEntry
{
    public string ServiceName { get; set; } = string.Empty;
    public bool WasRunning { get; set; }
}

public sealed class SessionSnapshot
{
    public string SessionId { get; set; } = Guid.NewGuid().ToString("N");
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public string TriggerExecutable { get; set; } = "manual";
    public string ProfileId { get; set; } = "global";
    public List<VibranceBaselineEntry> VibranceBaselines { get; set; } = [];
    public string? OriginalPowerPlanGuid { get; set; }
    public bool TimerResolutionActive { get; set; }
    public string? OriginalAudioDeviceId { get; set; }
    public List<ThrottledProcessEntry> ThrottledProcesses { get; set; } = [];
    public List<PausedServiceEntry> PausedServices { get; set; } = [];
    public bool WallpaperEngineWasPausedByUs { get; set; }
    public bool? OriginalDndState { get; set; }
    public List<string> AppliedModules { get; set; } = [];
}

public sealed class SessionContext
{
    public string TriggerExecutable { get; init; } = "manual";
    public string? TriggerExecutablePath { get; init; }
    public string? ActiveGameDisplayName { get; init; }
    public IntPtr GameWindowHandle { get; set; }
    public bool IsManualMode { get; init; }
    public string ActiveProfileName { get; init; } = "Global Default";
}

public sealed class ModuleResult
{
    public bool Success { get; init; }
    public bool Skipped { get; init; }
    public string Message { get; init; } = string.Empty;

    public static ModuleResult Ok(string message = "OK") =>
        new() { Success = true, Skipped = false, Message = message };

    public static ModuleResult Skip(string message) =>
        new() { Success = true, Skipped = true, Message = message };

    public static ModuleResult Fail(string message) =>
        new() { Success = false, Skipped = false, Message = message };
}

public sealed class EngineStatusSnapshot
{
    public required GameModeState State { get; init; }
    public required bool IsManualMode { get; init; }
    public required bool AutoDetectEnabled { get; init; }
    public bool SmartAutoDetectEnabled { get; init; } = true;
    public required string ActiveProfileName { get; init; }
    public required string? TriggerExecutable { get; init; }
    public string? TriggerExecutablePath { get; init; }
    public string? ActiveGameDisplayName { get; init; }
    public required bool NeedsRecovery { get; init; }
    public required string LastStatusMessage { get; init; }
    public required bool IsAdmin { get; init; }
    public required EffectiveProfile EffectiveProfile { get; init; }
    public required IReadOnlyDictionary<string, bool> ModuleAvailability { get; init; }
    public required IReadOnlyDictionary<string, string> LastModuleResults { get; init; }
    public bool AreModulesLocked => State != GameModeState.Idle;
}

public enum DiagnosticState
{
    Pending,
    Running,
    Passed,
    Warning,
    Failed
}

public sealed record DiagnosticCheckItem(
    string Id,
    string Title,
    DiagnosticState State,
    string Detail,
    double ElapsedMs);

using System.IO;
using System.Text.Json;

namespace Gacengware.Core;

public sealed class ConfigManager
{
    public static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly Logger _logger;
    public string BaseDirectory { get; }
    public string SettingsPath { get; }
    public string ProfilesPath { get; }

    public ConfigManager(Logger logger, string? baseDirectory = null)
    {
        _logger = logger;
        BaseDirectory = string.IsNullOrWhiteSpace(baseDirectory)
            ? Logger.GetDefaultBaseDirectory()
            : baseDirectory;

        Directory.CreateDirectory(BaseDirectory);
        SettingsPath = Path.Combine(BaseDirectory, "settings.json");
        ProfilesPath = Path.Combine(BaseDirectory, "profiles.json");
    }

    public AppSettings LoadSettings()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                string json = File.ReadAllText(SettingsPath);
                AppSettings? loaded = JsonSerializer.Deserialize<AppSettings>(json, SerializerOptions);
                if (loaded is not null)
                {
                    loaded.CooldownSeconds = Math.Clamp(loaded.CooldownSeconds, 0, 120);
                    return loaded;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.Error("Failed to load settings.json; using defaults.", ex);
        }

        var defaults = new AppSettings();
        SaveSettings(defaults);
        return defaults;
    }

    public void SaveSettings(AppSettings settings)
    {
        settings.CooldownSeconds = Math.Clamp(settings.CooldownSeconds, 0, 120);
        WriteAtomic(SettingsPath, settings);
    }

    public ProfilesDocument LoadProfiles()
    {
        try
        {
            if (File.Exists(ProfilesPath))
            {
                string json = File.ReadAllText(ProfilesPath);
                ProfilesDocument? loaded = JsonSerializer.Deserialize<ProfilesDocument>(json, SerializerOptions);
                if (loaded?.GlobalDefault is not null)
                {
                    loaded.WatchedExecutables ??= [];
                    loaded.IgnoredExecutables ??= [];
                    loaded.Overrides ??= [];
                    loaded.GlobalDefault.Vibrance.Percent = Math.Clamp(loaded.GlobalDefault.Vibrance.Percent, 50, 100);
                    return loaded;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.Error("Failed to load profiles.json; using defaults.", ex);
        }

        var defaults = new ProfilesDocument();
        SaveProfiles(defaults);
        return defaults;
    }

    public void SaveProfiles(ProfilesDocument profiles)
    {
        profiles.GlobalDefault.Vibrance.Percent = Math.Clamp(profiles.GlobalDefault.Vibrance.Percent, 50, 100);
        foreach (GameProfileOverride ov in profiles.Overrides)
        {
            if (ov.Vibrance is not null)
            {
                ov.Vibrance.Percent = Math.Clamp(ov.Vibrance.Percent, 50, 100);
            }
        }
        WriteAtomic(ProfilesPath, profiles);
    }

    public bool HasMatchingProfile(string? executableName) =>
        IsWatchedExecutable(LoadProfiles(), executableName);

    public static bool IsWatchedExecutable(ProfilesDocument doc, string? executableName)
    {
        if (string.IsNullOrWhiteSpace(executableName))
        {
            return false;
        }

        string target = NormalizeExecutableName(executableName);
        if (string.IsNullOrEmpty(target))
        {
            return false;
        }

        if (doc.WatchedExecutables is not null)
        {
            foreach (string exe in doc.WatchedExecutables)
            {
                if (string.Equals(NormalizeExecutableName(exe), target, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return FindOverride(doc, executableName) is not null;
    }

    public EffectiveProfile ResolveProfile(string? executableName)
    {
        ProfilesDocument doc = LoadProfiles();
        return ResolveProfile(doc, executableName);
    }

    public static EffectiveProfile ResolveProfile(ProfilesDocument doc, string? executableName)
    {
        GlobalProfile global = doc.GlobalDefault;
        GameProfileOverride? matched = FindOverride(doc, executableName);

        if (matched is null)
        {
            return new EffectiveProfile
            {
                ProfileId = global.ProfileId,
                Name = global.Name,
                Vibrance = global.Vibrance.Clone(),
                EcoQos = global.EcoQos.Clone(),
                PowerTimer = global.PowerTimer.Clone(),
                Audio = global.Audio.Clone(),
                SystemServices = global.SystemServices.Clone()
            };
        }

        return new EffectiveProfile
        {
            ProfileId = string.IsNullOrWhiteSpace(matched.ProfileId) ? global.ProfileId : matched.ProfileId,
            Name = string.IsNullOrWhiteSpace(matched.Name) ? global.Name : matched.Name,
            Vibrance = (matched.Vibrance ?? global.Vibrance).Clone(),
            EcoQos = (matched.EcoQos ?? global.EcoQos).Clone(),
            PowerTimer = (matched.PowerTimer ?? global.PowerTimer).Clone(),
            Audio = (matched.Audio ?? global.Audio).Clone(),
            SystemServices = (matched.SystemServices ?? global.SystemServices).Clone()
        };
    }

    public static string NormalizeExecutableName(string raw)
    {
        string name = Path.GetFileName(raw.Trim());
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^4];
        }
        return name;
    }

    private static GameProfileOverride? FindOverride(ProfilesDocument doc, string? executableName)
    {
        if (string.IsNullOrWhiteSpace(executableName))
        {
            return null;
        }

        string target = NormalizeExecutableName(executableName);
        if (string.IsNullOrEmpty(target))
        {
            return null;
        }

        foreach (GameProfileOverride ov in doc.Overrides)
        {
            foreach (string exe in ov.MatchExecutables)
            {
                if (string.Equals(NormalizeExecutableName(exe), target, StringComparison.OrdinalIgnoreCase))
                {
                    return ov;
                }
            }
        }

        return null;
    }

    private static void WriteAtomic<T>(string path, T value)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string tempPath = path + ".tmp";
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(value, SerializerOptions);
        using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.Write(bytes);
            fs.Flush(flushToDisk: true);
        }
        File.Move(tempPath, path, overwrite: true);
    }
}

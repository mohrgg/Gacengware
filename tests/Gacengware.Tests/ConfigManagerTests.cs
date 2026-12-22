using Gacengware.Core;

namespace Gacengware.Tests;

public sealed class ConfigManagerTests : IDisposable
{
    private readonly string _tempDir;
    private readonly Logger _logger;
    private readonly ConfigManager _config;

    public ConfigManagerTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"gacengware-cfg-{Guid.NewGuid():N}");
        _logger = new Logger(_tempDir);
        _config = new ConfigManager(_logger, _tempDir);
    }

    [Fact]
    public void LoadDefaults_CreatesSettingsAndProfilesOnDisk()
    {
        AppSettings settings = _config.LoadSettings();
        ProfilesDocument profiles = _config.LoadProfiles();

        Assert.True(File.Exists(_config.SettingsPath));
        Assert.True(File.Exists(_config.ProfilesPath));
        Assert.True(settings.AutoDetectEnabled);
        Assert.Equal("global", profiles.GlobalDefault.ProfileId);
        Assert.Equal(85, profiles.GlobalDefault.Vibrance.Percent);
        Assert.Equal(VibranceTargetMode.ActiveGameMonitor, profiles.GlobalDefault.Vibrance.TargetMode);
    }

    [Fact]
    public void ResolveProfile_ReturnsGlobalDefaultWhenNoMatch()
    {
        ProfilesDocument doc = _config.LoadProfiles();
        doc.Overrides.Add(new GameProfileOverride
        {
            ProfileId = "test-game",
            Name = "Test Game",
            MatchExecutables = ["testgame.exe"],
            Vibrance = new VibranceSettings { Enabled = true, Percent = 100 }
        });

        EffectiveProfile resolved = ConfigManager.ResolveProfile(doc, "other.exe");

        Assert.Equal("global", resolved.ProfileId);
        Assert.Equal(85, resolved.Vibrance.Percent);
    }

    [Fact]
    public void ResolveProfile_MergesPartialOverrideCaseInsensitive()
    {
        ProfilesDocument doc = _config.LoadProfiles();
        doc.GlobalDefault.EcoQos.TargetProcesses = ["chrome", "discord"];
        doc.Overrides.Add(new GameProfileOverride
        {
            ProfileId = "my-shooter",
            Name = "My Shooter",
            MatchExecutables = ["MyShooter.exe"],
            Vibrance = new VibranceSettings
            {
                Enabled = true,
                Percent = 100,
                TargetMode = VibranceTargetMode.PrimaryMonitor
            }
        });

        EffectiveProfile resolved = ConfigManager.ResolveProfile(doc, "myshooter");

        Assert.Equal("my-shooter", resolved.ProfileId);
        Assert.Equal("My Shooter", resolved.Name);
        Assert.Equal(100, resolved.Vibrance.Percent);
        Assert.Equal(VibranceTargetMode.PrimaryMonitor, resolved.Vibrance.TargetMode);
        // Inherited from global default:
        Assert.Equal(["chrome", "discord"], resolved.EcoQos.TargetProcesses);
        Assert.True(resolved.PowerTimer.Enabled);
    }

    [Fact]
    public void SaveSettingsAndProfiles_ClampsOutOfRangeValues()
    {
        var settings = new AppSettings { CooldownSeconds = 999 };
        _config.SaveSettings(settings);
        Assert.Equal(120, _config.LoadSettings().CooldownSeconds);

        var profiles = new ProfilesDocument();
        profiles.GlobalDefault.Vibrance.Percent = 10;
        _config.SaveProfiles(profiles);
        Assert.Equal(50, _config.LoadProfiles().GlobalDefault.Vibrance.Percent);
    }

    [Fact]
    public void IsWatchedExecutable_MatchesGlobalWatchedListAndResolvesToGlobalDefault()
    {
        ProfilesDocument doc = _config.LoadProfiles();
        doc.WatchedExecutables.Add("notepad.exe");
        _config.SaveProfiles(doc);

        ProfilesDocument reloaded = _config.LoadProfiles();
        Assert.True(ConfigManager.IsWatchedExecutable(reloaded, "Notepad"));
        Assert.True(ConfigManager.IsWatchedExecutable(reloaded, "NOTEPAD.EXE"));
        Assert.False(ConfigManager.IsWatchedExecutable(reloaded, "calc.exe"));

        EffectiveProfile resolved = ConfigManager.ResolveProfile(reloaded, "notepad.exe");
        Assert.Equal("global", resolved.ProfileId);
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
}

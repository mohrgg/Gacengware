using Gacengware.Core;

namespace Gacengware.Tests;

public sealed class SmartGameDetectorTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ValorantInRiotGames_AutoDetectsWithoutManualList(bool isFullscreen)
    {
        var profiles = new ProfilesDocument();
        bool detected = SmartGameDetector.IsDetectedAsGame(
            "VALORANT-Win64-Shipping.exe",
            @"E:\Riot Games\VALORANT\live\ShooterGame\Binaries\Win64\VALORANT-Win64-Shipping.exe",
            isFullscreenOnMonitor: isFullscreen,
            profiles,
            smartAutoDetectEnabled: true);

        Assert.True(detected);
    }

    [Theory]
    [InlineData("RiotClientServices.exe", @"E:\Riot Games\Riot Client\RiotClientServices.exe")]
    [InlineData("Riot Client.exe", @"E:\Riot Games\Riot Client\RiotClientUx.exe")]
    [InlineData("steam.exe", @"C:\Program Files (x86)\Steam\steam.exe")]
    [InlineData("chrome.exe", @"C:\Program Files\Google\Chrome\Application\chrome.exe")]
    [InlineData("msedge.exe", @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe")]
    [InlineData("code.exe", @"C:\Users\User\AppData\Local\Programs\Microsoft VS Code\Code.exe")]
    [InlineData("discord.exe", @"C:\Users\User\AppData\Local\Discord\Discord.exe")]
    [InlineData("vlc.exe", @"C:\Program Files\VideoLAN\VLC\vlc.exe")]
    [InlineData("explorer.exe", @"C:\Windows\explorer.exe")]
    public void LaunchersAndBrowsers_AreNeverFalselyDetectedEvenFullscreen(string exe, string path)
    {
        var profiles = new ProfilesDocument();
        bool detected = SmartGameDetector.IsDetectedAsGame(
            exe,
            path,
            isFullscreenOnMonitor: true,
            profiles,
            smartAutoDetectEnabled: true);

        Assert.False(detected);
    }

    [Fact]
    public void CustomFolderFullscreenGame_AutoDetectsWhenFullscreen()
    {
        var profiles = new ProfilesDocument();

        Assert.True(SmartGameDetector.IsDetectedAsGame(
            "DeltaForce.exe",
            @"E:\Delta Force\DeltaForce.exe",
            isFullscreenOnMonitor: true,
            profiles,
            smartAutoDetectEnabled: true));

        Assert.False(SmartGameDetector.IsDetectedAsGame(
            "DeltaForce.exe",
            @"E:\Delta Force\DeltaForce.exe",
            isFullscreenOnMonitor: false,
            profiles,
            smartAutoDetectEnabled: true));
    }

    [Fact]
    public void IgnoredExecutables_OverridesSmartDetection()
    {
        var profiles = new ProfilesDocument
        {
            IgnoredExecutables = ["VALORANT-Win64-Shipping.exe"]
        };

        Assert.False(SmartGameDetector.IsDetectedAsGame(
            "VALORANT-Win64-Shipping.exe",
            @"E:\Riot Games\VALORANT\live\ShooterGame\Binaries\Win64\VALORANT-Win64-Shipping.exe",
            isFullscreenOnMonitor: true,
            profiles,
            smartAutoDetectEnabled: true));
    }

    [Fact]
    public void SmartAutoDetectDisabled_RequiresExplicitWatchedList()
    {
        var profiles = new ProfilesDocument();
        Assert.False(SmartGameDetector.IsDetectedAsGame(
            "VALORANT-Win64-Shipping.exe",
            @"E:\Riot Games\VALORANT\live\ShooterGame\Binaries\Win64\VALORANT-Win64-Shipping.exe",
            isFullscreenOnMonitor: true,
            profiles,
            smartAutoDetectEnabled: false));

        profiles.WatchedExecutables.Add("VALORANT-Win64-Shipping.exe");
        Assert.True(SmartGameDetector.IsDetectedAsGame(
            "VALORANT-Win64-Shipping.exe",
            @"E:\Riot Games\VALORANT\live\ShooterGame\Binaries\Win64\VALORANT-Win64-Shipping.exe",
            isFullscreenOnMonitor: false,
            profiles,
            smartAutoDetectEnabled: false));
    }
}

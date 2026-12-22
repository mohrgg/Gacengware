namespace Gacengware.Core;

/// <summary>
/// Universal smart game detector combining explicit user watchlists, known game library paths,
/// engine executable conventions (e.g. *-Win64-Shipping.exe), and fullscreen heuristics,
/// while strictly excluding browsers, editors, launchers, media players, and OS shells.
/// </summary>
public static class SmartGameDetector
{
    public static readonly HashSet<string> NonGameExclusions = new(StringComparer.OrdinalIgnoreCase)
    {
        // Browsers
        "chrome",
        "msedge",
        "firefox",
        "brave",
        "opera",
        "vivaldi",
        "arc",
        // IDEs & text editors
        "code",
        "devenv",
        "antigravity",
        "cursor",
        "rider64",
        "idea64",
        "notepad",
        "notepad++",
        "sublime_text",
        // Communication, streaming & media
        "discord",
        "spotify",
        "vlc",
        "mpc-hc64",
        "obs64",
        "telegram",
        "whatsapp",
        "slack",
        "teams",
        "ms-teams",
        "zoom",
        // Game launchers & helpers
        "steam",
        "steamwebhelper",
        "epicgameslauncher",
        "riot client",
        "riotclientservices",
        "riotclientux",
        "riotclientcrashhandler",
        "battle.net",
        "upc",
        "eadesktop",
        "gog galaxy",
        // Office & Windows shell / utilities
        "explorer",
        "taskmgr",
        "mmc",
        "cmd",
        "powershell",
        "pwsh",
        "windowsterminal",
        "wt",
        "searchhost",
        "shellexperiencehost",
        "startmenuexperiencehost",
        "applicationframehost",
        "systemsettings",
        "snippingtool",
        "mstsc",
        "winword",
        "excel",
        "powerpnt",
        "gacengware"
    };

    private static readonly string[] LauncherPathExclusions =
    [
        @"\riot client\",
        @"\epic games\launcher\"
    ];

    private static readonly string[] GameLibraryPathMarkers =
    [
        @"\steamapps\common\",
        @"\riot games\",
        @"\epic games\",
        @"\xboxgames\",
        @"\ubisoft game launcher\games\",
        @"\ea games\",
        @"\origin games\",
        @"\gog galaxy\games\",
        @"\games\",
        @"\hoyoverse\",
        @"\wargaming.net\"
    ];

    public static bool IsDetectedAsGame(
        string? executableName,
        string? fullPath,
        bool isFullscreenOnMonitor,
        ProfilesDocument profiles,
        bool smartAutoDetectEnabled)
    {
        if (string.IsNullOrWhiteSpace(executableName))
        {
            return false;
        }

        string exe = ConfigManager.NormalizeExecutableName(executableName);
        if (string.IsNullOrEmpty(exe))
        {
            return false;
        }

        // 1. User explicit ignore list always wins.
        if (profiles.IgnoredExecutables is not null &&
            profiles.IgnoredExecutables.Any(x =>
                string.Equals(ConfigManager.NormalizeExecutableName(x), exe, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        // 2. Explicit user watchlist or override always wins.
        if (ConfigManager.IsWatchedExecutable(profiles, executableName))
        {
            return true;
        }

        // 3. If smart detection is off, stop here.
        if (!smartAutoDetectEnabled)
        {
            return false;
        }

        // 4. Hard exclusions for browsers, editors, launchers, media players, and OS shell.
        if (NonGameExclusions.Contains(exe))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(fullPath))
        {
            foreach (string excludedPath in LauncherPathExclusions)
            {
                if (fullPath.Contains(excludedPath, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }
        }

        // 5. Common Unreal Engine shipping executable pattern (Valorant, Fortnite, etc.).
        if (exe.EndsWith("-Win64-Shipping", StringComparison.OrdinalIgnoreCase) ||
            exe.EndsWith("-WinGDK-Shipping", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // 6. Common game library directory markers.
        if (!string.IsNullOrWhiteSpace(fullPath))
        {
            foreach (string marker in GameLibraryPathMarkers)
            {
                if (fullPath.Contains(marker, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        // 7. Fallback: non-excluded fullscreen app covering its monitor (e.g. custom install folder games).
        return isFullscreenOnMonitor;
    }
}

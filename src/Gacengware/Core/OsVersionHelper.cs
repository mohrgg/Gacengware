namespace Gacengware.Core;

public static class OsVersionHelper
{
    public static bool IsWindows11 => IsWindows11Build(Environment.OSVersion.Version);

    public static bool IsWindows11Build(Version version) =>
        version.Major >= 10 && version.Build >= 22000;

    /// <summary>
    /// Windows 10 1809–1909 (builds 17763–18999) uses DWM attribute 19 for immersive dark mode;
    /// Windows 10 2004+ (build 19041+) and Windows 11 use attribute 20.
    /// </summary>
    public static bool NeedsLegacyDarkModeAttribute(Version version) =>
        version.Major == 10 && version.Build >= 17763 && version.Build < 19041;

    /// <summary>
    /// Windows 10 applies NtSetTimerResolution system-wide by default; Windows 11 22H2+ is per-process
    /// unless GlobalTimerResolutionRequests=1 is configured in the kernel registry key.
    /// </summary>
    public static bool HasSystemWideTimerByDefault(Version version) =>
        !IsWindows11Build(version);

    public static string DescribeOs(Version? version = null)
    {
        Version v = version ?? Environment.OSVersion.Version;
        string name = IsWindows11Build(v) ? "Windows 11" : "Windows 10";
        return $"{name} (Build {v.Build})";
    }
}

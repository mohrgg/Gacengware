using Gacengware.Core;

namespace Gacengware.Tests;

public sealed class OsVersionHelperTests
{
    [Theory]
    [InlineData(10, 0, 17763, false)] // Windows 10 1809
    [InlineData(10, 0, 19045, false)] // Windows 10 22H2
    [InlineData(10, 0, 22000, true)]  // Windows 11 21H2
    [InlineData(10, 0, 26100, true)]  // Windows 11 24H2
    public void IsWindows11Build_DistinguishesWin10AndWin11Correctly(int major, int minor, int build, bool expectedWin11)
    {
        var version = new Version(major, minor, build);
        Assert.Equal(expectedWin11, OsVersionHelper.IsWindows11Build(version));
    }

    [Theory]
    [InlineData(17763, true)]  // Win10 1809 -> attribute 19
    [InlineData(18363, true)]  // Win10 1909 -> attribute 19
    [InlineData(19041, false)] // Win10 2004 -> attribute 20
    [InlineData(19045, false)] // Win10 22H2 -> attribute 20
    [InlineData(22631, false)] // Win11 23H2 -> attribute 20
    public void NeedsLegacyDarkModeAttribute_TrueOnlyForWin10Pre20H1(int build, bool expectedLegacy)
    {
        var version = new Version(10, 0, build);
        Assert.Equal(expectedLegacy, OsVersionHelper.NeedsLegacyDarkModeAttribute(version));
    }

    [Fact]
    public void HasSystemWideTimerByDefault_TrueOnWin10FalseOnWin11()
    {
        Assert.True(OsVersionHelper.HasSystemWideTimerByDefault(new Version(10, 0, 19045)));
        Assert.False(OsVersionHelper.HasSystemWideTimerByDefault(new Version(10, 0, 26100)));
    }

    [Fact]
    public void DescribeOs_FormatsWin10AndWin11LabelsCleanly()
    {
        Assert.Equal("Windows 10 (Build 19045)", OsVersionHelper.DescribeOs(new Version(10, 0, 19045)));
        Assert.Equal("Windows 11 (Build 26100)", OsVersionHelper.DescribeOs(new Version(10, 0, 26100)));
    }
}

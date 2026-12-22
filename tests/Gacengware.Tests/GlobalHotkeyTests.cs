using Gacengware.Core;

namespace Gacengware.Tests;

public sealed class GlobalHotkeyTests
{
    [Theory]
    [InlineData("Ctrl+Alt+G", HotkeyParser.ModControl | HotkeyParser.ModAlt | HotkeyParser.ModNoRepeat, (uint)'G', "Ctrl+Alt+G")]
    [InlineData("ctrl + shift + f9", HotkeyParser.ModControl | HotkeyParser.ModShift | HotkeyParser.ModNoRepeat, 0x78u, "Ctrl+Shift+F9")]
    [InlineData("Alt+Shift+1", HotkeyParser.ModAlt | HotkeyParser.ModShift | HotkeyParser.ModNoRepeat, (uint)'1', "Alt+Shift+1")]
    [InlineData("Win+Ctrl+Home", HotkeyParser.ModWin | HotkeyParser.ModControl | HotkeyParser.ModNoRepeat, 0x24u, "Ctrl+Win+Home")]
    public void TryParse_ValidHotkeys_ParsesModifiersAndVirtualKey(
        string input,
        uint expectedMods,
        uint expectedVk,
        string expectedNormalized)
    {
        bool ok = HotkeyParser.TryParse(input, out uint mods, out uint vk, out string normalized);

        Assert.True(ok);
        Assert.Equal(expectedMods, mods);
        Assert.Equal(expectedVk, vk);
        Assert.Equal(expectedNormalized, normalized);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("G")]
    [InlineData("Ctrl+")]
    [InlineData("Ctrl+Alt+Nope")]
    [InlineData("Ctrl+A+B")]
    public void TryParse_InvalidHotkeys_ReturnsFalse(string input)
    {
        bool ok = HotkeyParser.TryParse(input, out _, out _, out _);
        Assert.False(ok);
    }
}

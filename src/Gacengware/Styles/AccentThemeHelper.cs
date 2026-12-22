using System.Windows;
using System.Windows.Media;

namespace Gacengware.Styles;

public static class AccentThemeHelper
{
    // Windows 11 default dark-mode accent blue fallback (#60CDFF).
    private static readonly Color DefaultAccent = Color.FromRgb(0x60, 0xCD, 0xFF);

    public static void ApplySystemAccent(ResourceDictionary resources)
    {
        Color accent = ReadComfortableDarkAccent();
        Color fill = Darken(accent, 0.22);
        Color hover = Lighten(accent, 0.14);
        Color fg = ComputeContrastForeground(accent);
        Color fillFg = ComputeContrastForeground(fill);
        Color subtleTint = Color.FromArgb(0x28, accent.R, accent.G, accent.B);
        Color subtleBorder = Color.FromArgb(0x88, accent.R, accent.G, accent.B);

        resources["AccentColor"] = accent;
        resources["AccentBrush"] = Freeze(accent);
        resources["AccentFillBrush"] = Freeze(fill);
        resources["AccentHoverBrush"] = Freeze(hover);
        resources["AccentForegroundBrush"] = Freeze(fg);
        resources["AccentFillForegroundBrush"] = Freeze(fillFg);
        resources["AccentSubtleTintBrush"] = Freeze(subtleTint);
        resources["AccentSubtleBorderBrush"] = Freeze(subtleBorder);
    }

    private static Color ReadComfortableDarkAccent()
    {
        try
        {
            Color glass = SystemParameters.WindowGlassColor;
            if (glass.A == 0)
            {
                return DefaultAccent;
            }

            // Ensure sufficient readability on #202020 dark surface.
            double lum = GetRelativeLuminance(glass);
            if (lum < 0.14)
            {
                return Lighten(glass, 0.38);
            }
            if (lum > 0.85)
            {
                return Darken(glass, 0.15);
            }

            return Color.FromRgb(glass.R, glass.G, glass.B);
        }
        catch
        {
            return DefaultAccent;
        }
    }

    private static Color ComputeContrastForeground(Color bg)
    {
        double lum = GetRelativeLuminance(bg);
        return lum > 0.38
            ? Color.FromRgb(0x0A, 0x10, 0x14)
            : Color.FromRgb(0xFF, 0xFF, 0xFF);
    }

    private static double GetRelativeLuminance(Color c)
    {
        static double Lin(byte channel)
        {
            double s = channel / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Lin(c.R)) + (0.7152 * Lin(c.G)) + (0.0722 * Lin(c.B));
    }

    private static Color Lighten(Color c, double amount) => Color.FromRgb(
        (byte)Math.Clamp(c.R + (255 - c.R) * amount, 0, 255),
        (byte)Math.Clamp(c.G + (255 - c.G) * amount, 0, 255),
        (byte)Math.Clamp(c.B + (255 - c.B) * amount, 0, 255));

    private static Color Darken(Color c, double amount) => Color.FromRgb(
        (byte)Math.Clamp(c.R * (1 - amount), 0, 255),
        (byte)Math.Clamp(c.G * (1 - amount), 0, 255),
        (byte)Math.Clamp(c.B * (1 - amount), 0, 255));

    private static SolidColorBrush Freeze(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}

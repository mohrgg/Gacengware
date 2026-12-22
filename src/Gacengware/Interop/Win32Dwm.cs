using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Gacengware.Core;

namespace Gacengware.Interop;

public static class Win32Dwm
{
    private const int DwmwaUseImmersiveDarkModeLegacy = 19; // Win10 1809–1909
    private const int DwmwaUseImmersiveDarkMode = 20;       // Win10 2004+ & Win11
    private const int DwmwaWindowCornerPreference = 33;     // Win11+
    private const int DwmwaSystemBackdropType = 38;         // Win11 22H2+

    private const int DwmwcpRound = 2;
    private const int DwmsbtTransientWindow = 3; // Acrylic

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd,
        int dwAttribute,
        ref int pvAttribute,
        int cbAttribute);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DestroyIcon(IntPtr hIcon);

    public static void ApplyWindows11FlyoutStyle(Window window) =>
        ApplyPlatformWindowStyle(window);

    public static void ApplyPlatformWindowStyle(Window window)
    {
        var helper = new WindowInteropHelper(window);
        IntPtr hwnd = helper.Handle;
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        try
        {
            int useDark = 1;
            Version osVersion = Environment.OSVersion.Version;
            if (OsVersionHelper.NeedsLegacyDarkModeAttribute(osVersion))
            {
                if (DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkModeLegacy, ref useDark, sizeof(int)) != 0)
                {
                    _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref useDark, sizeof(int));
                }
            }
            else
            {
                if (DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref useDark, sizeof(int)) != 0)
                {
                    _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkModeLegacy, ref useDark, sizeof(int));
                }
            }

            // Rounded corners and system backdrop attributes are Windows 11-only.
            if (OsVersionHelper.IsWindows11Build(osVersion))
            {
                int cornerPref = DwmwcpRound;
                _ = DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref cornerPref, sizeof(int));

                int backdrop = DwmsbtTransientWindow;
                _ = DwmSetWindowAttribute(hwnd, DwmwaSystemBackdropType, ref backdrop, sizeof(int));
            }
        }
        catch
        {
            // Fallback gracefully on unsupported Windows builds.
        }
    }
}

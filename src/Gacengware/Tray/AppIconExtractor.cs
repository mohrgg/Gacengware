using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Gacengware.Interop;
using Drawing = System.Drawing;

namespace Gacengware.Tray;

public static class AppIconExtractor
{
    private const int MaxCacheEntries = 32;
    private const uint ShgfiIcon = 0x000000100;
    private const uint ShgfiLargeIcon = 0x000000000;

    private static readonly object CacheLock = new();
    private static readonly Dictionary<string, ImageSource> Cache = new(StringComparer.OrdinalIgnoreCase);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileInfo
    {
        public IntPtr HIcon;
        public int IIcon;
        public uint DwAttributes;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string SzDisplayName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string SzTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfoW(
        string pszPath,
        uint dwFileAttributes,
        ref ShFileInfo psfi,
        uint cbFileInfo,
        uint uFlags);

    public static ImageSource? GetIconForExecutable(string? fullExePath)
    {
        if (string.IsNullOrWhiteSpace(fullExePath) || !File.Exists(fullExePath))
        {
            return null;
        }

        lock (CacheLock)
        {
            if (Cache.TryGetValue(fullExePath, out ImageSource? cached))
            {
                return cached;
            }
        }

        ImageSource? extracted = ExtractWithShell(fullExePath) ?? ExtractWithDrawing(fullExePath);
        if (extracted is not null)
        {
            lock (CacheLock)
            {
                if (Cache.Count >= MaxCacheEntries)
                {
                    Cache.Clear();
                }
                Cache[fullExePath] = extracted;
            }
        }

        return extracted;
    }

    private static ImageSource? ExtractWithShell(string fullExePath)
    {
        var shfi = new ShFileInfo();
        IntPtr result = SHGetFileInfoW(
            fullExePath,
            0,
            ref shfi,
            (uint)Marshal.SizeOf<ShFileInfo>(),
            ShgfiIcon | ShgfiLargeIcon);

        if (result == IntPtr.Zero || shfi.HIcon == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            BitmapSource bitmap = Imaging.CreateBitmapSourceFromHIcon(
                shfi.HIcon,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            bitmap.Freeze();
            return bitmap;
        }
        catch
        {
            return null;
        }
        finally
        {
            Win32Dwm.DestroyIcon(shfi.HIcon);
        }
    }

    private static ImageSource? ExtractWithDrawing(string fullExePath)
    {
        try
        {
            using Drawing.Icon? icon = Drawing.Icon.ExtractAssociatedIcon(fullExePath);
            if (icon is null)
            {
                return null;
            }

            BitmapSource bitmap = Imaging.CreateBitmapSourceFromHIcon(
                icon.Handle,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            bitmap.Freeze();
            return bitmap;
        }
        catch
        {
            return null;
        }
    }
}

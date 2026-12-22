using System.IO;
using System.Windows;
using System.Windows.Resources;
using Gacengware.Core;
using Gacengware.Interop;
using Drawing = System.Drawing;

namespace Gacengware.Tray;

public sealed class StatusIconFactory : IDisposable
{
    private readonly Drawing.Icon _idleIcon;
    private readonly Drawing.Icon _activeIcon;
    private readonly Drawing.Icon _backgroundIcon;
    private readonly Drawing.Icon _recoveryIcon;
    private bool _disposed;

    public StatusIconFactory()
    {
        using Drawing.Bitmap? baseLogo = LoadBaseLogoBitmap();
        _idleIcon = CreateTrayIcon(baseLogo, badgeColor: null);
        _activeIcon = CreateTrayIcon(baseLogo, Drawing.Color.FromArgb(255, 108, 203, 95));      // Win11 Success #6CCB5F
        _backgroundIcon = CreateTrayIcon(baseLogo, Drawing.Color.FromArgb(255, 252, 225, 0));   // Win11 Warning #FCE100
        _recoveryIcon = CreateTrayIcon(baseLogo, Drawing.Color.FromArgb(255, 255, 153, 164));   // Win11 Critical #FF99A4
    }

    public Drawing.Icon GetIcon(EngineStatusSnapshot status)
    {
        if (status.NeedsRecovery)
        {
            return _recoveryIcon;
        }

        return status.State switch
        {
            GameModeState.ActiveInGame => _activeIcon,
            GameModeState.GameBackground or GameModeState.Cooldown => _backgroundIcon,
            _ => _idleIcon
        };
    }

    private static Drawing.Bitmap? LoadBaseLogoBitmap()
    {
        try
        {
            if (Application.Current is null)
            {
                return null;
            }

            var uri = new Uri("pack://application:,,,/Assets/gacengware-logo.png", UriKind.Absolute);
            StreamResourceInfo? info = Application.GetResourceStream(uri);
            if (info?.Stream is null)
            {
                return null;
            }

            using Stream s = info.Stream;
            using var temp = new Drawing.Bitmap(s);
            return new Drawing.Bitmap(temp);
        }
        catch
        {
            return null;
        }
    }

    private static Drawing.Icon CreateTrayIcon(Drawing.Bitmap? baseLogo, Drawing.Color? badgeColor)
    {
        const int size = 32;
        using var bmp = new Drawing.Bitmap(size, size, Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (Drawing.Graphics g = Drawing.Graphics.FromImage(bmp))
        {
            g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.HighQuality;
            g.InterpolationMode = Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            g.Clear(Drawing.Color.Transparent);

            if (baseLogo is not null)
            {
                g.DrawImage(baseLogo, new Drawing.Rectangle(0, 0, size, size));
            }
            else
            {
                // Fallback minimal geometric mark
                using var bgBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(255, 28, 34, 46));
                g.FillEllipse(bgBrush, 2, 2, size - 4, size - 4);
                using var ringPen = new Drawing.Pen(Drawing.Color.FromArgb(255, 96, 205, 255), 3.0f);
                g.DrawEllipse(ringPen, 5, 5, size - 10, size - 10);
            }

            if (badgeColor is { } accent)
            {
                const int dotSize = 11;
                int x = size - dotSize;
                int y = size - dotSize;

                using var rimBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(255, 20, 20, 24));
                g.FillEllipse(rimBrush, x - 2, y - 2, dotSize + 3, dotSize + 3);

                using var dotBrush = new Drawing.SolidBrush(accent);
                g.FillEllipse(dotBrush, x, y, dotSize - 1, dotSize - 1);
            }
        }

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var temp = Drawing.Icon.FromHandle(hIcon);
            return (Drawing.Icon)temp.Clone();
        }
        finally
        {
            Win32Dwm.DestroyIcon(hIcon);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _idleIcon.Dispose();
        _activeIcon.Dispose();
        _backgroundIcon.Dispose();
        _recoveryIcon.Dispose();
    }
}

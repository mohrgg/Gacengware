using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace Gacengware.Core;

public static class HotkeyParser
{
    public const uint ModAlt = 0x0001;
    public const uint ModControl = 0x0002;
    public const uint ModShift = 0x0004;
    public const uint ModWin = 0x0008;
    public const uint ModNoRepeat = 0x4000;

    private static readonly Dictionary<string, uint> NamedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["HOME"] = 0x24,
        ["END"] = 0x23,
        ["INSERT"] = 0x2D,
        ["INS"] = 0x2D,
        ["DELETE"] = 0x2E,
        ["DEL"] = 0x2E,
        ["PAGEUP"] = 0x21,
        ["PGUP"] = 0x21,
        ["PAGEDOWN"] = 0x22,
        ["PGDN"] = 0x22
    };

    public static bool TryParse(string? text, out uint modifiers, out uint virtualKey, out string normalized)
    {
        modifiers = 0;
        virtualKey = 0;
        normalized = string.Empty;

        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string[] tokens = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length < 2)
        {
            return false;
        }

        bool hasCtrl = false;
        bool hasAlt = false;
        bool hasShift = false;
        bool hasWin = false;
        string? mainKeyLabel = null;

        foreach (string rawToken in tokens)
        {
            string token = rawToken.Trim();
            if (token.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("Control", StringComparison.OrdinalIgnoreCase))
            {
                hasCtrl = true;
                modifiers |= ModControl;
                continue;
            }
            if (token.Equals("Alt", StringComparison.OrdinalIgnoreCase))
            {
                hasAlt = true;
                modifiers |= ModAlt;
                continue;
            }
            if (token.Equals("Shift", StringComparison.OrdinalIgnoreCase))
            {
                hasShift = true;
                modifiers |= ModShift;
                continue;
            }
            if (token.Equals("Win", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("Windows", StringComparison.OrdinalIgnoreCase))
            {
                hasWin = true;
                modifiers |= ModWin;
                continue;
            }

            if (mainKeyLabel is not null)
            {
                // More than one non-modifier key is invalid.
                return false;
            }

            if (!TryParseVirtualKey(token, out virtualKey, out mainKeyLabel))
            {
                return false;
            }
        }

        if (modifiers == 0 || virtualKey == 0 || mainKeyLabel is null)
        {
            return false;
        }

        modifiers |= ModNoRepeat;

        var parts = new List<string>(5);
        if (hasCtrl) parts.Add("Ctrl");
        if (hasAlt) parts.Add("Alt");
        if (hasShift) parts.Add("Shift");
        if (hasWin) parts.Add("Win");
        parts.Add(mainKeyLabel);
        normalized = string.Join('+', parts);
        return true;
    }

    private static bool TryParseVirtualKey(string token, out uint vk, out string label)
    {
        vk = 0;
        label = string.Empty;

        if (token.Length == 1)
        {
            char c = char.ToUpperInvariant(token[0]);
            if (c is >= 'A' and <= 'Z')
            {
                vk = c;
                label = c.ToString();
                return true;
            }
            if (c is >= '0' and <= '9')
            {
                vk = c;
                label = c.ToString();
                return true;
            }
            return false;
        }

        if ((token[0] == 'F' || token[0] == 'f') &&
            int.TryParse(token[1..], out int fNum) &&
            fNum is >= 1 and <= 12)
        {
            vk = (uint)(0x70 + (fNum - 1));
            label = $"F{fNum}";
            return true;
        }

        if (NamedKeys.TryGetValue(token, out uint namedVk))
        {
            vk = namedVk;
            label = namedVk switch
            {
                0x24 => "Home",
                0x23 => "End",
                0x2D => "Insert",
                0x2E => "Delete",
                0x21 => "PageUp",
                0x22 => "PageDown",
                _ => token
            };
            return true;
        }

        return false;
    }
}

public sealed class GlobalHotkeyManager : IDisposable
{
    private const int HotkeyId = 1;
    private const int WmHotkey = 0x0312;
    private static readonly IntPtr HwndMessage = new(-3);

    private readonly Logger _logger;
    private HwndSource? _hwndSource;
    private bool _registered;
    private bool _disposed;

    public bool IsRegistered => _registered;
    public string ActiveHotkey { get; private set; } = string.Empty;
    public string StatusMessage { get; private set; } = "Hotkey not registered.";

    public event Action? HotkeyPressed;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    public GlobalHotkeyManager(Logger logger)
    {
        _logger = logger;
        var parameters = new HwndSourceParameters("Gacengware_HotkeyHost")
        {
            ParentWindow = HwndMessage,
            Width = 0,
            Height = 0,
            WindowStyle = 0
        };
        _hwndSource = new HwndSource(parameters);
        _hwndSource.AddHook(WndProc);
    }

    public bool RegisterOrUpdate(string? hotkeyText)
    {
        UnregisterCurrent();

        if (string.IsNullOrWhiteSpace(hotkeyText))
        {
            ActiveHotkey = string.Empty;
            StatusMessage = "Global hotkey disabled.";
            return false;
        }

        if (!HotkeyParser.TryParse(hotkeyText, out uint modifiers, out uint vk, out string normalized))
        {
            ActiveHotkey = string.Empty;
            StatusMessage = $"Invalid hotkey format: '{hotkeyText}'.";
            _logger.Warn(StatusMessage);
            return false;
        }

        if (_hwndSource is null || _hwndSource.Handle == IntPtr.Zero)
        {
            StatusMessage = "Hotkey message window unavailable.";
            _logger.Warn(StatusMessage);
            return false;
        }

        if (RegisterHotKey(_hwndSource.Handle, HotkeyId, modifiers, vk))
        {
            _registered = true;
            ActiveHotkey = normalized;
            StatusMessage = $"Global hotkey '{normalized}' registered.";
            _logger.Info(StatusMessage);
            return true;
        }

        int err = Marshal.GetLastWin32Error();
        ActiveHotkey = normalized;
        StatusMessage = $"Could not register '{normalized}' (Win32 error {err} — may be in use by another app).";
        _logger.Warn(StatusMessage);
        return false;
    }

    private void UnregisterCurrent()
    {
        if (_registered && _hwndSource is not null && _hwndSource.Handle != IntPtr.Zero)
        {
            _ = UnregisterHotKey(_hwndSource.Handle, HotkeyId);
            _registered = false;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && wParam.ToInt32() == HotkeyId)
        {
            handled = true;
            _logger.Info($"Global hotkey '{ActiveHotkey}' pressed.");
            HotkeyPressed?.Invoke();
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        UnregisterCurrent();
        if (_hwndSource is not null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource.Dispose();
            _hwndSource = null;
        }
    }
}

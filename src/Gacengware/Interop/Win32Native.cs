using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Gacengware.Core;

namespace Gacengware.Interop;

public static class Win32Native
{
    public const uint EventSystemForeground = 0x0003;
    public const uint WinEventOutOfContext = 0x0000;
    public const uint WinEventSkipOwnProcess = 0x0002;

    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint MonitorDefaultToNearest = 0x00000002;
    private const int GwlStyle = -16;
    private const int GwlExStyle = -20;
    private const int WsCaption = 0x00C00000;
    private const int WsExToolWindow = 0x00000080;

    private static readonly HashSet<string> GenericEngineDescriptions = new(StringComparer.OrdinalIgnoreCase)
    {
        "Unreal Engine",
        "UnrealEngine",
        "BootstrapPackagedGame",
        "UnityPlayer"
    };

    private static readonly HashSet<string> ExcludedShellExecutables = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer",
        "TextInputHost",
        "ApplicationFrameHost",
        "SearchHost",
        "ShellExperienceHost",
        "StartMenuExperienceHost",
        "SystemSettings",
        "LockApp",
        "Gacengware"
    };

    public delegate void WinEventDelegate(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime);

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfoExW
    {
        public int CbSize;
        public Rect RcMonitor;
        public Rect RcWork;
        public uint DwFlags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string SzDevice;
    }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr SetWinEventHook(
        uint eventMin,
        uint eventMax,
        IntPtr hmodWinEventProc,
        WinEventDelegate lpfnWinEventProc,
        uint idProcess,
        uint idThread,
        uint dwFlags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool UnhookWinEvent(IntPtr hWinEventHook);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLengthW(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetDesktopWindow();

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out Rect lpRect);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MonitorInfoExW lpmi);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageNameW(IntPtr hProcess, uint dwFlags, StringBuilder lpExeName, ref uint lpdwSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    public static string? TryGetProcessImagePath(uint pid)
    {
        if (pid == 0)
        {
            return null;
        }

        IntPtr hProcess = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (hProcess == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var buffer = new StringBuilder(1024);
            uint size = (uint)buffer.Capacity;
            if (!QueryFullProcessImageNameW(hProcess, 0, buffer, ref size) || size == 0)
            {
                return null;
            }

            return buffer.ToString();
        }
        catch
        {
            return null;
        }
        finally
        {
            CloseHandle(hProcess);
        }
    }

    public static string? TryGetProcessExecutable(uint pid)
    {
        string? path = TryGetProcessImagePath(pid);
        if (!string.IsNullOrWhiteSpace(path))
        {
            return Path.GetFileName(path);
        }

        // Fallback if kernel anti-cheat restricts OpenProcess image path query.
        if (pid == 0)
        {
            return null;
        }

        try
        {
            using var proc = Process.GetProcessById((int)pid);
            return string.IsNullOrWhiteSpace(proc.ProcessName) ? null : $"{proc.ProcessName}.exe";
        }
        catch
        {
            return null;
        }
    }

    public static bool IsWindowFullscreenOnMonitor(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || hwnd == GetShellWindow() || hwnd == GetDesktopWindow())
        {
            return false;
        }

        try
        {
            if (!GetWindowRect(hwnd, out Rect winRect))
            {
                return false;
            }

            IntPtr hMonitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
            if (hMonitor == IntPtr.Zero)
            {
                return false;
            }

            var info = new MonitorInfoExW { CbSize = Marshal.SizeOf<MonitorInfoExW>() };
            if (!GetMonitorInfoW(hMonitor, ref info))
            {
                return false;
            }

            int monW = info.RcMonitor.Right - info.RcMonitor.Left;
            int monH = info.RcMonitor.Bottom - info.RcMonitor.Top;
            int winW = winRect.Right - winRect.Left;
            int winH = winRect.Bottom - winRect.Top;
            if (monW <= 0 || monH <= 0 || winW <= 0 || winH <= 0)
            {
                return false;
            }

            bool coversMonitor = winW >= monW * 0.98 && winH >= monH * 0.98;
            if (!coversMonitor)
            {
                return false;
            }

            int style = GetWindowLong(hwnd, GwlStyle);
            bool hasCaption = (style & WsCaption) == WsCaption;
            return !hasCaption || winH >= monH;
        }
        catch
        {
            return false;
        }
    }

    public static string? TryGetWindowTitle(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            int len = GetWindowTextLengthW(hwnd);
            if (len <= 0)
            {
                return null;
            }

            var sb = new StringBuilder(len + 1);
            _ = GetWindowTextW(hwnd, sb, sb.Capacity);
            string title = sb.ToString().Trim();
            return string.IsNullOrEmpty(title) ? null : title;
        }
        catch
        {
            return null;
        }
    }

    public static string TryGetExeFriendlyName(string? fullPath, string? fallbackExe, string? windowTitle = null)
    {
        if (!string.IsNullOrWhiteSpace(fullPath) && File.Exists(fullPath))
        {
            try
            {
                var info = FileVersionInfo.GetVersionInfo(fullPath);
                string? desc = info.FileDescription?.Trim();
                if (!string.IsNullOrWhiteSpace(desc) && !GenericEngineDescriptions.Contains(desc))
                {
                    return desc;
                }

                string? prod = info.ProductName?.Trim();
                if (!string.IsNullOrWhiteSpace(prod) && !GenericEngineDescriptions.Contains(prod))
                {
                    return prod;
                }
            }
            catch
            {
                // Ignore version info errors on restricted files.
            }
        }

        if (!string.IsNullOrWhiteSpace(windowTitle))
        {
            string trimmedTitle = windowTitle.Trim();
            if (trimmedTitle.Length is > 0 and <= 42)
            {
                return trimmedTitle;
            }
        }

        if (!string.IsNullOrWhiteSpace(fallbackExe))
        {
            string normalized = ConfigManager.NormalizeExecutableName(fallbackExe);
            if (!string.IsNullOrEmpty(normalized))
            {
                return normalized;
            }
        }

        return "Game";
    }

    public static string? TryGetDisplayDeviceForWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            IntPtr hMonitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
            if (hMonitor == IntPtr.Zero)
            {
                return null;
            }

            var info = new MonitorInfoExW { CbSize = Marshal.SizeOf<MonitorInfoExW>() };
            if (!GetMonitorInfoW(hMonitor, ref info))
            {
                return null;
            }

            return string.IsNullOrWhiteSpace(info.SzDevice) ? null : info.SzDevice;
        }
        catch
        {
            return null;
        }
    }

    public static List<RunningAppInfo> GetRunningDesktopApps()
    {
        var byExecutable = new Dictionary<string, RunningAppInfo>(StringComparer.OrdinalIgnoreCase);
        uint ownPid = (uint)Environment.ProcessId;

        EnumWindows((hwnd, lParam) =>
        {
            if (!IsWindowVisible(hwnd))
            {
                return true;
            }

            int exStyle = GetWindowLong(hwnd, GwlExStyle);
            if ((exStyle & WsExToolWindow) != 0)
            {
                return true;
            }

            int textLength = GetWindowTextLengthW(hwnd);
            if (textLength <= 0)
            {
                return true;
            }

            _ = GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0 || pid == ownPid)
            {
                return true;
            }

            string? exe = TryGetProcessExecutable(pid);
            if (string.IsNullOrWhiteSpace(exe))
            {
                return true;
            }

            string baseName = ConfigManager.NormalizeExecutableName(exe);
            if (ExcludedShellExecutables.Contains(baseName) || byExecutable.ContainsKey(exe))
            {
                return true;
            }

            var sb = new StringBuilder(textLength + 1);
            _ = GetWindowTextW(hwnd, sb, sb.Capacity);
            string title = sb.ToString().Trim();
            if (string.IsNullOrEmpty(title))
            {
                return true;
            }

            string? display = TryGetDisplayDeviceForWindow(hwnd);
            byExecutable[exe] = new RunningAppInfo(exe, title, (int)pid, display);
            return true;
        }, IntPtr.Zero);

        return byExecutable.Values
            .OrderBy(app => app.WindowTitle, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static bool IsProcessExecutableRunning(string executableName)
    {
        string normalized = ConfigManager.NormalizeExecutableName(executableName);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return false;
        }

        try
        {
            Process[] matches = Process.GetProcessesByName(normalized);
            bool running = matches.Length > 0;
            foreach (Process p in matches)
            {
                p.Dispose();
            }
            return running;
        }
        catch
        {
            // Assume running if query is transiently denied so we don't prematurely roll back.
            return true;
        }
    }
}

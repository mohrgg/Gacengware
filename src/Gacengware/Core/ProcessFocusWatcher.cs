using Gacengware.Interop;

namespace Gacengware.Core;

/// <summary>
/// Tracks foreground window changes via SetWinEventHook (no aggressive polling)
/// and checks tracked game exit on a lightweight 2-second timer only while a game session is active.
/// </summary>
public sealed class ProcessFocusWatcher : IDisposable
{
    private readonly GameModeEngine _engine;
    private readonly Logger _logger;
    private readonly Win32Native.WinEventDelegate _winEventCallback;
    private readonly uint _ownPid = (uint)Environment.ProcessId;

    private IntPtr _hookHandle;
    private System.Threading.Timer? _exitPollTimer;
    private bool _disposed;

    public bool IsHookActive => _hookHandle != IntPtr.Zero;

    public ProcessFocusWatcher(GameModeEngine engine, Logger logger)
    {
        _engine = engine;
        _logger = logger;
        // Keep delegate rooted on instance so GC never collects it while hook is active.
        _winEventCallback = OnWinEvent;
    }

    public void Start()
    {
        if (_hookHandle != IntPtr.Zero)
        {
            return;
        }

        _hookHandle = Win32Native.SetWinEventHook(
            Win32Native.EventSystemForeground,
            Win32Native.EventSystemForeground,
            IntPtr.Zero,
            _winEventCallback,
            0,
            0,
            Win32Native.WinEventOutOfContext | Win32Native.WinEventSkipOwnProcess);

        if (_hookHandle == IntPtr.Zero)
        {
            _logger.Error("Failed to install EVENT_SYSTEM_FOREGROUND hook.");
        }
        else
        {
            _logger.Info("ProcessFocusWatcher started (SetWinEventHook active).");
        }

        _exitPollTimer = new System.Threading.Timer(OnExitPollTick, null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));

        // Evaluate current foreground window once on startup in case a watched game is already active.
        IntPtr fg = Win32Native.GetForegroundWindow();
        if (fg != IntPtr.Zero)
        {
            ProcessWindowFocus(fg);
        }
    }

    private void OnWinEvent(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (_disposed || hwnd == IntPtr.Zero || eventType != Win32Native.EventSystemForeground)
        {
            return;
        }

        ProcessWindowFocus(hwnd);
    }

    private void ProcessWindowFocus(IntPtr hwnd)
    {
        _ = Win32Native.GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0 || pid == _ownPid)
        {
            // Ignore Gacengware's own Flyout/Settings windows so clicking them doesn't flip Alt+Tab state.
            return;
        }

        string? fullPath = Win32Native.TryGetProcessImagePath(pid);
        string? exeName = !string.IsNullOrWhiteSpace(fullPath)
            ? System.IO.Path.GetFileName(fullPath)
            : Win32Native.TryGetProcessExecutable(pid);
        string? windowTitle = Win32Native.TryGetWindowTitle(hwnd);
        string? displayName = exeName is null ? null : Win32Native.TryGetExeFriendlyName(fullPath, exeName, windowTitle);
        bool isFullscreen = Win32Native.IsWindowFullscreenOnMonitor(hwnd);
        _ = HandleFocusChangeSafeAsync(exeName, hwnd, fullPath, displayName, isFullscreen);
    }

    private async Task HandleFocusChangeSafeAsync(
        string? executableName,
        IntPtr hwnd,
        string? executablePath,
        string? displayName,
        bool isFullscreenOnMonitor)
    {
        try
        {
            await _engine.OnGameFocusChangedAsync(
                executableName,
                hwnd,
                executablePath,
                displayName,
                isFullscreenOnMonitor).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.Error($"Error handling foreground change for '{executableName}'.", ex);
        }
    }

    private void OnExitPollTick(object? state)
    {
        if (_disposed || !_engine.ShouldTrackGameExit)
        {
            return;
        }

        string? exe = _engine.ActiveTriggerExecutable;
        if (string.IsNullOrWhiteSpace(exe))
        {
            return;
        }

        if (!Win32Native.IsProcessExecutableRunning(exe))
        {
            _ = HandleGameExitSafeAsync();
        }
    }

    private async Task HandleGameExitSafeAsync()
    {
        try
        {
            await _engine.OnTrackedGameExitedAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.Error("Error handling tracked game exit.", ex);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _exitPollTimer?.Dispose();
        _exitPollTimer = null;

        if (_hookHandle != IntPtr.Zero)
        {
            Win32Native.UnhookWinEvent(_hookHandle);
            _hookHandle = IntPtr.Zero;
        }

        GC.KeepAlive(_winEventCallback);
    }
}

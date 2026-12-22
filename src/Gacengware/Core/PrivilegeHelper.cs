using System.Diagnostics;
using System.Security.Principal;

namespace Gacengware.Core;

public static class PrivilegeHelper
{
    public const string AutoStartTaskName = "Gacengware_AutoStart";

    public static bool IsAdministrator()
    {
        try
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public static bool RestartAsAdministrator()
    {
        try
        {
            string? exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath))
            {
                return false;
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = exePath,
                UseShellExecute = true,
                Verb = "runas"
            });
            return true;
        }
        catch
        {
            // User declined UAC prompt or launch failed.
            return false;
        }
    }

    public static bool IsElevatedAutostartInstalled() =>
        RunSchtasks($"/Query /TN \"{AutoStartTaskName}\"") == 0;

    public static bool InstallElevatedAutostart(out string message)
    {
        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath))
        {
            message = "Could not resolve executable path.";
            return false;
        }

        string args = $"/Create /TN \"{AutoStartTaskName}\" /TR \"\\\"{exePath}\\\"\" /SC ONLOGON /RL HIGHEST /F";
        int code = RunSchtasks(args);
        if (code == 0)
        {
            message = "Elevated autostart installed (Task Scheduler).";
            return true;
        }

        message = $"schtasks failed (exit code {code}). Administrator rights required.";
        return false;
    }

    public static bool RemoveElevatedAutostart(out string message)
    {
        int code = RunSchtasks($"/Delete /TN \"{AutoStartTaskName}\" /F");
        if (code == 0)
        {
            message = "Elevated autostart removed.";
            return true;
        }

        message = $"schtasks delete failed (exit code {code}).";
        return false;
    }

    private static int RunSchtasks(string arguments)
    {
        try
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = arguments,
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });

            if (proc is null)
            {
                return -1;
            }

            proc.WaitForExit(5000);
            return proc.ExitCode;
        }
        catch
        {
            return -1;
        }
    }
}

using System.IO;
using System.Text;

namespace Gacengware.Core;

public sealed class Logger
{
    private const long MaxLogSizeBytes = 2 * 1024 * 1024;
    private readonly object _lock = new();
    private readonly string _logFilePath;

    public string LogFilePath => _logFilePath;

    public Logger(string? baseDirectory = null)
    {
        string root = string.IsNullOrWhiteSpace(baseDirectory)
            ? GetDefaultBaseDirectory()
            : baseDirectory;

        string logsDir = Path.Combine(root, "logs");
        Directory.CreateDirectory(logsDir);
        _logFilePath = Path.Combine(logsDir, "gacengware.log");
    }

    public static string GetDefaultBaseDirectory() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Gacengware");

    public void Info(string message) => Write("INFO", message);
    public void Warn(string message) => Write("WARN", message);
    public void Error(string message, Exception? ex = null)
    {
        string full = ex is null ? message : $"{message} | {ex.GetType().Name}: {ex.Message}";
        Write("ERROR", full);
    }

    private void Write(string level, string message)
    {
        string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] {message}{Environment.NewLine}";
        lock (_lock)
        {
            try
            {
                RotateIfNeeded();
                File.AppendAllText(_logFilePath, line, Encoding.UTF8);
            }
            catch
            {
                // Logging must never crash the application.
            }
        }
    }

    private void RotateIfNeeded()
    {
        if (!File.Exists(_logFilePath))
        {
            return;
        }

        var info = new FileInfo(_logFilePath);
        if (info.Length < MaxLogSizeBytes)
        {
            return;
        }

        string archivePath = _logFilePath + ".old";
        File.Move(_logFilePath, archivePath, overwrite: true);
    }
}

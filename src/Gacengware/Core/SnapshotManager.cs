using System.IO;
using System.Text.Json;

namespace Gacengware.Core;

public sealed class SnapshotManager
{
    private readonly Logger _logger;
    public string SnapshotPath { get; }

    public bool SnapshotExists => File.Exists(SnapshotPath);

    public SnapshotManager(Logger logger, string? baseDirectory = null)
    {
        _logger = logger;
        string root = string.IsNullOrWhiteSpace(baseDirectory)
            ? Logger.GetDefaultBaseDirectory()
            : baseDirectory;

        Directory.CreateDirectory(root);
        SnapshotPath = Path.Combine(root, "active_session_snapshot.json");
    }

    public void SaveAtomic(SessionSnapshot snapshot)
    {
        string? dir = Path.GetDirectoryName(SnapshotPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string tempPath = SnapshotPath + ".tmp";
        byte[] jsonBytes = JsonSerializer.SerializeToUtf8Bytes(snapshot, ConfigManager.SerializerOptions);
        using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.Write(jsonBytes);
            fs.Flush(flushToDisk: true);
        }
        File.Move(tempPath, SnapshotPath, overwrite: true);
    }

    public bool TryLoad(out SessionSnapshot? snapshot)
    {
        snapshot = null;
        if (!File.Exists(SnapshotPath))
        {
            return false;
        }

        try
        {
            string json = File.ReadAllText(SnapshotPath);
            snapshot = JsonSerializer.Deserialize<SessionSnapshot>(json, ConfigManager.SerializerOptions);
            if (snapshot is null)
            {
                QuarantineCorruptFile("Deserialized null snapshot.");
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            _logger.Error("Corrupted session snapshot detected.", ex);
            QuarantineCorruptFile(ex.Message);
            return false;
        }
    }

    public void Delete()
    {
        try
        {
            if (File.Exists(SnapshotPath))
            {
                File.Delete(SnapshotPath);
            }
        }
        catch (Exception ex)
        {
            _logger.Error("Failed to delete active_session_snapshot.json.", ex);
        }
    }

    private void QuarantineCorruptFile(string reason)
    {
        try
        {
            if (!File.Exists(SnapshotPath))
            {
                return;
            }

            string stamp = DateTime.UtcNow.ToString("yyyyMMddHHmmssfff");
            string corruptPath = $"{SnapshotPath}.corrupt.{stamp}";
            File.Move(SnapshotPath, corruptPath, overwrite: true);
            _logger.Warn($"Quarantined corrupt snapshot to '{corruptPath}'. Reason: {reason}");
        }
        catch (Exception ex)
        {
            _logger.Error("Failed to quarantine corrupt snapshot file.", ex);
        }
    }
}

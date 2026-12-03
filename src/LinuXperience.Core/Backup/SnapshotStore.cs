using System.Text.Json;

namespace LinuXperience.Core.Backup;

public enum SnapshotStatus { Missing, Ok, Corrupt }

public sealed record SnapshotLoadResult(SnapshotStatus Status, WindowsSnapshot? Snapshot, string? Error);

/// <summary>
/// Holds the ORIGINAL Windows configuration while LinuXperience is active.
/// The file existing means "customization is active (or was interrupted)"; there is no second flag to get out of sync.
/// </summary>
public sealed class SnapshotStore
{
    public const string FileName = "original-snapshot.json";
    /// <summary>SHA-256 of the snapshot file, written right after it. A snapshot without one (made by 0.7.x) is accepted but cannot be integrity-checked.</summary>
    public const string HashFileName = "original-snapshot.json.sha256";
    private const int HistoryToKeep = 10;
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private readonly string _dir;
    public SnapshotStore(string directory) => _dir = directory;

    public string FilePath => Path.Combine(_dir, FileName);
    public string HashPath => Path.Combine(_dir, HashFileName);
    private string HistoryDir => Path.Combine(_dir, "history");
    public bool Exists => File.Exists(FilePath);

    /// <summary>
    /// Writes the backup atomically, reads it back and proves it matches before returning. If this throws, the caller must not change
    /// any Windows setting: there is no verified backup to return to. A timestamped copy is also kept in the history folder.
    /// </summary>
    public void SaveOriginal(WindowsSnapshot snapshot)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(snapshot, Json));
        var hash = FileIntegrity.Sha256Hex(bytes);
        AtomicFile.WriteAllBytes(FilePath, bytes);
        if (!FileIntegrity.HexEquals(FileIntegrity.Sha256HexOfFile(FilePath), hash))
            throw new IOException("The backup file did not read back correctly.");
        AtomicFile.WriteAllText(HashPath, hash);
        try
        {
            Directory.CreateDirectory(HistoryDir);
            AtomicFile.WriteAllBytes(Path.Combine(HistoryDir, $"captured-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}.json"), bytes);
            Prune(HistoryDir, "captured-");
        }
        catch (Exception) { /* the extra timestamped copy is a convenience; the verified active backup above is what matters */ }
    }

    public SnapshotLoadResult Load()
    {
        if (!File.Exists(FilePath)) return new SnapshotLoadResult(SnapshotStatus.Missing, null, null);
        try
        {
            var bytes = File.ReadAllBytes(FilePath);
            if (File.Exists(HashPath) && !FileIntegrity.HexEquals(FileIntegrity.Sha256Hex(bytes), File.ReadAllText(HashPath)))
                return new SnapshotLoadResult(SnapshotStatus.Corrupt, null, "The backup file failed its integrity check (it was changed or damaged after it was written).");
            var snap = JsonSerializer.Deserialize<WindowsSnapshot>(System.Text.Encoding.UTF8.GetString(bytes), Json);
            if (snap is null) return new SnapshotLoadResult(SnapshotStatus.Corrupt, null, "Backup file is empty.");
            if (snap.SchemaVersion != 1)
                return new SnapshotLoadResult(SnapshotStatus.Corrupt, null, $"Unsupported backup version {snap.SchemaVersion}.");
            return new SnapshotLoadResult(SnapshotStatus.Ok, snap, null);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return new SnapshotLoadResult(SnapshotStatus.Corrupt, null, ex.Message);
        }
    }

    /// <summary>After a successful restore: keep a history copy (never silently delete a backup) and clear the active snapshot.</summary>
    public void Archive()
    {
        if (!File.Exists(FilePath)) return;
        Directory.CreateDirectory(HistoryDir);
        var name = $"restored-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}.json";
        File.Move(FilePath, Path.Combine(HistoryDir, name), overwrite: false);
        DeleteHashFile();
        Prune(HistoryDir, "restored-");
    }

    /// <summary>Moves an unreadable snapshot aside so it can be inspected, and returns where it went.</summary>
    public string? Quarantine()
    {
        if (!File.Exists(FilePath)) return null;
        Directory.CreateDirectory(HistoryDir);
        var dest = Path.Combine(HistoryDir, $"corrupt-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}.json");
        File.Move(FilePath, dest, overwrite: false);
        DeleteHashFile();
        Prune(HistoryDir, "corrupt-");
        return dest;
    }

    private void DeleteHashFile()
    {
        try { if (File.Exists(HashPath)) File.Delete(HashPath); } catch (Exception) { /* a stale digest only matters next to a snapshot, and SaveOriginal rewrites it */ }
    }

    private static void Prune(string dir, string prefix)
    {
        try
        {
            var old = Directory.EnumerateFiles(dir, prefix + "*.json")
                .OrderByDescending(f => f, StringComparer.Ordinal)
                .Skip(HistoryToKeep);
            foreach (var f in old) File.Delete(f);
        }
        catch { /* best effort */ }
    }
}

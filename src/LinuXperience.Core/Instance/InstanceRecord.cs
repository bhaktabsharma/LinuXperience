using System.Text.Json;

namespace LinuXperience.Core.Instance;

/// <summary>
/// Written by the running app so that an installer, uninstaller or the user can find exactly that process later,
/// instead of searching for "any process called LinuXperience.exe".
/// </summary>
public sealed class InstanceRecord
{
    public int SchemaVersion { get; set; } = 1;
    public int Pid { get; set; }
    public string ExePath { get; set; } = "";
    public DateTimeOffset StartTimeUtc { get; set; }
    public int SessionId { get; set; }
    public DateTimeOffset RecordedAtUtc { get; set; }
}

public static class InstanceFile
{
    public const string FileName = "instance.json";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };

    /// <summary>Name of the per-session event the running app waits on. Setting it asks that one process to exit.</summary>
    public static string ExitEventName(int pid) => @"Local\LinuXperience.Exit." + pid;

    public static void Write(string runDir, InstanceRecord record) =>
        AtomicFile.WriteAllText(Path.Combine(runDir, FileName), JsonSerializer.Serialize(record, Json));

    /// <summary>Null when there is no record or it cannot be trusted. Never throws.</summary>
    public static InstanceRecord? Read(string runDir)
    {
        try
        {
            var path = Path.Combine(runDir, FileName);
            if (!File.Exists(path) || new FileInfo(path).Length > 4096) return null;
            var r = JsonSerializer.Deserialize<InstanceRecord>(File.ReadAllText(path), Json);
            return r is { SchemaVersion: 1, Pid: > 0 } && !string.IsNullOrWhiteSpace(r.ExePath) ? r : null;
        }
        catch (Exception) { return null; }
    }

    /// <summary>Deletes the record only if it still describes <paramref name="pid"/>; another instance's record is never removed.</summary>
    public static void Delete(string runDir, int pid)
    {
        try
        {
            var current = Read(runDir);
            if (current is not null && current.Pid != pid) return;
            var path = Path.Combine(runDir, FileName);
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception) { /* a stale record is harmless: the stopper re-verifies everything */ }
    }
}

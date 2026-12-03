using System.Text.Json;

namespace LinuXperience.Core.Launcher;

public sealed class LaunchInfo
{
    public int Count { get; set; }
    public DateTimeOffset LastUtc { get; set; }
}

public sealed class UsageData
{
    public int SchemaVersion { get; set; } = 1;
    public List<string> Favorites { get; set; } = new();
    public Dictionary<string, LaunchInfo> Launches { get; set; } = new();
}

/// <summary>
/// Favorites and launch counts. Changes stay in memory and are written by <see cref="Flush"/> only (when the launcher closes
/// or the app exits), so launching an app never causes a disk write by itself.
/// </summary>
public sealed class UsageStore
{
    private const int MaxLaunchEntries = 500;
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private readonly string? _path;
    private UsageData _data = new();
    public bool IsDirty { get; private set; }

    public UsageStore(string? path = null)
    {
        _path = path;
        Load();
    }

    public IReadOnlyList<string> Favorites => _data.Favorites;
    public bool IsFavorite(string id) => _data.Favorites.Contains(id);
    public int LaunchCount(string id) => _data.Launches.TryGetValue(id, out var l) ? l.Count : 0;
    public DateTimeOffset? LastLaunch(string id) => _data.Launches.TryGetValue(id, out var l) ? l.LastUtc : null;

    public void RecordLaunch(string id, DateTimeOffset now)
    {
        if (!_data.Launches.TryGetValue(id, out var l)) _data.Launches[id] = l = new LaunchInfo();
        l.Count++;
        l.LastUtc = now.ToUniversalTime();
        if (_data.Launches.Count > MaxLaunchEntries)
        {
            foreach (var old in _data.Launches.OrderBy(kv => kv.Value.LastUtc).Take(_data.Launches.Count - MaxLaunchEntries).Select(kv => kv.Key).ToList())
                _data.Launches.Remove(old);
        }
        IsDirty = true;
    }

    public bool ToggleFavorite(string id)
    {
        var added = !_data.Favorites.Remove(id);
        if (added) _data.Favorites.Add(id);
        IsDirty = true;
        return added;
    }

    /// <summary>Most recently launched ids first, excluding the given ids.</summary>
    public IReadOnlyList<string> Recent(int count, ISet<string>? exclude = null) =>
        _data.Launches.OrderByDescending(kv => kv.Value.LastUtc)
            .Select(kv => kv.Key).Where(id => exclude is null || !exclude.Contains(id)).Take(count).ToList();

    public void Flush()
    {
        if (!IsDirty || _path is null) { IsDirty = false; return; }
        try
        {
            AtomicFile.WriteAllText(_path, JsonSerializer.Serialize(_data, Json));
            IsDirty = false;
        }
        catch (Exception) { /* keep in memory; try again on the next flush */ }
    }

    private void Load()
    {
        try
        {
            if (_path is null || !File.Exists(_path)) return;
            var d = JsonSerializer.Deserialize<UsageData>(File.ReadAllText(_path), Json);
            if (d is null || d.SchemaVersion != 1) return;
            d.Favorites ??= new();
            d.Launches ??= new();
            _data = d;
        }
        catch (Exception) { _data = new UsageData(); }
    }
}

using System.Text.Json;
using System.Text.Json.Serialization;
using LinuXperience.Core.Performance;
using LinuXperience.Core.Dock;
using LinuXperience.Core.Power;

namespace LinuXperience.Core.Settings;

public sealed class AppSettings
{
    public int SchemaVersion { get; set; } = 1;
    public PerformanceMode Mode { get; set; } = PerformanceMode.Balanced;
    public string? LastThemeId { get; set; }
    public PowerSettings Power { get; set; } = new();
    public DockPrefs Dock { get; set; } = new();
    /// <summary>Window tiling hotkeys (Ctrl+Alt+arrows ...), active while the dock is running. Off by default.</summary>
    public bool TilingEnabled { get; set; }
    /// <summary>Icon pack id for the dock and launcher; null = follow the theme (empty = Windows icons).</summary>
    public string? IconPackId { get; set; }
    /// <summary>
    /// Forced garbage collection plus working-set trimming a few seconds after a window closes. Off by default: it has no measured benefit yet,
    /// and trimmed pages must be read back from memory on the next use. Turn on only if a benchmark on your PC shows it helps.
    /// </summary>
    public bool TrimMemoryAfterClose { get; set; }
}

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _path;
    public SettingsStore(string path) => _path = path;

    /// <summary>Never throws: a missing or damaged settings file simply yields defaults.</summary>
    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(_path)) return new AppSettings();
            var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path), Options) ?? new AppSettings();
            if (!Enum.IsDefined(s.Mode)) s.Mode = PerformanceMode.Balanced;
            s.Power ??= new PowerSettings();
            s.Dock ??= new DockPrefs();
            return s;
        }
        catch { return new AppSettings(); }
    }

    public void Save(AppSettings settings) =>
        AtomicFile.WriteAllText(_path, JsonSerializer.Serialize(settings, Options));
}

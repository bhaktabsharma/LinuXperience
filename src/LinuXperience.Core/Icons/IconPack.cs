using System.Text.Json;
using System.Text.RegularExpressions;
using LinuXperience.Core.Apps;
using LinuXperience.Core.Themes;

namespace LinuXperience.Core.Icons;

public sealed class IconPackDefinition
{
    public int SchemaVersion { get; set; } = 1;
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Category name (Internet, Media, ...) to a PNG used for every app of that category.</summary>
    public Dictionary<string, string> Categories { get; set; } = new();
    /// <summary>Normalized app name (e.g. "google chrome") to a PNG for that specific app.</summary>
    public Dictionary<string, string> Apps { get; set; } = new();
}

/// <summary>An opt-in set of icons for the dock and launcher. Windows' own icons are never modified.</summary>
public sealed class IconPack
{
    private static readonly Regex IdPattern = new("^[a-z0-9][a-z0-9-]{1,39}$", RegexOptions.Compiled);
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public IconPackDefinition Definition { get; }
    public string Directory { get; }
    private readonly Dictionary<string, string> _apps;

    private IconPack(IconPackDefinition d, string dir)
    {
        Definition = d;
        Directory = dir;
        _apps = d.Apps.ToDictionary(kv => AppText.Normalize(kv.Key), kv => kv.Value);
    }

    /// <summary>Full path of the icon to use for an app, or null to keep the Windows icon.</summary>
    public string? Resolve(AppEntry app)
    {
        if (_apps.TryGetValue(AppText.Normalize(app.Name), out var file)) return Path.Combine(Directory, file);
        if (Definition.Categories.TryGetValue(app.Category.ToString(), out var cat)) return Path.Combine(Directory, cat);
        return null;
    }

    public static IReadOnlyList<string> Validate(IconPackDefinition d, string? directory)
    {
        var e = new List<string>();
        if (d.SchemaVersion != 1) e.Add("Unsupported schemaVersion.");
        if (!IdPattern.IsMatch(d.Id ?? "")) e.Add("id must be 2-40 characters: a-z, 0-9 and '-'.");
        if (string.IsNullOrWhiteSpace(d.Name)) e.Add("name is required.");
        foreach (var (key, file) in d.Categories.Concat(d.Apps))
        {
            if (!ThemeValidator.IsSafeFileName(file ?? "") || Path.GetExtension(file ?? "").ToLowerInvariant() != ".png") { e.Add($"{key}: '{file}' must be a plain .png file name."); continue; }
            if (directory is null) continue;
            var path = Path.Combine(directory, file!);
            if (!File.Exists(path)) e.Add($"{key}: '{file}' is missing.");
            else if (!HasPngSignature(path)) e.Add($"{key}: '{file}' is not a PNG image.");
        }
        foreach (var cat in d.Categories.Keys)
            if (!Enum.TryParse<AppCategory>(cat, out _)) e.Add($"unknown category '{cat}'.");
        return e;
    }

    private static bool HasPngSignature(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            Span<byte> h = stackalloc byte[8];
            return fs.Read(h) == 8 && ImageSniffer.LooksLikeImage(h) && h[0] == 0x89;
        }
        catch (IOException) { return false; }
    }

    public static (IReadOnlyList<IconPack> Packs, IReadOnlyList<string> Problems) Load(string root)
    {
        var packs = new List<IconPack>();
        var problems = new List<string>();
        if (!System.IO.Directory.Exists(root)) return (packs, problems);
        foreach (var dir in System.IO.Directory.EnumerateDirectories(root).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            var file = Path.Combine(dir, "pack.json");
            var folder = Path.GetFileName(dir);
            if (!File.Exists(file)) continue;
            try
            {
                if (new FileInfo(file).Length > 128 * 1024) { problems.Add(folder + ": pack.json is too large."); continue; }
                var def = JsonSerializer.Deserialize<IconPackDefinition>(File.ReadAllText(file), Json);
                if (def is null) { problems.Add(folder + ": pack.json is empty."); continue; }
                def.Categories ??= new(); def.Apps ??= new();
                var errors = Validate(def, dir);
                if (errors.Count > 0) { problems.Add(folder + ": " + string.Join(" ", errors)); continue; }
                if (packs.Any(p => p.Definition.Id == def.Id)) { problems.Add(folder + ": duplicate id ignored."); continue; }
                packs.Add(new IconPack(def, dir));
            }
            catch (Exception ex) { problems.Add(folder + ": " + ex.Message); }
        }
        return (packs, problems);
    }
}

namespace LinuXperience.Core.Themes;

/// <summary>Discovers themes (one folder per theme, each containing theme.json). Broken themes are skipped and reported, never thrown.</summary>
public sealed class ThemeRepository
{
    public const string ThemeFileName = "theme.json";
    public const int MaxThemeJsonBytes = 64 * 1024;

    public IReadOnlyList<LoadedTheme> Themes { get; }
    public IReadOnlyList<string> Problems { get; }

    private ThemeRepository(IReadOnlyList<LoadedTheme> themes, IReadOnlyList<string> problems)
    {
        Themes = themes;
        Problems = problems;
    }

    public LoadedTheme? Find(string? id) =>
        id is null ? null : Themes.FirstOrDefault(t => t.Definition.Id == id);

    public static ThemeRepository Load(string builtInDir, string userDir)
    {
        var themes = new List<LoadedTheme>();
        var problems = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        Scan(builtInDir, isBuiltIn: true, themes, problems, seen);
        Scan(userDir, isBuiltIn: false, themes, problems, seen);

        var ordered = themes
            .OrderBy(t => !t.IsBuiltIn)
            .ThenBy(t => t.Definition.Order)
            .ThenBy(t => t.Definition.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return new ThemeRepository(ordered, problems);
    }

    private static void Scan(string root, bool isBuiltIn, List<LoadedTheme> themes, List<string> problems, HashSet<string> seen)
    {
        if (!Directory.Exists(root)) return;
        IEnumerable<string> dirs;
        try { dirs = Directory.EnumerateDirectories(root).OrderBy(d => d, StringComparer.OrdinalIgnoreCase).ToList(); }
        catch (Exception ex) { problems.Add($"Cannot read '{root}': {ex.Message}"); return; }

        foreach (var dir in dirs)
        {
            var folder = Path.GetFileName(dir);
            if (folder.StartsWith('.')) continue; // temp/import folders
            var file = Path.Combine(dir, ThemeFileName);
            if (!File.Exists(file)) continue;
            try
            {
                if (new FileInfo(file).Length > MaxThemeJsonBytes) { problems.Add($"{folder}: theme.json is too large."); continue; }
                if (!ThemeSerializer.TryDeserialize(File.ReadAllText(file), out var def, out var err) || def is null)
                {
                    problems.Add($"{folder}: {err}");
                    continue;
                }
                var errors = ThemeValidator.Validate(def);
                if (errors.Count > 0) { problems.Add($"{folder}: {string.Join(" ", errors)}"); continue; }

                var loaded = new LoadedTheme(def, dir, isBuiltIn);
                if (loaded.WallpaperPath is { } wp)
                {
                    if (!File.Exists(wp)) { problems.Add($"{folder}: wallpaper file '{def.Wallpaper}' is missing."); continue; }
                    if (!ImageSniffer.FileLooksLikeImage(wp)) { problems.Add($"{folder}: wallpaper '{def.Wallpaper}' is not a valid image."); continue; }
                }
                if (!seen.Add(def.Id)) { problems.Add($"{folder}: duplicate theme id '{def.Id}' ignored."); continue; }
                themes.Add(loaded);
            }
            catch (Exception ex)
            {
                problems.Add($"{folder}: {ex.Message}");
            }
        }
    }
}

namespace LinuXperience.Core.Apps;

public static class StartMenuRoots
{
    /// <summary>All-users and per-user Start Menu "Programs" folders (empty strings on other OSes are skipped by the scanner).</summary>
    public static IReadOnlyList<string> Default() => new[]
    {
        Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
        Environment.GetFolderPath(Environment.SpecialFolder.Programs),
    };
}

public static class StartMenuScanner
{
    public const int MaxShortcuts = 3000;

    public static IReadOnlyList<ShortcutInfo> Scan(IEnumerable<string> roots)
    {
        var list = new List<ShortcutInfo>();
        foreach (var root in roots.Where(r => !string.IsNullOrWhiteSpace(r)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(root)) continue;
            try
            {
                var options = new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    IgnoreInaccessible = true,
                    MatchCasing = MatchCasing.CaseInsensitive,
                };
                foreach (var file in Directory.EnumerateFiles(root, "*.lnk", options))
                {
                    var rel = Path.GetRelativePath(root, file);
                    var dir = Path.GetDirectoryName(rel) ?? "";
                    var folder = dir.Length == 0 ? "" : dir.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
                    list.Add(new ShortcutInfo(Path.GetFileNameWithoutExtension(file), file, folder));
                    if (list.Count >= MaxShortcuts) return list;
                }
            }
            catch (Exception) { /* a locked folder must not break discovery */ }
        }
        return list;
    }
}

public static class AppCatalog
{
    private static readonly string[] NoiseWords = new[]
    {
        "uninstall", "readme", "read me", "release notes", "documentation", "user guide", "user manual", "eula",
        "license", "licence", "web site", "website", "online help", "help file", "changelog",
    }.Select(AppText.Normalize).ToArray();

    public static bool IsNoise(ShortcutInfo s)
    {
        if (AppText.Normalize(s.Folder) == "startup") return true;   // autostart entries are not apps
        var n = AppText.Normalize(s.Name);
        return n.Length == 0 || NoiseWords.Any(w => AppText.ContainsPhrase(n, w));
    }

    public static IReadOnlyList<AppEntry> Build(IEnumerable<ShortcutInfo> shortcuts, IShortcutResolver? resolver = null)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var apps = new List<AppEntry>();
        foreach (var s in shortcuts.OrderBy(x => x.ShortcutPath, StringComparer.OrdinalIgnoreCase))
        {
            if (IsNoise(s)) continue;
            string? target = null;
            if (resolver is not null)
            {
                try { target = resolver.ResolveTarget(s.ShortcutPath); } catch (Exception) { target = null; }
            }
            var key = AppText.Normalize(s.Name) + "|" + (target ?? "").ToLowerInvariant();
            if (!seen.Add(key)) continue;
            apps.Add(new AppEntry(AppText.IdFor(s.ShortcutPath), s.Name, s.ShortcutPath, target, s.Folder,
                Categorizer.Classify(s.Name, s.Folder, target)));
        }
        return apps.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ThenBy(a => a.ShortcutPath, StringComparer.OrdinalIgnoreCase).ToList();
    }
}

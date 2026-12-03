using System.Text.Json;
using System.Text.RegularExpressions;
using LinuXperience.Core.Themes;

namespace LinuXperience.Core.Cursors;

public static class CursorRoles
{
    /// <summary>Value names under HKCU\Control Panel\Cursors.</summary>
    public static readonly string[] All =
    {
        "Arrow", "Help", "AppStarting", "Wait", "Crosshair", "IBeam", "NWPen", "No",
        "SizeNS", "SizeWE", "SizeNWSE", "SizeNESW", "SizeAll", "UpArrow", "Hand",
    };
}

public sealed class CursorPackDefinition
{
    public int SchemaVersion { get; set; } = 1;
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Role (e.g. "Arrow") to a flat .cur/.ani file name inside the pack folder. Roles not listed keep the user's own cursor.</summary>
    public Dictionary<string, string> Cursors { get; set; } = new();
}

public sealed record LoadedCursorPack(CursorPackDefinition Definition, string Directory);

public static class CursorPackRepository
{
    public const string FileName = "pack.json";
    private static readonly Regex IdPattern = new("^[a-z0-9][a-z0-9-]{1,39}$", RegexOptions.Compiled);
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Real cursor file? .cur starts 00 00 02 00; .ani is a RIFF "ACON" file.</summary>
    public static bool LooksLikeCursor(ReadOnlySpan<byte> h) =>
        (h.Length >= 4 && h[0] == 0 && h[1] == 0 && h[2] == 2 && h[3] == 0) ||
        (h.Length >= 12 && h[0] == 'R' && h[1] == 'I' && h[2] == 'F' && h[3] == 'F' && h[8] == 'A' && h[9] == 'C' && h[10] == 'O' && h[11] == 'N');

    public static IReadOnlyList<string> Validate(CursorPackDefinition d, string? directory = null)
    {
        var e = new List<string>();
        if (d.SchemaVersion != 1) e.Add("Unsupported schemaVersion.");
        if (!IdPattern.IsMatch(d.Id ?? "")) e.Add("id must be 2-40 characters: a-z, 0-9 and '-'.");
        if (string.IsNullOrWhiteSpace(d.Name)) e.Add("name is required.");
        if (d.Cursors is null || d.Cursors.Count == 0) { e.Add("cursors must list at least one role."); return e; }
        foreach (var (role, file) in d.Cursors)
        {
            if (!CursorRoles.All.Contains(role)) { e.Add($"unknown cursor role '{role}'."); continue; }
            var ext = Path.GetExtension(file ?? "").ToLowerInvariant();
            if (!ThemeValidator.IsSafeFileName(file ?? "") || (ext != ".cur" && ext != ".ani")) { e.Add($"{role}: '{file}' must be a plain .cur or .ani file name."); continue; }
            if (directory is not null)
            {
                var path = Path.Combine(directory, file!);
                if (!File.Exists(path)) { e.Add($"{role}: file '{file}' is missing."); continue; }
                try
                {
                    using var fs = File.OpenRead(path);
                    var head = new byte[12];
                    var n = fs.Read(head, 0, head.Length);
                    if (!LooksLikeCursor(head.AsSpan(0, n))) e.Add($"{role}: '{file}' is not a valid cursor file.");
                }
                catch (IOException) { e.Add($"{role}: '{file}' cannot be read."); }
            }
        }
        return e;
    }

    public static (IReadOnlyList<LoadedCursorPack> Packs, IReadOnlyList<string> Problems) Load(string root)
    {
        var packs = new List<LoadedCursorPack>();
        var problems = new List<string>();
        if (!Directory.Exists(root)) return (packs, problems);
        foreach (var dir in Directory.EnumerateDirectories(root).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            var file = Path.Combine(dir, FileName);
            var folder = Path.GetFileName(dir);
            if (!File.Exists(file)) continue;
            try
            {
                if (new FileInfo(file).Length > 64 * 1024) { problems.Add(folder + ": pack.json is too large."); continue; }
                var def = JsonSerializer.Deserialize<CursorPackDefinition>(File.ReadAllText(file), Json);
                if (def is null) { problems.Add(folder + ": pack.json is empty."); continue; }
                var errors = Validate(def, dir);
                if (errors.Count > 0) { problems.Add(folder + ": " + string.Join(" ", errors)); continue; }
                if (packs.Any(p => p.Definition.Id == def.Id)) { problems.Add(folder + ": duplicate id ignored."); continue; }
                packs.Add(new LoadedCursorPack(def, dir));
            }
            catch (Exception ex) { problems.Add(folder + ": " + ex.Message); }
        }
        return (packs, problems);
    }
}

public static class CursorPackStager
{
    /// <summary>
    /// Copies the pack to a stable per-user folder and returns role to absolute path. Windows stores these paths, so they must
    /// not depend on the install folder: uninstalling can then never leave Windows pointing at a missing cursor.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Stage(LoadedCursorPack pack, string stagingRoot)
    {
        var dest = Path.Combine(stagingRoot, pack.Definition.Id);
        Directory.CreateDirectory(dest);
        var result = new Dictionary<string, string>();
        foreach (var (role, file) in pack.Definition.Cursors)
        {
            var target = Path.Combine(dest, file);
            File.Copy(Path.Combine(pack.Directory, file), target, overwrite: true);
            result[role] = target;
        }
        return result;
    }
}

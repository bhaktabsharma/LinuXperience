using System.Text.RegularExpressions;

namespace LinuXperience.Core.Themes;

public static class ThemeValidator
{
    private static readonly Regex IdPattern = new("^[a-z0-9][a-z0-9-]{1,39}$", RegexOptions.Compiled);
    private static readonly Regex AccentPattern = new("^#[0-9A-Fa-f]{6}$", RegexOptions.Compiled);
    private static readonly string[] DockPositions = { "top", "bottom", "left", "right" };

    public static IReadOnlyList<string> Validate(ThemeDefinition t)
    {
        var e = new List<string>();
        if (t.SchemaVersion != 1) e.Add($"Unsupported schemaVersion {t.SchemaVersion} (expected 1).");
        if (!IdPattern.IsMatch(t.Id ?? "")) e.Add("id must be 2-40 characters: lowercase letters, digits and '-'.");
        if (string.IsNullOrWhiteSpace(t.Name) || t.Name.Length > 60) e.Add("name is required (max 60 characters).");
        if ((t.Description ?? "").Length > 200) e.Add("description is too long (max 200 characters).");
        if (!string.Equals(t.Mode, "dark", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(t.Mode, "light", StringComparison.OrdinalIgnoreCase))
            e.Add("mode must be 'dark' or 'light'.");
        if (!AccentPattern.IsMatch(t.Accent ?? "")) e.Add("accent must look like #RRGGBB.");
        if (!string.IsNullOrEmpty(t.Wallpaper))
        {
            if (!IsSafeFileName(t.Wallpaper)) e.Add("wallpaper must be a plain file name inside the theme folder.");
            else if (!ImageSniffer.HasAllowedExtension(t.Wallpaper)) e.Add("wallpaper must be .jpg, .jpeg, .png or .bmp.");
        }
        if (!DockPositions.Contains(t.Dock.Position)) e.Add("dock.position must be top, bottom, left or right.");
        foreach (var (field, value) in new[] { ("iconPack", t.IconPack), ("cursorPack", t.CursorPack) })
            if (!string.IsNullOrEmpty(value) && !IdPattern.IsMatch(value)) e.Add($"{field} must be empty or a pack id (a-z, 0-9, '-').");
        if (t.Dock.Style != "centered" && t.Dock.Style != "taskbar") e.Add("dock.style must be centered or taskbar.");
        if (t.Dock.IconSize is < 16 or > 128) e.Add("dock.iconSize must be between 16 and 128.");
        if (double.IsNaN(t.Dock.Opacity) || t.Dock.Opacity is < 0 or > 1) e.Add("dock.opacity must be between 0 and 1.");
        if (double.IsNaN(t.Typography.UiSize) || t.Typography.UiSize is < 8 or > 32) e.Add("typography.uiSize must be between 8 and 32.");
        return e;
    }

    /// <summary>A flat file name: no directories, no drive letters, no UNC paths, no traversal.</summary>
    public static bool IsSafeFileName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 100) return false;
        if (name == "." || name == ".." || name.Contains("..")) return false;
        foreach (var c in name)
        {
            if (c == '/' || c == '\\' || c == ':' || c == '\0' || c == '*' || c == '?' || c == '"' || c == '<' || c == '>' || c == '|' || char.IsControl(c))
                return false;
        }
        return true;
    }
}

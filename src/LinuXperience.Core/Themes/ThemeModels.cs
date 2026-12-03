using System.Text.Json.Serialization;

namespace LinuXperience.Core.Themes;

public enum WallpaperFit { Fill, Fit, Stretch, Center, Tile, Span }

public static class WallpaperFitExtensions
{
    /// <summary>Values for HKCU\Control Panel\Desktop: (WallpaperStyle, TileWallpaper).</summary>
    public static (string Style, string Tile) ToRegistryValues(this WallpaperFit fit) => fit switch
    {
        WallpaperFit.Fill => ("10", "0"),
        WallpaperFit.Fit => ("6", "0"),
        WallpaperFit.Stretch => ("2", "0"),
        WallpaperFit.Center => ("0", "0"),
        WallpaperFit.Tile => ("0", "1"),
        WallpaperFit.Span => ("22", "0"),
        _ => ("10", "0"),
    };
}

public sealed class DockSpec
{
    public string Position { get; set; } = "bottom";   // top | bottom | left | right
    public int IconSize { get; set; } = 48;            // 16..128
    public double Opacity { get; set; } = 0.9;         // 0..1
    public bool AutoHide { get; set; }
    public string Style { get; set; } = "centered";   // centered (dock) | taskbar (items start at the edge)
}

public sealed class TypographySpec
{
    public string UiFont { get; set; } = "Segoe UI";
    public string MonoFont { get; set; } = "Cascadia Mono";
    public double UiSize { get; set; } = 14;           // 8..32
}

/// <summary>
/// Theme file schema (theme.json). Phase 2 applies: mode, accent, wallpaper, wallpaperFit.
/// Other sections are stored and validated now, and applied by later phases (dock = Phase 3, packs = Phase 4).
/// </summary>
public sealed class ThemeDefinition
{
    public int SchemaVersion { get; set; } = 1;
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Author { get; set; } = "";
    public int Order { get; set; } = 1000;
    public string Mode { get; set; } = "dark";         // dark | light
    public string Accent { get; set; } = "#3584E4";    // #RRGGBB
    public string Wallpaper { get; set; } = "";        // file name inside the theme folder
    public WallpaperFit WallpaperFit { get; set; } = WallpaperFit.Fill;
    public string IconPack { get; set; } = "";         // reserved (Phase 4)
    public string CursorPack { get; set; } = "";       // reserved (Phase 4)
    public DockSpec Dock { get; set; } = new();
    public TypographySpec Typography { get; set; } = new();

    [JsonIgnore] public bool IsDark => string.Equals(Mode, "dark", StringComparison.OrdinalIgnoreCase);
}

/// <summary>A theme that passed validation, together with where it lives on disk.</summary>
public sealed record LoadedTheme(ThemeDefinition Definition, string Directory, bool IsBuiltIn)
{
    public string? WallpaperPath =>
        string.IsNullOrEmpty(Definition.Wallpaper) ? null : Path.Combine(Directory, Definition.Wallpaper);
}

using LinuXperience.Core.Themes;

namespace LinuXperience.Core.Dock;

/// <summary>User choices for the dock. A null value means "follow the theme".</summary>
public sealed class DockPrefs
{
    public bool Enabled { get; set; }
    public string? Position { get; set; }
    public int? IconSize { get; set; }
    public bool? AutoHide { get; set; }
    public string? Style { get; set; }
    /// <summary>null = never configured: the first run seeds sensible pins. An empty list means "pin nothing".</summary>
    public List<string>? Pinned { get; set; }
}

public sealed record EffectiveDock(DockEdge Edge, int IconSize, bool AutoHide, bool Centered);

public static class DockSettingsResolver
{
    public static EffectiveDock Resolve(ThemeDefinition? theme, DockPrefs prefs)
    {
        var td = theme?.Dock;
        DockEdge edge;
        if (!DockGeometry.TryParseEdge(prefs.Position, out edge) && !DockGeometry.TryParseEdge(td?.Position, out edge)) edge = DockEdge.Bottom;
        var size = Math.Clamp(prefs.IconSize ?? td?.IconSize ?? 48, 16, 128);
        var autoHide = prefs.AutoHide ?? td?.AutoHide ?? false;
        var style = prefs.Style ?? td?.Style ?? "centered";
        return new EffectiveDock(edge, size, autoHide, style != "taskbar");
    }
}

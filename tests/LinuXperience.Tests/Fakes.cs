using LinuXperience.Core.Backup;
using LinuXperience.Core.Engine;
using LinuXperience.Core.Themes;

namespace LinuXperience.Tests;

public sealed class FakeWindows : IWindowsSettings
{
    public WindowsSnapshot State = new()
    {
        WallpaperPath = @"C:\Users\me\orig.jpg",
        WallpaperStyle = "10",
        TileWallpaper = "0",
        AppsUseLightTheme = 1,
        SystemUsesLightTheme = 1,
        DwmAccentColor = null,
        DwmColorPrevalence = null,
    };
    public Dictionary<string, string?> Cursors = new() { ["Arrow"] = @"%SystemRoot%\cursors\aero_arrow.cur", ["Hand"] = null };
    public bool FailApply, FailRestore, PolicyBlocksTheme;
    public int ApplyCalls, RestoreCalls;

    public static WindowsSnapshot Clone(WindowsSnapshot s) => new()
    {
        SchemaVersion = s.SchemaVersion,
        CapturedAtUtc = s.CapturedAtUtc,
        WallpaperPath = s.WallpaperPath,
        WallpaperStyle = s.WallpaperStyle,
        TileWallpaper = s.TileWallpaper,
        AppsUseLightTheme = s.AppsUseLightTheme,
        SystemUsesLightTheme = s.SystemUsesLightTheme,
        DwmAccentColor = s.DwmAccentColor,
        DwmColorPrevalence = s.DwmColorPrevalence,
        CursorValues = s.CursorValues is null ? null : new Dictionary<string, string?>(s.CursorValues),
    };

    public static bool Same(WindowsSnapshot a, WindowsSnapshot b) =>
        a.WallpaperPath == b.WallpaperPath && a.WallpaperStyle == b.WallpaperStyle && a.TileWallpaper == b.TileWallpaper &&
        a.AppsUseLightTheme == b.AppsUseLightTheme && a.SystemUsesLightTheme == b.SystemUsesLightTheme &&
        a.DwmAccentColor == b.DwmAccentColor && a.DwmColorPrevalence == b.DwmColorPrevalence &&
        (a.CursorValues is null || b.CursorValues is null || (a.CursorValues.Count == b.CursorValues.Count && a.CursorValues.All(kv => b.CursorValues.TryGetValue(kv.Key, out var v) && v == kv.Value)));   // cursors compared only when both sides carry them

    public WindowsSnapshot Capture() { var c = Clone(State); c.CursorValues = new Dictionary<string, string?>(Cursors); return c; }

    public void Apply(AppearanceRequest r)
    {
        ApplyCalls++;
        State.WallpaperPath = r.WallpaperPath ?? State.WallpaperPath;   // partial change happens BEFORE the failure
        var (style, tile) = r.WallpaperFit.ToRegistryValues();
        State.WallpaperStyle = style; State.TileWallpaper = tile;
        if (FailApply) throw new IOException("apply boom");
        if (!PolicyBlocksTheme) State.AppsUseLightTheme = State.SystemUsesLightTheme = r.DarkMode ? 0 : 1;
        State.DwmAccentColor = ColorUtil.HexToAbgr(r.AccentHex);
        State.DwmColorPrevalence = 1;
        if (r.Cursors is not null) foreach (var (role, path) in r.Cursors) Cursors[role] = path;
    }

    public void Restore(WindowsSnapshot s)
    {
        RestoreCalls++;
        if (FailRestore) throw new AggregateException(new IOException("restore boom"));
        State = Clone(s);
        State.CursorValues = null;
        if (s.CursorValues is not null) Cursors = new Dictionary<string, string?>(s.CursorValues);   // null map = old backup: leave cursors alone
    }

    public static LoadedTheme Theme(string id, bool dark, string accent, string wallpaper = "w.jpg") =>
        new(new ThemeDefinition { Id = id, Name = id, Mode = dark ? "dark" : "light", Accent = accent, Wallpaper = wallpaper },
            Path.Combine(Path.GetTempPath(), "fake-theme-" + id), IsBuiltIn: true);
}

using System.Runtime.Versioning;
using LinuXperience.Core;
using LinuXperience.Core.Backup;
using LinuXperience.Core.Cursors;
using LinuXperience.Core.Engine;
using LinuXperience.Core.Themes;
using Microsoft.Win32;

namespace LinuXperience.Platform.Windows;

/// <summary>
/// Per-user (HKCU) appearance changes through documented Win32 APIs and the well-known personalization keys.
/// No administrator rights, no system files, no services. Every value written here is captured by <see cref="Capture"/> first.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsSettingsService : IWindowsSettings
{
    private const string DesktopKey = @"Control Panel\Desktop";
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string DwmKey = @"Software\Microsoft\Windows\DWM";
    private const string CursorKey = @"Control Panel\Cursors";

    public WindowsSnapshot Capture() => new()
    {
        CapturedAtUtc = DateTimeOffset.UtcNow,
        WallpaperPath = NativeMethods.GetWallpaper(),
        WallpaperStyle = ReadString(DesktopKey, "WallpaperStyle"),
        TileWallpaper = ReadString(DesktopKey, "TileWallpaper"),
        AppsUseLightTheme = ReadDword(PersonalizeKey, "AppsUseLightTheme"),
        SystemUsesLightTheme = ReadDword(PersonalizeKey, "SystemUsesLightTheme"),
        DwmAccentColor = ReadDword(DwmKey, "AccentColor"),
        DwmColorPrevalence = ReadDword(DwmKey, "ColorPrevalence"),
        CursorValues = CursorRoles.All.ToDictionary(role => role, role => ReadRawString(CursorKey, role)),
    };

    public void Apply(AppearanceRequest request)
    {
        if (request.WallpaperPath is { Length: > 0 } wallpaper)
        {
            if (!File.Exists(wallpaper)) throw new FileNotFoundException("Theme wallpaper not found.", wallpaper);
            var (style, tile) = request.WallpaperFit.ToRegistryValues();
            WriteString(DesktopKey, "WallpaperStyle", style);   // style first: Windows reads it when the wallpaper is set
            WriteString(DesktopKey, "TileWallpaper", tile);
            NativeMethods.SetWallpaper(wallpaper);
        }

        var light = request.DarkMode ? 0 : 1;
        WriteDword(PersonalizeKey, "AppsUseLightTheme", light);
        WriteDword(PersonalizeKey, "SystemUsesLightTheme", light);

        // Title-bar accent colour (best effort; the taskbar/Start accent is not touched).
        WriteDword(DwmKey, "AccentColor", ColorUtil.HexToAbgr(request.AccentHex));
        WriteDword(DwmKey, "ColorPrevalence", 1);

        if (request.Cursors is { Count: > 0 })
        {
            foreach (var (role, path) in request.Cursors)
            {
                if (!CursorRoles.All.Contains(role)) continue;
                if (!File.Exists(path)) throw new FileNotFoundException("Cursor file not found.", path);
                WriteCursorValue(role, path);
            }
            NativeMethods.ReloadCursors();
        }

        NativeMethods.BroadcastSettingChange();
    }

    public void Restore(WindowsSnapshot s)
    {
        var errors = new List<Exception>();
        void Try(Action a)
        {
            try { a(); } catch (Exception ex) { errors.Add(ex); }
        }

        Try(() => RestoreString(DesktopKey, "WallpaperStyle", s.WallpaperStyle));
        Try(() => RestoreString(DesktopKey, "TileWallpaper", s.TileWallpaper));
        Try(() => NativeMethods.SetWallpaper(s.WallpaperPath ?? ""));
        Try(() => RestoreDword(PersonalizeKey, "AppsUseLightTheme", s.AppsUseLightTheme));
        Try(() => RestoreDword(PersonalizeKey, "SystemUsesLightTheme", s.SystemUsesLightTheme));
        Try(() => RestoreDword(DwmKey, "AccentColor", s.DwmAccentColor));
        Try(() => RestoreDword(DwmKey, "ColorPrevalence", s.DwmColorPrevalence));
        if (s.CursorValues is { } cursors)   // older backups have no cursor data: leave the cursors alone
        {
            Try(() =>
            {
                foreach (var (role, value) in cursors)
                {
                    if (!CursorRoles.All.Contains(role)) continue;
                    if (value is null) DeleteValue(CursorKey, role); else WriteCursorValue(role, value);
                }
                NativeMethods.ReloadCursors();
            });
        }
        Try(NativeMethods.BroadcastSettingChange);

        if (errors.Count > 0)
            throw new AggregateException("Some Windows settings could not be restored.", errors);
    }

    // ---- registry helpers (HKCU only) ----

    private static string? ReadString(string subKey, string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(subKey);
        return key?.GetValue(name) as string;
    }

    /// <summary>Raw value without expanding %SystemRoot% etc., so a restore writes back exactly what was there.</summary>
    private static string? ReadRawString(string subKey, string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(subKey);
        return key?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
    }

    private static void WriteCursorValue(string role, string value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(CursorKey, writable: true)
            ?? throw new InvalidOperationException($"Cannot open HKCU\\{CursorKey}.");
        key.SetValue(role, value, value.Contains('%') ? RegistryValueKind.ExpandString : RegistryValueKind.String);
    }

    private static int? ReadDword(string subKey, string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(subKey);
        return key?.GetValue(name) is int i ? i : null;
    }

    private static void WriteString(string subKey, string name, string value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(subKey, writable: true)
            ?? throw new InvalidOperationException($"Cannot open HKCU\\{subKey}.");
        key.SetValue(name, value, RegistryValueKind.String);
    }

    private static void WriteDword(string subKey, string name, int value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(subKey, writable: true)
            ?? throw new InvalidOperationException($"Cannot open HKCU\\{subKey}.");
        key.SetValue(name, value, RegistryValueKind.DWord);
    }

    private static void DeleteValue(string subKey, string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(subKey, writable: true);
        key?.DeleteValue(name, throwOnMissingValue: false);
    }

    private static void RestoreString(string subKey, string name, string? original)
    {
        if (original is null) DeleteValue(subKey, name); else WriteString(subKey, name, original);
    }

    private static void RestoreDword(string subKey, string name, int? original)
    {
        if (original is null) DeleteValue(subKey, name); else WriteDword(subKey, name, original.Value);
    }
}

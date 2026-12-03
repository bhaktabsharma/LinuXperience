namespace LinuXperience.Core.Backup;

/// <summary>
/// Exact copy of every Windows setting LinuXperience may touch. A null value means "the value did not exist",
/// so restoring deletes it instead of inventing a default.
/// </summary>
public sealed class WindowsSnapshot
{
    public int SchemaVersion { get; set; } = 1;
    public DateTimeOffset CapturedAtUtc { get; set; }

    public string? WallpaperPath { get; set; }          // SPI_GETDESKWALLPAPER ("" = solid colour)
    public string? WallpaperStyle { get; set; }         // HKCU\Control Panel\Desktop
    public string? TileWallpaper { get; set; }          // HKCU\Control Panel\Desktop
    public int? AppsUseLightTheme { get; set; }         // HKCU\...\Themes\Personalize
    public int? SystemUsesLightTheme { get; set; }      // HKCU\...\Themes\Personalize
    public int? DwmAccentColor { get; set; }            // HKCU\Software\Microsoft\Windows\DWM
    public int? DwmColorPrevalence { get; set; }        // HKCU\Software\Microsoft\Windows\DWM
    /// <summary>HKCU\Control Panel\Cursors, raw (unexpanded) value per role; null entry = value did not exist. null map = backup made before cursor support (cursors are then left alone on restore).</summary>
    public Dictionary<string, string?>? CursorValues { get; set; }
}

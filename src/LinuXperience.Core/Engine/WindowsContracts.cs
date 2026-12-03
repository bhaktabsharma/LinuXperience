using LinuXperience.Core.Backup;
using LinuXperience.Core.Themes;

namespace LinuXperience.Core.Engine;

/// <summary>What the engine asks Windows to change. Everything here is per-user (HKCU); nothing needs administrator rights.</summary>
/// <param name="Cursors">Role to absolute .cur/.ani path (null = leave the user's cursors alone).</param>
public sealed record AppearanceRequest(string? WallpaperPath, WallpaperFit WallpaperFit, bool DarkMode, string AccentHex,
    IReadOnlyDictionary<string, string>? Cursors = null);

/// <summary>Boundary between portable logic and the Windows APIs (implemented in LinuXperience.Platform.Windows, faked in tests).</summary>
public interface IWindowsSettings
{
    WindowsSnapshot Capture();
    void Apply(AppearanceRequest request);
    /// <summary>Must attempt every item even if one fails, then throw (AggregateException) if anything failed.</summary>
    void Restore(WindowsSnapshot snapshot);
}

public static class ColorUtil
{
    /// <summary>"#RRGGBB" to the DWM AccentColor DWORD layout 0xAABBGGRR (alpha forced to 0xFF).</summary>
    public static int HexToAbgr(string hex)
    {
        var r = Convert.ToInt32(hex.Substring(1, 2), 16);
        var g = Convert.ToInt32(hex.Substring(3, 2), 16);
        var b = Convert.ToInt32(hex.Substring(5, 2), 16);
        return unchecked((int)(0xFF000000u | ((uint)b << 16) | ((uint)g << 8) | (uint)r));
    }
}

using System.Windows.Media;
using System.Windows.Media.Imaging;
using LinuXperience.Core.Themes;

namespace LinuXperience.Shell;

/// <summary>Row in the theme list. The thumbnail is decoded at 192 px wide (about 60 KB), not at full wallpaper size.</summary>
public sealed class ThemeListItem
{
    public LoadedTheme Theme { get; }
    public string Name => Theme.Definition.Name;
    public string Subtitle { get; }
    public string ModeLabel => Theme.Definition.IsDark ? "Dark" : "Light";
    public Brush AccentBrush { get; }
    public ImageSource? Thumbnail { get; }

    public ThemeListItem(LoadedTheme theme)
    {
        Theme = theme;
        var description = theme.Definition.Description;
        Subtitle = theme.IsBuiltIn ? description : (string.IsNullOrWhiteSpace(description) ? "Imported theme" : description + " (imported)");
        AccentBrush = MakeBrush(theme.Definition.Accent);
        Thumbnail = LoadThumbnail(theme.WallpaperPath);
    }

    private static Brush MakeBrush(string hex)
    {
        Color color;
        try { color = (Color)ColorConverter.ConvertFromString(hex); }
        catch { color = Colors.Gray; }
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static ImageSource? LoadThumbnail(string? path)
    {
        if (path is null) return null;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;   // reads the file once and releases the handle
            bmp.DecodePixelWidth = 192;
            bmp.UriSource = new Uri(path, UriKind.Absolute);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }
}

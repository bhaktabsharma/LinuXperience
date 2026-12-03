using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LinuXperience.Core.Apps;
using LinuXperience.Core.Icons;
using LinuXperience.Platform.Windows;

namespace LinuXperience.Shell;

/// <summary>Small icon cache (at most 160 entries). Icons come from Windows itself unless an icon pack is chosen.</summary>
public sealed class IconCache
{
    private const int MaxEntries = 160;
    private readonly Dictionary<string, ImageSource?> _cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Optional icon pack for apps (dock and launcher only; Windows' own icons are never changed).</summary>
    public IconPack? Pack { get; set; }

    /// <summary>Which image to show for an app: the pack's icon if there is one, otherwise the shortcut's own icon.</summary>
    public string PathFor(AppEntry app) => Pack?.Resolve(app) ?? app.ShortcutPath;

    public ImageSource? Get(string? path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        if (_cache.TryGetValue(path, out var hit)) return hit;
        TrimIfFull();
        var source = path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? LoadPng(path) : LoadShellIcon(ShellIcons.GetIconHandle(path));
        _cache[path] = source;
        return source;
    }

    /// <summary>Generic icon for a file type or folder.</summary>
    public ImageSource? GetGeneric(string extension, bool directory)
    {
        var key = "generic:" + (directory ? "<dir>" : extension.ToLowerInvariant());
        if (_cache.TryGetValue(key, out var hit)) return hit;
        TrimIfFull();
        var source = LoadShellIcon(ShellIcons.GetGenericIconHandle(extension, directory));
        _cache[key] = source;
        return source;
    }

    public void Clear() => _cache.Clear();

    private void TrimIfFull()
    {
        if (_cache.Count >= MaxEntries) _cache.Clear();
    }

    private static ImageSource? LoadShellIcon(IntPtr handle)
    {
        if (handle == IntPtr.Zero) return null;
        try
        {
            var bmp = Imaging.CreateBitmapSourceFromHIcon(handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            bmp.Freeze();
            return bmp;
        }
        catch (Exception) { return null; }
        finally { ShellIcons.Destroy(handle); }
    }

    private static ImageSource? LoadPng(string path)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;   // read once, release the file
            bmp.DecodePixelWidth = 128;                   // never keep a huge bitmap in memory
            bmp.UriSource = new Uri(path, UriKind.Absolute);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch (Exception) { return null; }
    }
}

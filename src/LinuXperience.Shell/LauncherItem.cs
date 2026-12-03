using System.Windows.Media;
using LinuXperience.Core.Apps;

namespace LinuXperience.Shell;

/// <summary>Row in the launcher. The icon is loaded only when the row is first drawn (the list is virtualized).</summary>
public sealed class LauncherItem
{
    private readonly IconCache _icons;
    private ImageSource? _icon;
    private bool _iconLoaded;

    public AppEntry App { get; }
    public string Name => App.Name;
    public string CategoryLabel => App.Category.Label();
    public string Star { get; }

    public LauncherItem(AppEntry app, IconCache icons, bool isFavorite)
    {
        App = app;
        _icons = icons;
        Star = isFavorite ? "★" : "";
    }

    public ImageSource? Icon
    {
        get
        {
            if (!_iconLoaded) { _icon = _icons.Get(_icons.PathFor(App)); _iconLoaded = true; }
            return _icon;
        }
    }
}

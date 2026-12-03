using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using LinuXperience.Core.Dock;
using LinuXperience.Core.Performance;
using LinuXperience.Core.Power;

namespace LinuXperience.Shell;

/// <summary>
/// The dock strip. It only draws and reports clicks; what the items are and what clicking does lives in
/// <see cref="DockModel"/> and <see cref="DesktopController"/>.
/// </summary>
public partial class DockWindow : Window
{
    private readonly IconCache _icons;
    private IReadOnlyList<DockItem> _items = Array.Empty<DockItem>();
    private string _signature = "";
    private DockEdge _edge = DockEdge.Bottom;
    private int _iconSize = 48;
    private bool _centered = true;
    private bool _hoverEffects = true;
    private Brush _foreground = Brushes.White;
    private Brush _muted = Brushes.Gray;
    private Brush _accent = Brushes.DodgerBlue;
    private Brush _activeTint = Brushes.Transparent;

    public event Action<DockItem>? ItemClicked;
    public event Action<DockItem>? PinToggleRequested;
    public event Action<string>? PositionRequested;
    public event Action? SettingsRequested;
    public event Action? FilesRequested;
    public event Action? HideRequested;
    public event Action? PointerEntered;
    public event Action? PointerLeft;
    public event Action<bool>? MenuStateChanged;

    public DockWindow(IconCache icons)
    {
        InitializeComponent();
        _icons = icons;
        ContextMenu = BuildMenu(null);
        ApplyTheme(true, "#3584E4");
    }

    // ---------- configuration ----------

    public void SetLayout(DockEdge edge, int iconSize, bool centered)
    {
        _edge = edge;
        _iconSize = iconSize;
        _centered = centered;
        var horizontal = DockGeometry.IsHorizontal(edge);

        DockPanel.SetDock(ClusterPanel, horizontal ? System.Windows.Controls.Dock.Right : System.Windows.Controls.Dock.Bottom);
        ClusterPanel.Orientation = horizontal ? Orientation.Horizontal : Orientation.Vertical;
        ClusterPanel.Margin = horizontal ? new Thickness(12, 0, 12, 0) : new Thickness(0, 12, 0, 12);
        BatteryText.Margin = horizontal ? new Thickness(0, 0, 14, 0) : new Thickness(0, 0, 0, 6);
        ItemsHost.Orientation = horizontal ? Orientation.Horizontal : Orientation.Vertical;
        if (horizontal)
        {
            ItemsHost.HorizontalAlignment = centered ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            ItemsHost.VerticalAlignment = VerticalAlignment.Center;
        }
        else
        {
            ItemsHost.HorizontalAlignment = HorizontalAlignment.Center;
            ItemsHost.VerticalAlignment = centered ? VerticalAlignment.Center : VerticalAlignment.Top;
        }
        _signature = "";
        Rebuild();
    }

    public void ApplyTheme(bool dark, string accentHex)
    {
        Background = Frozen(dark ? Color.FromRgb(0x14, 0x17, 0x1D) : Color.FromRgb(0xF1, 0xF3, 0xF6));
        _foreground = Frozen(dark ? Color.FromRgb(0xE8, 0xEA, 0xEE) : Color.FromRgb(0x1B, 0x1F, 0x27));
        _muted = Frozen(dark ? Color.FromRgb(0x8D, 0x96, 0xA5) : Color.FromRgb(0x5B, 0x64, 0x73));
        Color accent;
        try { accent = (Color)ColorConverter.ConvertFromString(accentHex); }
        catch (Exception) { accent = Color.FromRgb(0x35, 0x84, 0xE4); }
        _accent = Frozen(accent);
        _activeTint = Frozen(Color.FromArgb(0x40, accent.R, accent.G, accent.B));
        ClockText.Foreground = _foreground;
        BatteryText.Foreground = _muted;
        _signature = "";
        Rebuild();
    }

    /// <summary>Consumes the power engine's decision: hover scaling is only used when the current profile allows it.</summary>
    public void ApplyEffects(ModeProfile effects) => _hoverEffects = effects.HoverEffects;

    public void SetClock(DateTime now)
    {
        ClockText.Text = now.ToString("t");
        ClockText.ToolTip = now.ToString("D");
    }

    public void SetBattery(PowerSnapshot snapshot)
    {
        if (!snapshot.Known || !snapshot.HasBattery || snapshot.BatteryPercent is not int pct)
        {
            BatteryText.Visibility = Visibility.Collapsed;
            return;
        }
        BatteryText.Visibility = Visibility.Visible;
        BatteryText.Text = pct + "%";
        BatteryText.ToolTip = snapshot.OnBattery ? "On battery" : snapshot.Charging ? "Charging" : "Plugged in";
    }

    public void SetItems(IReadOnlyList<DockItem> items)
    {
        _items = items;
        var signature = string.Join("\n", items.Select(i => i.Signature));
        if (signature == _signature) return;   // nothing visible changed: keep the existing buttons (and any open menu)
        _signature = signature;
        Rebuild();
    }

    // ---------- drawing ----------

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private void Rebuild()
    {
        ItemsHost.Children.Clear();
        var style = (Style)FindResource("DockButton");
        foreach (var item in _items)
        {
            var button = new Button
            {
                Style = style,
                Tag = item.Key,
                ToolTip = item.Name,
                Content = BuildContent(item),
                Background = item.IsActive ? _activeTint : Brushes.Transparent,
                ContextMenu = BuildMenu(item),
            };
            AutomationProperties.SetName(button, item.Name);
            button.Click += OnItemClick;
            button.MouseEnter += OnButtonEnter;
            button.MouseLeave += OnButtonLeave;
            ItemsHost.Children.Add(button);
        }
    }

    private UIElement BuildContent(DockItem item)
    {
        if (item.Kind == DockItemKind.Launcher) return BuildLauncherGlyph();

        var grid = new Grid();
        var source = _icons.Get(item.IconPath);
        FrameworkElement visual;
        if (source is not null)
        {
            var image = new Image { Width = _iconSize, Height = _iconSize, Source = source, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            visual = image;
        }
        else
        {
            visual = new Border
            {
                Width = _iconSize, Height = _iconSize, CornerRadius = new CornerRadius(8),
                Background = _activeTint,
                Child = new TextBlock
                {
                    Text = item.Name.Length > 0 ? item.Name.Substring(0, 1).ToUpperInvariant() : "?",
                    Foreground = _foreground, FontSize = _iconSize * 0.45, FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            };
        }
        visual.Margin = _edge switch
        {
            DockEdge.Bottom => new Thickness(0, 0, 0, 7),
            DockEdge.Top => new Thickness(0, 7, 0, 0),
            DockEdge.Left => new Thickness(7, 0, 0, 0),
            _ => new Thickness(0, 0, 7, 0),
        };
        grid.Children.Add(visual);

        if (item.IsRunning)
        {
            var dot = new Ellipse { Width = 5, Height = 5, Fill = item.IsActive ? _accent : _foreground, Opacity = 0.9 };
            switch (_edge)
            {
                case DockEdge.Bottom: dot.HorizontalAlignment = HorizontalAlignment.Center; dot.VerticalAlignment = VerticalAlignment.Bottom; break;
                case DockEdge.Top: dot.HorizontalAlignment = HorizontalAlignment.Center; dot.VerticalAlignment = VerticalAlignment.Top; break;
                case DockEdge.Left: dot.HorizontalAlignment = HorizontalAlignment.Left; dot.VerticalAlignment = VerticalAlignment.Center; break;
                default: dot.HorizontalAlignment = HorizontalAlignment.Right; dot.VerticalAlignment = VerticalAlignment.Center; break;
            }
            grid.Children.Add(dot);
        }
        return grid;
    }

    private UIElement BuildLauncherGlyph()
    {
        var size = Math.Max(24, _iconSize * 0.62);
        var dots = new UniformGrid { Rows = 3, Columns = 3, Width = size, Height = size };
        for (var i = 0; i < 9; i++)
            dots.Children.Add(new Ellipse { Width = size / 5.0, Height = size / 5.0, Fill = _foreground, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        var box = new Grid { Width = _iconSize, Height = _iconSize };
        box.Children.Add(dots);
        return box;
    }

    private ContextMenu BuildMenu(DockItem? item)
    {
        var menu = new ContextMenu();
        if (item is { Kind: not DockItemKind.Launcher, AppId: not null })
        {
            var pin = new MenuItem { Header = item.IsPinned ? "Unpin from dock" : "Pin to dock" };
            pin.Click += (_, _) => PinToggleRequested?.Invoke(item);
            menu.Items.Add(pin);
            menu.Items.Add(new Separator());
        }
        var move = new MenuItem { Header = "Move dock" };
        foreach (var name in new[] { "Top", "Bottom", "Left", "Right" })
        {
            var edge = name.ToLowerInvariant();
            var entry = new MenuItem { Header = name };
            entry.Click += (_, _) => PositionRequested?.Invoke(edge);
            move.Items.Add(entry);
        }
        menu.Items.Add(move);
        var files = new MenuItem { Header = "Files" };
        files.Click += (_, _) => FilesRequested?.Invoke();
        menu.Items.Add(files);
        var settings = new MenuItem { Header = "LinuXperience settings…" };
        settings.Click += (_, _) => SettingsRequested?.Invoke();
        menu.Items.Add(settings);
        var hide = new MenuItem { Header = "Hide dock" };
        hide.Click += (_, _) => HideRequested?.Invoke();
        menu.Items.Add(hide);
        menu.Opened += (_, _) => MenuStateChanged?.Invoke(true);
        menu.Closed += (_, _) => MenuStateChanged?.Invoke(false);
        return menu;
    }

    // ---------- events ----------

    private void OnItemClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string key }) return;
        var item = _items.FirstOrDefault(i => i.Key == key);   // always the latest item (window handles change between rebuilds)
        if (item is not null) ItemClicked?.Invoke(item);
    }

    private void OnButtonEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_hoverEffects || sender is not Button b) return;
        b.RenderTransformOrigin = new Point(0.5, 0.5);
        b.RenderTransform = new ScaleTransform(1.1, 1.1);
    }

    private void OnButtonLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (sender is Button b) b.RenderTransform = Transform.Identity;
    }

    private void OnDockMouseEnter(object sender, System.Windows.Input.MouseEventArgs e) => PointerEntered?.Invoke();
    private void OnDockMouseLeave(object sender, System.Windows.Input.MouseEventArgs e) => PointerLeft?.Invoke();
}

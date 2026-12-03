using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LinuXperience.Core.Files;
using LinuXperience.Platform.Windows;

namespace LinuXperience.Shell;

/// <summary>
/// A Dolphin/GNOME-Files-style browser. It lists folders and opens files through Windows (so file associations and security
/// prompts behave exactly as in Explorer). It never copies, moves or deletes anything.
/// </summary>
public partial class FileBrowserWindow : Window
{
    private readonly ShellContext _ctx;
    private readonly IconCache _icons;
    private readonly FileBrowserModel _model = new();
    private readonly IReadOnlyList<Place> _places;
    private CancellationTokenSource? _search;
    private bool _syncing;

    public FileBrowserWindow(ShellContext ctx, IconCache icons)
    {
        InitializeComponent();
        _ctx = ctx;
        _icons = icons;
        _places = Places.Default();
        PlacesList.ItemsSource = _places;
        SetView(BrowserView.List);
        Loaded += (_, _) =>
        {
            var start = _places.FirstOrDefault(p => p.Kind == PlaceKind.Home)?.Path ?? _places.FirstOrDefault()?.Path;
            if (start is not null) Navigate(start);
        };
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _search?.Cancel();
        ((App)Application.Current).ShutdownIfIdle();
    }

    // ---------- navigation ----------

    private void Navigate(string path)
    {
        _search?.Cancel();
        SearchBox.Text = "";
        if (!_model.NavigateTo(path)) { StatusText.Text = _model.Message ?? "Cannot open this folder."; return; }
        ShowModel();
    }

    private void ShowModel()
    {
        CrumbPanel.Children.Clear();
        var crumbs = _model.Crumbs;
        for (var i = 0; i < crumbs.Count; i++)
        {
            var button = new Button
            {
                Content = crumbs[i].Name, Tag = crumbs[i].Path, Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 2, 4),
                Style = (Style)FindResource("SecondaryButton"),
            };
            button.Click += OnCrumbClick;
            CrumbPanel.Children.Add(button);
            if (i < crumbs.Count - 1) CrumbPanel.Children.Add(new TextBlock { Text = "›", Foreground = System.Windows.Media.Brushes.Gray, Margin = new Thickness(0, 2, 2, 4) });
        }

        FilesList.ItemsSource = _model.Entries.Select(e => new FileItem(e, _icons)).ToList();
        BackButton.IsEnabled = _model.CanGoBack;
        ForwardButton.IsEnabled = _model.CanGoForward;
        UpButton.IsEnabled = _model.CanGoUp;
        StatusText.Text = $"{_model.Entries.Count} items" + (string.IsNullOrEmpty(_model.Message) ? "" : "  |  " + _model.Message);

        _syncing = true;
        PlacesList.SelectedItem = _places.FirstOrDefault(p => string.Equals(p.Path.TrimEnd('\\', '/'), _model.CurrentPath.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase));
        _syncing = false;
    }

    private void SetView(BrowserView view)
    {
        _model.View = view;
        var grid = view == BrowserView.Grid;
        FilesList.ItemTemplate = (DataTemplate)FindResource(grid ? "GridTemplate" : "ListTemplate");
        FilesList.ItemContainerStyle = (Style)FindResource(grid ? "TileItem" : "CompactItem");
        FilesList.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(grid ? typeof(WrapPanel) : typeof(VirtualizingStackPanel)));
        ViewButton.Content = grid ? "List view" : "Grid view";
    }

    // ---------- events ----------

    private void OnPlaceSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || PlacesList.SelectedItem is not Place place) return;
        Navigate(place.Path);
    }

    private void OnCrumbClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string path }) Navigate(path);
    }

    private void OnBackClick(object sender, RoutedEventArgs e) { if (_model.Back()) ShowModel(); }
    private void OnForwardClick(object sender, RoutedEventArgs e) { if (_model.Forward()) ShowModel(); }
    private void OnUpClick(object sender, RoutedEventArgs e) { if (_model.Up()) ShowModel(); }

    private void OnViewClick(object sender, RoutedEventArgs e) =>
        SetView(_model.View == BrowserView.List ? BrowserView.Grid : BrowserView.List);

    private void OnHiddenClick(object sender, RoutedEventArgs e)
    {
        _model.SetShowHidden(HiddenCheck.IsChecked == true);
        ShowModel();
    }

    private void OnFileDoubleClick(object sender, MouseButtonEventArgs e) => OpenSelected();

    private void OnFilesKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { OpenSelected(); e.Handled = true; }
        else if (e.Key == Key.Back) { if (_model.Up()) ShowModel(); e.Handled = true; }
    }

    private void OpenSelected()
    {
        if (FilesList.SelectedItem is not FileItem item) return;
        if (item.IsDirectory) { Navigate(item.Entry.FullPath); return; }
        var (ok, error) = AppLauncher.Launch(item.Entry.FullPath);
        if (!ok) StatusText.Text = $"Could not open {item.Name}: {error}";
    }

    private void OnRevealClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (FilesList.SelectedItem is FileItem item) ExplorerHelper.Reveal(item.Entry.FullPath, item.IsDirectory);
            else if (_model.CurrentPath.Length > 0) ExplorerHelper.Reveal(_model.CurrentPath, true);
        }
        catch (Exception ex) { StatusText.Text = "Could not open Explorer: " + ex.Message; }
    }

    private void OnTerminalClick(object sender, RoutedEventArgs e)
    {
        if (_model.CurrentPath.Length == 0) return;
        try { ExplorerHelper.TerminalHere(_model.CurrentPath); }
        catch (Exception ex) { StatusText.Text = "Could not open a terminal: " + ex.Message; }
    }

    // ---------- search and recent ----------

    private async void OnSearchKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            SearchBox.Text = "";
            _search?.Cancel();
            _model.Refresh();
            ShowModel();
            e.Handled = true;
            return;
        }
        if (e.Key != Key.Enter) return;
        e.Handled = true;

        var query = SearchBox.Text.Trim();
        if (query.Length == 0 || _model.CurrentPath.Length == 0) return;
        _search?.Cancel();
        var source = new CancellationTokenSource();
        _search = source;
        var root = _model.CurrentPath;
        StatusText.Text = "Searching…";
        try
        {
            var results = await Task.Run(() => FileSearch.Search(root, query, recursive: true, max: 500, source.Token), source.Token);
            if (source.IsCancellationRequested) return;
            _model.ShowList(results, $"{results.Count} result(s) for '{query}' in {root}. Press Esc to go back.");
            FilesList.ItemsSource = results.Select(r => new FileItem(r, _icons)).ToList();
            StatusText.Text = _model.Message;
        }
        catch (OperationCanceledException) { /* a newer search or navigation replaced this one */ }
        catch (Exception ex) { StatusText.Text = "Search failed: " + ex.Message; }
    }

    private async void OnRecentClick(object sender, RoutedEventArgs e)
    {
        try
        {
            StatusText.Text = "Loading recent files…";
            var dir = Environment.GetFolderPath(Environment.SpecialFolder.Recent);
            var recent = await StaTask.Run(() =>
            {
                using var resolver = new WshShortcutResolver();
                return RecentFiles.List(dir, resolver, 60);
            });
            _model.ShowList(recent, $"{recent.Count} recent file(s)");
            FilesList.ItemsSource = recent.Select(r => new FileItem(r, _icons)).ToList();
            StatusText.Text = _model.Message;
        }
        catch (Exception ex)
        {
            _ctx.Log.Warn("Recent files failed: " + ex.Message);
            StatusText.Text = "Could not read recent files: " + ex.Message;
        }
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LinuXperience.Core.Apps;
using LinuXperience.Core.Launcher;

namespace LinuXperience.Shell;

public partial class LauncherWindow : Window
{
    private static readonly string[] Chips = { "All", "Internet", "Development", "Media", "Office", "Games", "Utilities", "System", "Other" };

    private readonly DesktopController _desktop;
    private LauncherModel _model;
    private bool _syncing;

    public LauncherWindow(DesktopController desktop)
    {
        InitializeComponent();
        _desktop = desktop;
        _model = new LauncherModel(desktop.Catalog, desktop.Usage);
        _syncing = true;
        CategoryList.ItemsSource = Chips;
        CategoryList.SelectedIndex = 0;
        _syncing = false;
    }

    /// <summary>Opens with an empty search and the latest app list.</summary>
    public void ShowFresh()
    {
        _syncing = true;
        SearchBox.Text = "";
        CategoryList.SelectedIndex = 0;
        _syncing = false;
        Rebuild();
        if (!IsVisible) Show();
        Activate();
        SearchBox.Focus();
        Keyboard.Focus(SearchBox);
    }

    public void Rebuild()
    {
        _model = new LauncherModel(_desktop.Catalog, _desktop.Usage);
        if (SearchBox.Text.Length > 0) _model.SetQuery(SearchBox.Text);
        ApplyResults();
        StatusText.Text = _desktop.IsLoadingCatalog ? "Indexing applications…"
            : _desktop.Catalog.Count == 0 ? "No applications were found in the Start Menu." : "";
    }

    private void ApplyResults()
    {
        _syncing = true;
        ResultsList.ItemsSource = _model.Results.Select(a => new LauncherItem(a, _desktop.Icons, _desktop.Usage.IsFavorite(a.Id))).ToList();
        ResultsList.SelectedIndex = _model.SelectedIndex;
        if (_model.SelectedIndex >= 0 && ResultsList.SelectedItem is not null) ResultsList.ScrollIntoView(ResultsList.SelectedItem);
        _syncing = false;
    }

    private void SyncSelection()
    {
        _syncing = true;
        ResultsList.SelectedIndex = _model.SelectedIndex;
        if (ResultsList.SelectedItem is not null) ResultsList.ScrollIntoView(ResultsList.SelectedItem);
        _syncing = false;
    }

    // ---------- events ----------

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncing) return;
        _model.SetQuery(SearchBox.Text);
        ApplyResults();
    }

    private void OnCategoryChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || CategoryList.SelectedIndex < 0) return;
        AppCategory? category = CategoryList.SelectedIndex == 0 ? null : Enum.Parse<AppCategory>(Chips[CategoryList.SelectedIndex]);
        _model.SetCategory(category);
        ApplyResults();
    }

    private void OnResultSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing) return;
        _model.Select(ResultsList.SelectedIndex);
    }

    private void OnResultDoubleClick(object sender, MouseButtonEventArgs e) => LaunchSelected();

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        switch (e.Key)
        {
            case Key.Down: _model.Move(1); SyncSelection(); e.Handled = true; break;
            case Key.Up: _model.Move(-1); SyncSelection(); e.Handled = true; break;
            case Key.PageDown: _model.Move(8, wrap: false); SyncSelection(); e.Handled = true; break;
            case Key.PageUp: _model.Move(-8, wrap: false); SyncSelection(); e.Handled = true; break;
            case Key.Enter: LaunchSelected(); e.Handled = true; break;
            case Key.Escape: Hide(); e.Handled = true; break;
            case Key.D when ctrl:
                _model.ToggleFavoriteSelected();
                ApplyResults();
                e.Handled = true;
                break;
            case Key.P when ctrl:
                PinSelected();
                e.Handled = true;
                break;
        }
    }

    private void LaunchSelected()
    {
        var app = _model.Activate();
        if (app is null) return;
        Hide();
        _desktop.LaunchApp(app, recordUsage: false);   // the model already counted this launch
    }

    private void PinSelected()
    {
        if (_model.Selected is not { } app) return;
        _desktop.TogglePin(app);
        StatusText.Text = _desktop.IsPinned(app) ? $"Pinned {app.Name} to the dock." : $"Removed {app.Name} from the dock.";
    }

    private void OnWindowDeactivated(object? sender, EventArgs e) => Hide();

    private void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible) return;
        _desktop.OnLauncherHidden();   // flushes favorites/usage to disk once, not on every launch
    }
}

using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LinuXperience.Core.Dock;
using LinuXperience.Core.Performance;
using LinuXperience.Core.Terminal;
using LinuXperience.Core.Power;
using LinuXperience.Core.Reliability;
using LinuXperience.Core.Themes;
using LinuXperience.Platform.Windows;
using Microsoft.Win32;

namespace LinuXperience.Shell;

public partial class MainWindow : Window
{
    private static readonly Brush MutedBrush = Frozen(Color.FromRgb(0x8D, 0x96, 0xA5));
    private static readonly Brush ErrorBrush = Frozen(Color.FromRgb(0xFF, 0x8A, 0x80));
    private static readonly Brush OkBrush = Frozen(Color.FromRgb(0x8C, 0xBE, 0xFF));
    private const string PackageFilter = "LinuXperience theme (*.lxtheme)|*.lxtheme|All files (*.*)|*.*";

    private readonly ShellContext _ctx;
    private ThemeRepository _themes = null!;
    private bool _busy;
    private bool _uiReady;
    private PowerWindow? _powerWindow;

    public MainWindow(ShellContext ctx)
    {
        InitializeComponent();
        _ctx = ctx;
        Loaded += OnLoaded;
        Closed += (_, _) => _ctx.Power.DecisionChanged -= OnPowerDecisionChanged;
    }

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ReloadThemes(_ctx.Settings.LastThemeId);
        SelectModeRadio(_ctx.Settings.Mode);
        var rec = ModeRecommender.Recommend(_ctx.Capabilities);
        RecommendationText.Text = $"Recommended for this PC: {ModeName(rec.Mode)}. {rec.Reason}";
        _ctx.Power.DecisionChanged += OnPowerDecisionChanged;
        UpdatePowerNow();
        SyncDockControls();
        _uiReady = true;
        var notes = Compatibility.Notes(_ctx.Capabilities.WindowsBuild);
        if (notes.Count > 0) ShowMessage(notes[0].Detail, !notes[0].Supported);
        RefreshStatus();
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (_busy) e.Cancel = true;   // never close halfway through changing Windows settings
    }

    // ---------- theme list ----------

    private void ReloadThemes(string? selectId)
    {
        _themes = _ctx.LoadThemes();
        var items = _themes.Themes.Select(t => new ThemeListItem(t)).ToList();
        ThemeList.ItemsSource = items;
        ThemeList.SelectedItem = items.FirstOrDefault(i => i.Theme.Definition.Id == selectId) ?? items.FirstOrDefault();

        foreach (var problem in _themes.Problems) _ctx.Log.Warn("Theme skipped: " + problem);
        if (items.Count == 0)
            ShowMessage("No themes were found. Reinstall LinuXperience to restore the built-in themes.", true);
        else if (_themes.Problems.Count > 0)
            ShowMessage($"{_themes.Problems.Count} theme(s) were skipped because they are invalid. Details are in the log.", true);
        UpdateButtons();
    }

    // ---------- actions ----------

    private async void OnApplyClick(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (ThemeList.SelectedItem is not ThemeListItem item)
        {
            ShowMessage("Select a theme first.", true);
            return;
        }
        SetBusy(true, "Applying theme…");
        try
        {
            var theme = item.Theme;
            var result = await Task.Run(() => _ctx.Engine.Enable(theme, _ctx.PrepareCursors(theme)));
            if (result.Success)
            {
                _ctx.Settings.LastThemeId = theme.Definition.Id;
                _ctx.SaveSettings();
                _ctx.Desktop?.OnThemeChanged(theme);
                SyncDockControls();
            }
            ShowMessage(Combine(result.Message, result.Warnings), !result.Success);
        }
        catch (Exception ex)
        {
            _ctx.Log.Error("Apply failed unexpectedly", ex);
            ShowMessage("Something went wrong: " + ex.Message, true);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void OnRestoreClick(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        SetBusy(true, "Restoring Windows settings…");
        try
        {
            var result = await Task.Run(() => _ctx.Engine.Restore());
            if (result.Success)
            {
                _ctx.Desktop?.OnThemeChanged(null);
                SyncDockControls();
            }
            ShowMessage(Combine(result.Message, result.Warnings), !result.Success);
        }
        catch (Exception ex)
        {
            _ctx.Log.Error("Restore failed unexpectedly", ex);
            ShowMessage("Something went wrong: " + ex.Message, true);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void OnImportClick(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var dialog = new OpenFileDialog { Title = "Import theme", Filter = PackageFilter, CheckFileExists = true };
        if (dialog.ShowDialog(this) != true) return;

        var file = dialog.FileName;
        var reserved = _themes.Themes.Where(t => t.IsBuiltIn).Select(t => t.Definition.Id).ToHashSet();
        SetBusy(true, "Importing theme…");
        try
        {
            var result = await Task.Run(() => ThemePackage.Import(file, _ctx.Paths.UserThemesDir, reserved,
                allowOverwrite: false, backupDir: _ctx.Paths.ThemeBackupDir));
            if (result.NeedsOverwriteConfirmation)
            {
                // Never replace a user's theme silently: ask, and keep the old version in the backup folder either way.
                var answer = MessageBox.Show(this, result.Message + "\n\nReplace it?", "Replace existing theme?",
                    MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                if (answer != MessageBoxResult.Yes)
                {
                    ShowMessage("Import cancelled. Your existing theme was not changed.", false);
                    return;
                }
                result = await Task.Run(() => ThemePackage.Import(file, _ctx.Paths.UserThemesDir, reserved,
                    allowOverwrite: true, backupDir: _ctx.Paths.ThemeBackupDir));
            }
            if (result.Success) ReloadThemes(result.ThemeId);
            ShowMessage(result.Message, !result.Success);
        }
        catch (Exception ex)
        {
            _ctx.Log.Error("Import failed unexpectedly", ex);
            ShowMessage("Import failed: " + ex.Message, true);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void OnExportClick(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (ThemeList.SelectedItem is not ThemeListItem item)
        {
            ShowMessage("Select a theme to export.", true);
            return;
        }
        var dialog = new SaveFileDialog
        {
            Title = "Export theme",
            Filter = PackageFilter,
            DefaultExt = ThemePackage.Extension,
            FileName = item.Theme.Definition.Id + ThemePackage.Extension,
            OverwritePrompt = true,
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            ThemePackage.Export(item.Theme, dialog.FileName);
            ShowMessage($"Exported {item.Name}.", false);
        }
        catch (Exception ex)
        {
            _ctx.Log.Error("Export failed", ex);
            ShowMessage("Export failed: " + ex.Message, true);
        }
    }

    private void OnModeClick(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string tag } && Enum.TryParse<PerformanceMode>(tag, out var mode))
        {
            _ctx.Settings.Mode = mode;
            _ctx.SaveSettings();
            ShowMessage($"{ModeName(mode)} saved.", false);
        }
    }

    private void OnStartupClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (StartupCheck.IsChecked == true)
            {
                var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Cannot find LinuXperience.exe.");
                StartupRegistration.Enable(exe);
                if (!_ctx.Settings.Dock.Enabled) _ctx.Desktop?.SetEnabled(true, _ctx.ActiveTheme());
                ShowMessage("LinuXperience will start its dock when you sign in. Untick the box any time to remove the startup entry.", false);
            }
            else
            {
                StartupRegistration.Disable();
                ShowMessage("The startup entry was removed.", false);
            }
        }
        catch (Exception ex)
        {
            _ctx.Log.Error("Startup entry change failed", ex);
            ShowMessage("Could not change the startup entry: " + ex.Message, true);
        }
        SyncDockControls();
    }

    private void OnFilesClick(object sender, RoutedEventArgs e) => _ctx.Desktop?.OpenFiles();

    private void OnIconPackClick(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string id }) _ctx.Desktop?.SetIconPack(id);   // "" = Windows icons
    }

    private void OnTilingClick(object sender, RoutedEventArgs e) => _ctx.Desktop?.SetTiling(TilingCheck.IsChecked == true);

    private async void OnTerminalApplyClick(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (ThemeList.SelectedItem is not ThemeListItem item) { ShowMessage("Select a theme first.", true); return; }
        SetBusy(true, "Styling Windows Terminal…");
        try
        {
            var theme = item.Theme.Definition;
            var text = await Task.Run(() =>
            {
                if (!TerminalLocator.IsInstalled())
                    return "Windows Terminal was not found. Install it from the Microsoft Store, then try again.";
                var distros = WslDistros.List();
                var applied = TerminalFragment.Apply(TerminalLocator.FragmentDir, TerminalFragment.Build(theme, distros), _ctx.Paths.TerminalStateDir);
                var kept = applied.Kind == TerminalApplyKind.ReplacedExisting && applied.BackupPath is not null
                    ? $" A file that was already there was saved first: {applied.BackupPath}" : "";
                return $"Windows Terminal now offers the '{TerminalSchemes.Build(theme).Name}' colours for PowerShell, Command Prompt and {distros.Count} WSL distribution(s). " +
                       "Restart Windows Terminal to see them. A profile that sets its own colour scheme keeps it." + kept;
            });
            ShowMessage(text, text.StartsWith("Windows Terminal was not found", StringComparison.Ordinal));
        }
        catch (Exception ex)
        {
            _ctx.Log.Error("Terminal styling failed", ex);
            ShowMessage("Could not style Windows Terminal: " + ex.Message, true);
        }
        finally { SetBusy(false); }
    }

    private void OnTerminalRemoveClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var removed = TerminalFragment.Remove(TerminalLocator.FragmentDir, _ctx.Paths.TerminalStateDir);
            ShowMessage(removed.Changed
                ? "Terminal style removed (" + removed.Detail + "). Restart Windows Terminal to see the change."
                : "Nothing was changed: " + removed.Detail + ".", false);
        }
        catch (Exception ex)
        {
            _ctx.Log.Error("Terminal style removal failed", ex);
            ShowMessage("Could not remove the terminal style: " + ex.Message, true);
        }
    }

    private void OnLauncherClick(object sender, RoutedEventArgs e) => _ctx.Desktop?.ShowLauncher();

    private void OnDockCheckClick(object sender, RoutedEventArgs e)
    {
        _ctx.Desktop?.SetEnabled(DockCheck.IsChecked == true, _ctx.ActiveTheme());
        SyncDockControls();
    }

    private void OnDockPositionClick(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string position }) _ctx.Desktop?.SetPosition(position);
    }

    private void OnDockSizeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_uiReady) return;
        _ctx.Desktop?.SetIconSize((int)DockSizeSlider.Value);
    }

    private void OnDockAutoHideClick(object sender, RoutedEventArgs e) => _ctx.Desktop?.SetAutoHide(DockAutoHideCheck.IsChecked == true);

    private void OnDockThemeClick(object sender, RoutedEventArgs e)
    {
        _ctx.Desktop?.UseThemeSettings();
        SyncDockControls();
    }

    /// <summary>Shows the dock settings that are actually in effect (user choice, otherwise the active theme's).</summary>
    private void SyncDockControls()
    {
        var wasReady = _uiReady;
        _uiReady = false;                                   // programmatic changes must not be saved as user choices
        var eff = DockSettingsResolver.Resolve(_ctx.ActiveTheme()?.Definition, _ctx.Settings.Dock);
        DockCheck.IsChecked = _ctx.Settings.Dock.Enabled;
        try { StartupCheck.IsChecked = StartupRegistration.IsEnabled(); } catch (Exception) { StartupCheck.IsChecked = false; }
        DockBottom.IsChecked = eff.Edge == DockEdge.Bottom;
        DockTop.IsChecked = eff.Edge == DockEdge.Top;
        DockLeft.IsChecked = eff.Edge == DockEdge.Left;
        DockRight.IsChecked = eff.Edge == DockEdge.Right;
        DockSizeSlider.Value = Math.Clamp(eff.IconSize, 24, 72);
        DockAutoHideCheck.IsChecked = eff.AutoHide;
        TilingCheck.IsChecked = _ctx.Settings.TilingEnabled;
        var packId = _ctx.Settings.IconPackId ?? _ctx.ActiveTheme()?.Definition.IconPack ?? "";
        IconTiles.IsEnabled = _ctx.Desktop?.IconPacks.Any(p => p.Definition.Id == "tiles") == true;
        IconTiles.IsChecked = packId == "tiles" && IconTiles.IsEnabled;
        IconWindows.IsChecked = !IconTiles.IsChecked;
        _uiReady = wasReady;
    }

    private void OnPowerClick(object sender, RoutedEventArgs e)
    {
        if (_powerWindow is { IsLoaded: true })
        {
            _powerWindow.Activate();
            return;
        }
        _powerWindow = new PowerWindow(_ctx) { Owner = this };
        _powerWindow.Closed += (_, _) => _powerWindow = null;
        _powerWindow.Show();
    }

    private void OnPowerDecisionChanged(PowerDecision decision) => UpdatePowerNow();

    private void UpdatePowerNow()
    {
        var d = _ctx.Power.Decision;
        PowerNowText.Text = $"Right now: {PowerProfiles.DisplayName(d.Profile)} ({(d.OnBattery ? "on battery" : "plugged in")}). Automatic switching is set under Battery and power.";
    }

    // ---------- helpers ----------

    private void SelectModeRadio(PerformanceMode mode)
    {
        ModeUltra.IsChecked = mode == PerformanceMode.UltraLight;
        ModeBalanced.IsChecked = mode == PerformanceMode.Balanced;
        ModePremium.IsChecked = mode == PerformanceMode.PremiumVisual;
    }

    private static string ModeName(PerformanceMode mode) => mode switch
    {
        PerformanceMode.UltraLight => "Ultra Light",
        PerformanceMode.PremiumVisual => "Premium Visual",
        _ => "Balanced",
    };

    private static string Combine(string message, IReadOnlyList<string> warnings) =>
        warnings.Count == 0 ? message : message + " " + string.Join(" ", warnings);

    private void SetBusy(bool busy, string? message = null)
    {
        _busy = busy;
        if (message is not null) ShowMessage(message, false);
        UpdateButtons();
        RefreshStatus();
    }

    private void UpdateButtons()
    {
        var hasThemes = ThemeList.Items.Count > 0;
        ThemeList.IsEnabled = !_busy;
        ApplyButton.IsEnabled = !_busy && hasThemes && _ctx.Capabilities.IsSupportedWindows;
        RestoreButton.IsEnabled = !_busy && _ctx.Engine.IsEnabled;
        ImportButton.IsEnabled = !_busy;
        ExportButton.IsEnabled = !_busy && hasThemes;
    }

    private void RefreshStatus()
    {
        var on = _ctx.Engine.IsEnabled;
        if (on)
        {
            var name = _themes?.Find(_ctx.Settings.LastThemeId)?.Definition.Name;
            StatusTitle.Text = name is null ? "LinuXperience is on" : $"LinuXperience is on: {name}";
            StatusDetail.Text = "Your original settings are backed up. Turn off to put them back exactly.";
            StatusDot.Fill = OkBrush;
        }
        else
        {
            StatusTitle.Text = "Windows is using your original look";
            StatusDetail.Text = "Nothing changes until you choose a theme and turn it on.";
            StatusDot.Fill = MutedBrush;
        }
        RestoreButton.IsEnabled = !_busy && on;
    }

    private void ShowMessage(string text, bool isError)
    {
        MessageText.Text = text;
        MessageText.Foreground = isError ? ErrorBrush : MutedBrush;
    }
}

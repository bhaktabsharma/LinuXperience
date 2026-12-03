using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using LinuXperience.Core.Apps;
using LinuXperience.Core.Dock;
using LinuXperience.Core.Icons;
using LinuXperience.Core.Launcher;
using LinuXperience.Core.Power;
using LinuXperience.Core.Resources;
using LinuXperience.Core.Themes;
using LinuXperience.Core.WindowManagement;
using LinuXperience.Platform.Windows;

namespace LinuXperience.Shell;

/// <summary>
/// Owns the dock and the launcher. Everything is event-driven: Windows tells us when windows open or close (shell hook),
/// when the power state changes, and when the display changes. The only timers are single-shot debounces and the clock,
/// which fires once a minute and stops while the desktop is locked.
/// </summary>
public sealed class DesktopController
{
    private const int LauncherHotKeyId = 0x4C58;
    private const uint VkSpace = 0x20;
    private const int TilingBaseId = 0x4C60;
    private const int WmDisplayChange = 0x007E;
    private const int WmDpiChanged = 0x02E0;

    private readonly ShellContext _ctx;
    private readonly AppBarService _appBar = new();
    private readonly AutoHideMachine _autoHide = new();
    private readonly DispatcherTimer _refreshTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private readonly DispatcherTimer _layoutTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer _hideTimer = new();
    private readonly DispatcherTimer _clockTimer = new();
    private readonly DispatcherTimer _trimTimer = new() { Interval = TimeSpan.FromSeconds(5) };

    private DockWindow? _dock;
    private LauncherWindow? _launcher;
    private FileBrowserWindow? _files;
    private IReadOnlyList<IconPack> _iconPacks = Array.Empty<IconPack>();
    private HwndSource? _source;
    private IntPtr _hwnd;
    private uint _shellMessage;
    private LoadedTheme? _theme;
    private PxRect _shownRect;
    private PxRect _hiddenRect;
    private Task? _catalogTask;
    private DateTime _launcherHiddenAtUtc = DateTime.MinValue;

    public IconCache Icons { get; } = new();
    public UsageStore Usage { get; }
    public IReadOnlyList<AppEntry> Catalog { get; private set; } = Array.Empty<AppEntry>();
    public bool IsLoadingCatalog { get; private set; }
    public bool IsRunning { get; private set; }
    public bool FilesOpen => _files is { IsVisible: true };
    public IReadOnlyList<IconPack> IconPacks => _iconPacks;

    public DesktopController(ShellContext ctx)
    {
        _ctx = ctx;
        Usage = new UsageStore(ctx.Paths.UsageFile);
        _refreshTimer.Tick += (_, _) => { _refreshTimer.Stop(); RefreshWindows(); };
        _layoutTimer.Tick += (_, _) => { _layoutTimer.Stop(); Relayout(); };
        // Forced trimming only runs when the user opts in (Settings.TrimMemoryAfterClose). It is off by default until a measured
        // benchmark shows a benefit: trimming makes Windows page memory back in on the next use, which can cost more than it saves.
        _trimTimer.Tick += (_, _) => { _trimTimer.Stop(); if (_ctx.Settings.TrimMemoryAfterClose) { MemoryTrim.Run(); WorkingSet.Trim(); } };
        _hideTimer.Tick += (_, _) => { _hideTimer.Stop(); ApplyAutoHide(_autoHide.TimerElapsed()); };
        _clockTimer.Tick += (_, _) =>
        {
            _clockTimer.Stop();
            UpdateClock();
            if (_ctx.Power.DesktopActive) ScheduleNextMinute();
        };
        var (packs, problems) = IconPack.Load(System.IO.Path.Combine(AppContext.BaseDirectory, "iconpacks"));
        _iconPacks = packs;
        foreach (var problem in problems) ctx.Log.Warn("Icon pack skipped: " + problem);
        ApplyIconPack();
    }

    // ---------- files ----------

    public void OpenFiles()
    {
        if (_files is { IsVisible: true })
        {
            _files.Activate();
            return;
        }
        _files = new FileBrowserWindow(_ctx, Icons);
        _files.Closed += (_, _) => { _files = null; ScheduleTrim(); };
        _files.Show();
    }

    // ---------- icon packs ----------

    public void SetIconPack(string? id)
    {
        _ctx.Settings.IconPackId = id;
        _ctx.SaveSettings();
        ApplyIconPack();
    }

    private void ApplyIconPack()
    {
        var id = _ctx.Settings.IconPackId ?? (_theme ?? _ctx.ActiveTheme())?.Definition.IconPack;
        Icons.Pack = string.IsNullOrEmpty(id) ? null : _iconPacks.FirstOrDefault(p => p.Definition.Id == id);
        Icons.Clear();
        _launcher?.Rebuild();
        if (IsRunning) RefreshWindows();
    }

    // ---------- window tiling ----------

    public void SetTiling(bool enabled)
    {
        _ctx.Settings.TilingEnabled = enabled;
        _ctx.SaveSettings();
        if (!IsRunning) return;
        UnregisterTiling();
        RegisterTiling();
    }

    private void RegisterTiling()
    {
        if (!_ctx.Settings.TilingEnabled || _hwnd == IntPtr.Zero) return;
        var failed = 0;
        for (var i = 0; i < TilingHotKeys.All.Count; i++)
            if (!HotKeys.Register(_hwnd, TilingBaseId + i, HotKeys.ModControl | HotKeys.ModAlt, TilingHotKeys.All[i].VirtualKey)) failed++;
        if (failed > 0) _ctx.Log.Warn($"{failed} tiling hotkey(s) are already used by another program.");
    }

    private void UnregisterTiling()
    {
        if (_hwnd == IntPtr.Zero) return;
        for (var i = 0; i < TilingHotKeys.All.Count; i++) HotKeys.Unregister(_hwnd, TilingBaseId + i);
    }

    // ---------- app discovery ----------

    /// <summary>Scans the Start Menu once, on a background STA thread (shortcut reading needs COM).</summary>
    public Task EnsureCatalog()
    {
        if (_catalogTask is not null) return _catalogTask;
        IsLoadingCatalog = true;
        var source = new TaskCompletionSource<IReadOnlyList<AppEntry>>();
        var thread = new Thread(() =>
        {
            try
            {
                using var resolver = new WshShortcutResolver();
                source.SetResult(AppCatalog.Build(StartMenuScanner.Scan(StartMenuRoots.Default()), resolver));
            }
            catch (Exception ex) { source.SetException(ex); }
        })
        { IsBackground = true, Name = "LinuXperience app index" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        _catalogTask = FinishCatalog(source.Task);
        return _catalogTask;
    }

    private async Task FinishCatalog(Task<IReadOnlyList<AppEntry>> task)
    {
        try { Catalog = await task; }
        catch (Exception ex)
        {
            _ctx.Log.Error("Application discovery failed", ex);
            Catalog = Array.Empty<AppEntry>();
        }
        IsLoadingCatalog = false;
        _ctx.Log.Info($"Found {Catalog.Count} applications.");
        if (_ctx.Settings.Dock.Pinned is null && Catalog.Count > 0)
        {
            _ctx.Settings.Dock.Pinned = DefaultPins.Pick(Catalog).ToList();
            _ctx.SaveSettings();
        }
        _launcher?.Rebuild();
        if (IsRunning) RefreshWindows();
    }

    // ---------- launcher ----------

    public void ShowLauncher()
    {
        _ = EnsureCatalog();
        _launcher ??= new LauncherWindow(this);
        _launcher.ShowFresh();
    }

    public void ToggleLauncher()
    {
        if (_launcher is { IsVisible: true }) { _launcher.Hide(); return; }
        if ((DateTime.UtcNow - _launcherHiddenAtUtc).TotalMilliseconds < 250) return;   // the click that just closed it
        ShowLauncher();
    }

    public void OnLauncherHidden()
    {
        _launcherHiddenAtUtc = DateTime.UtcNow;
        Usage.Flush();
        ScheduleTrim();
    }

    /// <summary>Opt-in only (Settings.TrimMemoryAfterClose): a few seconds after a window closes, give unused memory back (once; the timer is restarted, never stacked).</summary>
    public void ScheduleTrim()
    {
        _trimTimer.Stop();
        if (_ctx.Settings.TrimMemoryAfterClose) _trimTimer.Start();   // nothing is scheduled (no wake-up at all) unless the user opted in
    }

    public void LaunchApp(AppEntry app, bool recordUsage)
    {
        if (recordUsage) Usage.RecordLaunch(app.Id, DateTimeOffset.UtcNow);
        var (ok, error) = AppLauncher.Launch(app.ShortcutPath);
        if (ok) return;
        _ctx.Log.Warn($"Could not start {app.Name}: {error}");
        MessageBox.Show($"Could not start {app.Name}: {error}", "LinuXperience", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    // ---------- pins ----------

    public bool IsPinned(AppEntry app) => _ctx.Settings.Dock.Pinned?.Contains(app.Id) == true;

    public void TogglePin(AppEntry app) => TogglePinId(app.Id);

    private void TogglePinId(string id)
    {
        var list = _ctx.Settings.Dock.Pinned ??= new List<string>();
        if (!list.Remove(id)) list.Add(id);
        _ctx.SaveSettings();
        if (IsRunning) RefreshWindows();
    }

    // ---------- dock lifecycle ----------

    public void SetEnabled(bool enabled, LoadedTheme? theme)
    {
        _ctx.Settings.Dock.Enabled = enabled;
        _ctx.SaveSettings();
        if (enabled) Start(theme); else Stop();
        ((App)Application.Current).ShutdownIfIdle();
    }

    public void Start(LoadedTheme? theme)
    {
        if (IsRunning) return;
        _theme = theme;
        _ = EnsureCatalog();

        _dock = new DockWindow(Icons);
        _dock.ItemClicked += OnItemClicked;
        _dock.PinToggleRequested += item => { if (item.AppId is not null) TogglePinId(item.AppId); };
        _dock.PositionRequested += SetPosition;
        _dock.SettingsRequested += () => ((App)Application.Current).ShowMainWindow();
        _dock.FilesRequested += OpenFiles;
        _dock.HideRequested += () => SetEnabled(false, _theme);
        _dock.PointerEntered += () => ApplyAutoHide(_autoHide.PointerEntered());
        _dock.PointerLeft += () => ApplyAutoHide(_autoHide.PointerLeft());
        _dock.MenuStateChanged += held => ApplyAutoHide(_autoHide.SetHeld(held));
        ApplyThemeColors();
        _dock.ApplyEffects(_ctx.Power.Decision.Effects);

        var eff = DockSettingsResolver.Resolve(_theme?.Definition, _ctx.Settings.Dock);
        _dock.SetLayout(eff.Edge, eff.IconSize, eff.Centered);
        _dock.Show();
        _hwnd = new WindowInteropHelper(_dock).Handle;
        WindowControl.MakeToolWindow(_hwnd);
        _source = HwndSource.FromHwnd(_hwnd);
        _source?.AddHook(WndProc);

        PositionBar(eff);
        _shellMessage = ShellHook.Register(_hwnd);
        if (!HotKeys.Register(_hwnd, LauncherHotKeyId, HotKeys.ModControl | HotKeys.ModAlt, VkSpace))
            _ctx.Log.Warn("Ctrl+Alt+Space is already used by another program; the launcher hotkey is off.");
        RegisterTiling();

        _ctx.Power.DecisionChanged += OnPowerDecision;
        IsRunning = true;
        UpdateClock();
        ScheduleNextMinute();
        RefreshWindows();
    }

    public void Stop()
    {
        if (!IsRunning) return;
        IsRunning = false;
        _refreshTimer.Stop();
        _layoutTimer.Stop();
        _hideTimer.Stop();
        _clockTimer.Stop();
        _trimTimer.Stop();
        _ctx.Power.DecisionChanged -= OnPowerDecision;
        if (_hwnd != IntPtr.Zero)
        {
            HotKeys.Unregister(_hwnd, LauncherHotKeyId);
            UnregisterTiling();
            ShellHook.Unregister(_hwnd);
            _appBar.Unregister(_hwnd);   // gives the reserved screen space back before the window goes away
        }
        _source?.RemoveHook(WndProc);
        _source = null;
        _dock?.Close();
        _dock = null;
        _hwnd = IntPtr.Zero;
        Usage.Flush();
    }

    /// <summary>Stops everything for application exit.</summary>
    public void Shutdown()
    {
        Stop();
        _launcher?.Close();
        _launcher = null;
        _files?.Close();
        _files = null;
        Usage.Flush();
    }

    // ---------- settings ----------

    public void OnThemeChanged(LoadedTheme? theme)
    {
        _theme = theme;
        ApplyIconPack();
        if (!IsRunning) return;
        ApplyThemeColors();
        Relayout();
    }

    public void SetPosition(string? position)
    {
        _ctx.Settings.Dock.Position = position;
        _ctx.SaveSettings();
        if (IsRunning) Relayout();
    }

    public void SetIconSize(int size)
    {
        _ctx.Settings.Dock.IconSize = Math.Clamp(size, 16, 128);
        _ctx.SaveSettings();
        if (!IsRunning) return;
        _layoutTimer.Stop();     // sliders send many values: apply the last one
        _layoutTimer.Start();
    }

    public void SetAutoHide(bool autoHide)
    {
        _ctx.Settings.Dock.AutoHide = autoHide;
        _ctx.SaveSettings();
        if (IsRunning) Relayout();
    }

    /// <summary>Clears the user's overrides so position, size and style follow the active theme again.</summary>
    public void UseThemeSettings()
    {
        var d = _ctx.Settings.Dock;
        d.Position = null;
        d.IconSize = null;
        d.AutoHide = null;
        d.Style = null;
        _ctx.SaveSettings();
        if (IsRunning) Relayout();
    }

    // ---------- layout ----------

    private void ApplyThemeColors()
    {
        var def = _theme?.Definition;
        _dock?.ApplyTheme(def?.IsDark ?? true, def?.Accent ?? "#3584E4");
    }

    private void Relayout()
    {
        if (_dock is null || _hwnd == IntPtr.Zero) return;
        try
        {
            var eff = DockSettingsResolver.Resolve(_theme?.Definition, _ctx.Settings.Dock);
            _dock.SetLayout(eff.Edge, eff.IconSize, eff.Centered);
            PositionBar(eff);
            RefreshWindows();
        }
        catch (Exception ex) { _ctx.Log.Warn("Could not lay out the dock: " + ex.Message); }
    }

    private void PositionBar(EffectiveDock eff)
    {
        var thickness = DockGeometry.ThicknessPx(eff.IconSize, AppBarService.DpiScale(_hwnd));
        if (eff.AutoHide)
        {
            // Overlay mode: reserve nothing; keep only a 2 px strip on screen until the pointer arrives.
            _appBar.Unregister(_hwnd);
            var monitor = AppBarService.PrimaryMonitor(out _);
            (_shownRect, _hiddenRect) = DockGeometry.AutoHideRects(eff.Edge, monitor, thickness);
            var action = _autoHide.SetEnabled(true);
            AppBarService.MoveTo(_hwnd, _autoHide.IsShown ? _shownRect : _hiddenRect);
            ApplyAutoHide(action);
        }
        else
        {
            _hideTimer.Stop();
            _autoHide.SetEnabled(false);
            _appBar.Register(_hwnd);
            _shownRect = _appBar.Reserve(_hwnd, eff.Edge, thickness);
        }
    }

    private void ApplyAutoHide(AutoHideAction action)
    {
        if (_hwnd == IntPtr.Zero) return;
        switch (action)
        {
            case AutoHideAction.Show: _hideTimer.Stop(); AppBarService.MoveTo(_hwnd, _shownRect); break;
            case AutoHideAction.Hide: AppBarService.MoveTo(_hwnd, _hiddenRect); break;
            case AutoHideAction.StartHideTimer:
                _hideTimer.Stop();
                _hideTimer.Interval = TimeSpan.FromMilliseconds(_autoHide.HideDelayMs);
                _hideTimer.Start();
                break;
            case AutoHideAction.CancelHideTimer: _hideTimer.Stop(); break;
        }
    }

    // ---------- dock content ----------

    private void RefreshWindows()
    {
        if (_dock is null) return;
        try
        {
            var windows = WindowEnumerator.GetOpenWindows(Environment.ProcessId);
            var pinned = (IReadOnlyList<string>?)_ctx.Settings.Dock.Pinned ?? Array.Empty<string>();
            IReadOnlyList<DockItem> items = DockModel.Build(pinned, Catalog, windows, WindowControl.GetForeground());
            if (Icons.Pack is { } pack)
            {
                var byId = Catalog.GroupBy(a => a.Id).ToDictionary(g => g.Key, g => g.First());
                items = items.Select(i => i.AppId is not null && byId.TryGetValue(i.AppId, out var app) && pack.Resolve(app) is { } icon
                    ? i with { IconPath = icon } : i).ToList();
            }
            _dock.SetItems(items);
        }
        catch (Exception ex) { _ctx.Log.Warn("Could not refresh the dock: " + ex.Message); }
    }

    private void OnItemClicked(DockItem item)
    {
        if (item.Kind == DockItemKind.Launcher) { ToggleLauncher(); return; }
        if (item.Windows.Count > 0)
        {
            // Same behaviour as the Windows taskbar: click the active program to minimize it, otherwise bring it forward.
            if (item.IsActive) WindowControl.Minimize(item.Windows[0]); else WindowControl.Activate(item.Windows[0]);
            ScheduleRefresh();
            return;
        }
        if (item.LaunchPath is null) return;
        if (item.AppId is not null) Usage.RecordLaunch(item.AppId, DateTimeOffset.UtcNow);
        var (ok, error) = AppLauncher.Launch(item.LaunchPath);
        if (!ok)
        {
            _ctx.Log.Warn($"Could not start {item.Name}: {error}");
            MessageBox.Show($"Could not start {item.Name}: {error}", "LinuXperience", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ScheduleRefresh()
    {
        if (!_refreshTimer.IsEnabled) _refreshTimer.Start();   // coalesces bursts of window events into one refresh
    }

    private void ScheduleLayout()
    {
        _layoutTimer.Stop();
        _layoutTimer.Start();
    }

    // ---------- clock and power ----------

    private void UpdateClock()
    {
        if (_dock is null) return;
        _ctx.Power.Refresh();                       // one cheap read per minute keeps the battery figure current
        _dock.SetClock(DateTime.Now);
        _dock.SetBattery(_ctx.Power.Snapshot);
    }

    private void ScheduleNextMinute()
    {
        var now = DateTime.Now;
        var next = now.AddSeconds(60 - now.Second).AddMilliseconds(-now.Millisecond);
        _clockTimer.Interval = next - now;
        _clockTimer.Start();
    }

    private void OnPowerDecision(PowerDecision decision)
    {
        _dock?.ApplyEffects(decision.Effects);
        _dock?.SetBattery(_ctx.Power.Snapshot);
        if (_ctx.Power.DesktopActive)
        {
            if (!_clockTimer.IsEnabled && IsRunning) { UpdateClock(); ScheduleNextMinute(); }
        }
        else
        {
            _clockTimer.Stop();                     // locked or suspended: nothing needs to tick
        }
    }

    // ---------- window messages ----------

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        var id = unchecked((uint)msg);
        if (_appBar.IsRegistered && id == _appBar.CallbackMessage)
        {
            var code = wParam.ToInt32();
            if (code == AppBarService.AbnPosChanged) ScheduleLayout();
            else if (code == AppBarService.AbnFullScreenApp) AppBarService.SetTopmost(_hwnd, lParam == IntPtr.Zero);
            handled = true;
        }
        else if (_shellMessage != 0 && id == _shellMessage)
        {
            ScheduleRefresh();
        }
        else if (msg == HotKeys.WmHotKey)
        {
            var key = wParam.ToInt32();
            if (key == LauncherHotKeyId) { ToggleLauncher(); handled = true; }
            else if (key >= TilingBaseId && key < TilingBaseId + TilingHotKeys.All.Count)
            {
                WindowMover.Apply(TilingHotKeys.All[key - TilingBaseId].Action);
                handled = true;
            }
        }
        else if (msg == WmDisplayChange || msg == WmDpiChanged)
        {
            ScheduleLayout();
        }
        return IntPtr.Zero;
    }
}

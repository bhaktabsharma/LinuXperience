using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using LinuXperience.Core.Bench;
using LinuXperience.Core.Power;
using LinuXperience.Core.Resources;
using LinuXperience.Platform.Windows;

namespace LinuXperience.Shell;

public partial class PowerWindow : Window
{
    private readonly ShellContext _ctx;
    // Only runs while this window is open AND focused. Closing, minimizing or switching away stops it, so nothing ticks in the background.
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(60) };
    private TimeSpan _lastCpu;
    private DateTime _lastWallUtc;
    private double _recentCpuPercent;
    private readonly WindowsResourceSampler _sampler = new();
    private bool _loaded;

    public PowerWindow(ShellContext ctx)
    {
        InitializeComponent();
        _ctx = ctx;
        _timer.Tick += (_, _) => RefreshNow();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        var p = _ctx.Settings.Power;
        AutoSwitchCheck.IsChecked = p.AutoSwitchOnBattery;
        ReduceEffectsCheck.IsChecked = p.ReduceEffectsOnBattery;
        PremiumOnAcCheck.IsChecked = p.UsePremiumOnAc;

        var m = SelfMetricsReader.Read();
        if (m is not null)
        {
            _lastCpu = m.CpuTime;
            _lastWallUtc = DateTime.UtcNow;
        }
        _sampler.Read();   // starting point: CPU needs two readings
        ResourcesText.Text = "Measuring... the first figures appear after the next refresh.";
        _ctx.Power.DecisionChanged += OnDecisionChanged;
        _loaded = true;
        _ctx.Power.Refresh();
        UpdateView();
        ReloadReport();
        if (IsActive) _timer.Start();
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _timer.Stop();
        _ctx.Power.DecisionChanged -= OnDecisionChanged;
    }

    private void OnWindowActivated(object? sender, EventArgs e)
    {
        if (!_loaded || _timer.IsEnabled) return;
        RefreshNow();
        _timer.Start();
    }

    private void OnWindowDeactivated(object? sender, EventArgs e) => _timer.Stop();

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_loaded) UpdateChart();
    }

    private void OnDecisionChanged(PowerDecision decision) => UpdateView();

    private void RefreshNow()
    {
        _ctx.Power.Refresh();
        UpdateView();
        UpdateResources();
    }

    private void UpdateResources()
    {
        var s = _sampler.Read();
        if (s is not null)
        {
            ResourcesText.Text = $"Whole PC: CPU {s.SysCpu:0.0}%, memory in use {s.SysMemMb / 1024.0:0.0} GB, {s.Procs} processes.\n" +
                                 $"LinuXperience only: CPU {s.AppCpu:0.00}% of the PC, memory {s.AppMemMb:0} MB.";
        }
        var io = SelfIo.Read();
        DiskText.Text = io is { } w
            ? $"Disk written by LinuXperience since it started: {w.WriteBytes / 1024.0:0} KB in {w.WriteOps} writes (settings, favorites and the log are written only when something changes)."
            : "Disk writes could not be read.";
        string startup;
        try { startup = StartupRegistration.IsEnabled() ? "Startup: LinuXperience starts its dock when you sign in (one entry in your Windows startup list)." : "Startup: LinuXperience does not start with Windows (no startup entry)."; }
        catch (Exception) { startup = "Startup: could not be read."; }
        StartupText.Text = startup;
    }

    private void OnPowerSettingClick(object sender, RoutedEventArgs e)
    {
        var p = _ctx.Settings.Power;
        p.AutoSwitchOnBattery = AutoSwitchCheck.IsChecked == true;
        p.ReduceEffectsOnBattery = ReduceEffectsCheck.IsChecked == true;
        p.UsePremiumOnAc = PremiumOnAcCheck.IsChecked == true;
        _ctx.SaveSettings();
        _ctx.Power.Refresh();
        UpdateView();
    }

    // ---------- view ----------

    private void UpdateView()
    {
        var snap = _ctx.Power.Snapshot;
        var decision = _ctx.Power.Decision;

        if (!snap.Known)
        {
            SourceTitle.Text = "Power source unknown";
            SourceDetail.Text = "Windows did not report whether this PC is plugged in, so it is treated as plugged in.";
        }
        else if (!snap.HasBattery)
        {
            SourceTitle.Text = "No battery detected";
            SourceDetail.Text = "This looks like a desktop PC, so it always counts as plugged in.";
        }
        else
        {
            var level = snap.BatteryPercent is int pct ? pct + "%" : "level unknown";
            if (snap.OnBattery)
            {
                SourceTitle.Text = "On battery, " + level;
                SourceDetail.Text = snap.TimeRemaining is TimeSpan left
                    ? $"About {(int)left.TotalHours} h {left.Minutes} min left, as estimated by Windows."
                    : "Windows has not estimated the remaining time yet.";
            }
            else
            {
                SourceTitle.Text = "Plugged in, " + level;
                SourceDetail.Text = snap.Charging ? "Charging." : "Not charging.";
            }
            if (snap.WindowsBatterySaverOn) SourceDetail.Text += " Windows Battery Saver is on.";
        }

        ProfileTitle.Text = "LinuXperience profile right now: " + PowerProfiles.DisplayName(decision.Profile);
        ProfileReason.Text = decision.Reason;
        UpdateChart();
        UpdateFootprint();
    }

    private void UpdateChart()
    {
        var samples = _ctx.Power.History.Samples;
        var drain = _ctx.Power.History.CurrentDrain();
        var snap = _ctx.Power.Snapshot;

        if (drain is { } d)
        {
            DrainText.Text = $"Current drain: {d.PercentPerHour:0.0} +/- {2 * d.StdErr:0.0} % per hour over the last {d.Window.TotalMinutes:0} minutes. This is the whole PC, not only LinuXperience.";
        }
        else if (snap.Known && snap.HasBattery && !snap.OnBattery)
        {
            DrainText.Text = "Plugged in: there is no drain to measure.";
        }
        else if (snap.Known && snap.HasBattery)
        {
            DrainText.Text = "Collecting data. A drain rate needs at least 15 minutes on battery with this window open now and then.";
        }
        else
        {
            DrainText.Text = "No battery readings on this PC.";
        }

        if (samples.Count < 2)
        {
            HistoryLine.Points = new PointCollection();
            ChartRange.Text = "The chart fills in as readings arrive.";
            return;
        }

        var w = ChartCanvas.ActualWidth;
        var h = ChartCanvas.ActualHeight;
        if (w <= 0 || h <= 0) return;

        var lo = Math.Max(0, samples.Min(s => s.Percent) - 3);
        var hi = Math.Min(100, samples.Max(s => s.Percent) + 3);
        if (hi - lo < 10) hi = Math.Min(100, lo + 10);
        if (hi - lo < 10) lo = Math.Max(0, hi - 10);

        var t0 = samples[0].TimeUtc;
        var span = Math.Max(1.0, (samples[^1].TimeUtc - t0).TotalSeconds);
        var points = new PointCollection();
        foreach (var s in samples)
        {
            var x = (s.TimeUtc - t0).TotalSeconds / span * w;
            var y = h - (s.Percent - lo) / (double)(hi - lo) * h;
            points.Add(new Point(x, y));
        }
        HistoryLine.Points = points;
        ChartRange.Text = $"{samples[0].Percent}% to {samples[^1].Percent}% over {span / 60.0:0} minutes (scale {lo}% to {hi}%).";
    }

    private void UpdateFootprint()
    {
        var m = SelfMetricsReader.Read();
        if (m is null)
        {
            FootprintText.Text = "Could not read this process's usage.";
            return;
        }
        var cores = Environment.ProcessorCount;
        var average = SelfMetricsReader.CpuPercent(m.CpuTime, m.Uptime, cores);

        var now = DateTime.UtcNow;
        var wall = now - _lastWallUtc;
        if (wall > TimeSpan.FromSeconds(5))
        {
            _recentCpuPercent = SelfMetricsReader.CpuPercent(m.CpuTime - _lastCpu, wall, cores);
            _lastCpu = m.CpuTime;
            _lastWallUtc = now;
        }
        FootprintText.Text = $"Memory: {m.WorkingSetMb:0} MB in use ({m.PrivateMb:0} MB private). " +
                             $"CPU: {average:0.00}% average since start, {_recentCpuPercent:0.00}% over the last refresh. Threads: {m.Threads}.";
    }

    // ---------- benchmark results ----------

    private async void OnReloadReportClick(object sender, RoutedEventArgs e) => await LoadReportAsync();

    private async void ReloadReport() => await LoadReportAsync();

    private async Task LoadReportAsync()
    {
        try
        {
            ReportBox.Text = "Loading…";
            ResourceReportBox.Text = "Loading…";
            var dir = _ctx.Paths.BenchDir;
            var (battery, resources) = await Task.Run(() => (BenchFolder.LoadReport(dir), ResourceReport.LoadReport(dir)));
            ReportBox.Text = battery;
            ResourceReportBox.Text = resources;
        }
        catch (Exception ex)
        {
            _ctx.Log.Error("Could not load benchmark results", ex);
            ReportBox.Text = "Could not load results: " + ex.Message;
            ResourceReportBox.Text = ReportBox.Text;
        }
    }

    private void OnOpenFolderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_ctx.Paths.BenchDir);
            Process.Start(new ProcessStartInfo(_ctx.Paths.BenchDir) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _ctx.Log.Error("Could not open the results folder", ex);
            MessageBox.Show("Could not open the folder: " + ex.Message, "LinuXperience", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}

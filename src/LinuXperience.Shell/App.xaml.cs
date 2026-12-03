using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using LinuXperience.Core.Build;
using LinuXperience.Core.Instance;
using LinuXperience.Core.Logging;
using LinuXperience.Core.Power;
using LinuXperience.Core.Settings;
using LinuXperience.Core.Reliability;
using LinuXperience.Platform.Windows;
using Microsoft.Win32;

namespace LinuXperience.Shell;

public partial class App : Application
{
    private Mutex? _singleInstance;
    private bool _ownsMutex;
    private ShellContext? _context;
    // Not named "Main": WPF generates "public static void Main()" (the one application entry point) into App.g.cs from App.xaml,
    // and a member with the same name in this partial class fails with CS0102.
    private MainWindow? _mainWindow;
    private PowerModeChangedEventHandler? _powerHandler;
    private SessionSwitchEventHandler? _sessionHandler;
    private EventWaitHandle? _exitEvent;
    private RegisteredWaitHandle? _exitWait;
    private int _recordedPid;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // "LinuXperience.exe --stop-instance [--timeout-ms N]": used by the uninstaller. Stops only the verified instance that was started from
        // THIS executable (see InstanceStopper). Exit code 0 = stopped or not running, 4 = a process was found but could not be verified (left running), 5 = it would not stop.
        if (HasArg(e, "--stop-instance"))
        {
            Shutdown(RunStopInstance(e));
            return;
        }

        ShellContext context;
        try
        {
            context = ShellContext.Create();
        }
        catch (Exception ex)
        {
            MessageBox.Show("LinuXperience could not start: " + ex.Message, "LinuXperience",
                MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        // "LinuXperience.exe --uninstall-cleanup [--purge-data]": used by the uninstaller. Restores Windows first, then removes only what
        // LinuXperience created. Exit code 0 = everything done, 2 = Windows could not be restored (nothing else is removed), 3 = restored, but a cleanup step failed.
        if (HasArg(e, "--uninstall-cleanup"))
        {
            var cleanup = new UninstallCleanup(context.Engine, context.Paths, () => StartupRegistration.Disable(Environment.ProcessPath), TerminalLocator.FragmentDir);
            var outcome = cleanup.Run(HasArg(e, "--purge-data"));
            foreach (var step in outcome.Steps) context.Log.Info($"Cleanup: {step.Name}: {(step.Ok ? "ok" : "FAILED")} - {step.Detail}");
            Shutdown(!outcome.RestoreOk ? 2 : outcome.AllOk ? 0 : 3);
            return;
        }

        // "LinuXperience.exe --restore": no window; puts the original Windows settings back (recovery).
        if (HasArg(e, "--restore"))
        {
            var result = context.Engine.Restore();
            context.Log.Info("Command-line restore: " + result.Message);
            Shutdown(result.Success ? 0 : 2);
            return;
        }

        // "LinuXperience.exe --dock": started at sign-in; shows only the dock (no settings window).
        var dockOnly = HasArg(e, "--dock");
        if (dockOnly && !context.Settings.Dock.Enabled)
        {
            context.Settings.Dock.Enabled = true;   // a startup entry means the user wants the dock
            context.SaveSettings();
        }

        _singleInstance = new Mutex(true, @"Local\LinuXperience.Settings", out _ownsMutex);
        if (!_ownsMutex)
        {
            if (!dockOnly) MessageBox.Show("LinuXperience is already open.", "LinuXperience", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown(0);
            return;
        }

        RegisterInstance(context);
        context.Log.Info(BuildInfo.Describe());   // which kind of build produced this log (see documentation/SIGNING.md)

        DispatcherUnhandledException += (_, args) =>
        {
            context.Log.Error("Unhandled UI error", args.Exception);
            MessageBox.Show("Something went wrong: " + args.Exception.Message + "\nYour Windows settings are safe. Details are in the log file.",
                "LinuXperience", MessageBoxButton.OK, MessageBoxImage.Warning);
            args.Handled = true;
        };

        // Event-driven power awareness: Windows tells us when something changes; there is no timer here.
        _context = context;
        _powerHandler = (_, args) => Dispatcher.BeginInvoke(new Action(() => OnPowerModeChanged(args.Mode)));
        _sessionHandler = (_, args) => Dispatcher.BeginInvoke(new Action(() => OnSessionSwitch(args.Reason)));
        SystemEvents.PowerModeChanged += _powerHandler;
        SystemEvents.SessionSwitch += _sessionHandler;

        ShutdownMode = ShutdownMode.OnExplicitShutdown;   // the dock can keep running after the settings window closes
        context.Desktop = new DesktopController(context);
        if (context.Settings.Dock.Enabled) context.Desktop.Start(context.ActiveTheme());
        if (dockOnly) ShutdownIfIdle(); else ShowMainWindow();   // --dock with a dock that failed to start: nothing to keep running
    }

    private static int RunStopInstance(StartupEventArgs e)
    {
        var timeoutMs = (int)InstanceStopper.DefaultGracefulTimeout.TotalMilliseconds;
        var i = Array.FindIndex(e.Args, a => string.Equals(a, "--timeout-ms", StringComparison.OrdinalIgnoreCase));
        if (i >= 0 && i + 1 < e.Args.Length && int.TryParse(e.Args[i + 1], out var t) && t is >= 1000 and <= 60000) timeoutMs = t;

        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return 5;
        var paths = AppPaths.ForCurrentUser();
        var record = InstanceFile.Read(paths.RunDir);
        var result = new InstanceStopper(new WindowsProcessInspector(), exe).Stop(record, TimeSpan.FromMilliseconds(timeoutMs));
        try
        {
            Directory.CreateDirectory(paths.Root);
            new FileLog(paths.LogFile).Info($"Stop instance: {result.Outcome} - {result.Detail}");
        }
        catch (Exception) { /* logging must never change the outcome */ }
        if (result.Ok && record is not null) InstanceFile.Delete(paths.RunDir, record.Pid);
        return result.Outcome switch
        {
            StopOutcome.NotRunning or StopOutcome.StoppedGracefully or StopOutcome.ForceTerminated => 0,
            StopOutcome.RefusedUnverified => 4,
            _ => 5,
        };
    }

    /// <summary>Records this process (id, exe path, start time) and listens, without a thread or timer, for a request to exit.</summary>
    private void RegisterInstance(ShellContext context)
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return;
            using var self = Process.GetCurrentProcess();
            _recordedPid = Environment.ProcessId;
            InstanceFile.Write(context.Paths.RunDir, new InstanceRecord
            {
                Pid = _recordedPid,
                ExePath = exe,
                StartTimeUtc = self.StartTime.ToUniversalTime(),
                SessionId = self.SessionId,
                RecordedAtUtc = DateTimeOffset.UtcNow,
            });
            _exitEvent = new EventWaitHandle(false, EventResetMode.ManualReset, InstanceFile.ExitEventName(_recordedPid));
            _exitWait = ThreadPool.RegisterWaitForSingleObject(_exitEvent,
                (_, _) => Dispatcher.BeginInvoke(new Action(() => Shutdown())), null, Timeout.Infinite, executeOnlyOnce: true);
        }
        catch (Exception ex) { context.Log.Warn("Could not register the running instance: " + ex.Message); }
    }

    private static bool HasArg(StartupEventArgs e, string name) =>
        e.Args.Any(a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));

    public void ShowMainWindow()
    {
        if (_context is null) return;
        if (_mainWindow is { IsVisible: true })
        {
            _mainWindow.Activate();
            return;
        }
        _mainWindow = new MainWindow(_context);
        _mainWindow.Closed += (_, _) =>
        {
            _mainWindow = null;
            _context?.Desktop?.ScheduleTrim();
            ShutdownIfIdle();
        };
        _mainWindow.Show();
    }

    /// <summary>Quits when neither the settings window nor the dock is open.</summary>
    public void ShutdownIfIdle()
    {
        if (_mainWindow is null && _context?.Desktop?.IsRunning != true && _context?.Desktop?.FilesOpen != true) Shutdown();
    }

    private void OnPowerModeChanged(PowerModes mode)
    {
        if (_context is null) return;
        if (mode == PowerModes.Suspend) _context.Power.DesktopActive = false;
        else if (mode == PowerModes.Resume) _context.Power.DesktopActive = true;
        _context.Power.Refresh();   // AC/battery change, low battery, resume: one cheap read, event only if the outcome changes
    }

    private void OnSessionSwitch(SessionSwitchReason reason)
    {
        if (_context is null) return;
        switch (reason)
        {
            case SessionSwitchReason.SessionLock:
            case SessionSwitchReason.ConsoleDisconnect:
            case SessionSwitchReason.RemoteDisconnect:
                _context.Power.DesktopActive = false;   // locked or disconnected: pause animations
                break;
            case SessionSwitchReason.SessionUnlock:
            case SessionSwitchReason.ConsoleConnect:
            case SessionSwitchReason.RemoteConnect:
                _context.Power.DesktopActive = true;
                break;
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _context?.Desktop?.Shutdown();
        _exitWait?.Unregister(null);
        _exitEvent?.Dispose();
        if (_recordedPid != 0 && _context is not null) InstanceFile.Delete(_context.Paths.RunDir, _recordedPid);
        if (_powerHandler is not null) SystemEvents.PowerModeChanged -= _powerHandler;
        if (_sessionHandler is not null) SystemEvents.SessionSwitch -= _sessionHandler;
        if (_singleInstance is not null)
        {
            if (_ownsMutex) _singleInstance.ReleaseMutex();
            _singleInstance.Dispose();
        }
        base.OnExit(e);
    }
}

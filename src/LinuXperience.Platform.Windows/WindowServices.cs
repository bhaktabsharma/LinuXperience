using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using LinuXperience.Core.Dock;
using LinuXperience.Core.WindowManagement;

namespace LinuXperience.Platform.Windows;

/// <summary>Lists the windows that belong on a taskbar (like Alt+Tab does): visible, not cloaked, titled, top-level.</summary>
[SupportedOSPlatform("windows")]
public static class WindowEnumerator
{
    private static readonly HashSet<string> IgnoredClasses = new(StringComparer.Ordinal)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow", "NotifyIconOverflowWindow",
    };

    public static IReadOnlyList<RunningWindow> GetOpenWindows(int excludeProcessId)
    {
        var result = new List<RunningWindow>();
        var exeCache = new Dictionary<uint, string?>();
        NativeDock.EnumWindowsProc callback = (hwnd, _) =>
        {
            try
            {
                var w = Inspect(hwnd, excludeProcessId, exeCache);
                if (w is not null) result.Add(w);
            }
            catch (Exception) { /* one odd window must not hide the rest */ }
            return true;
        };
        NativeDock.EnumWindows(callback, IntPtr.Zero);
        GC.KeepAlive(callback);
        return result;
    }

    private static RunningWindow? Inspect(IntPtr hwnd, int excludePid, Dictionary<uint, string?> exeCache)
    {
        if (!NativeDock.IsWindowVisible(hwnd)) return null;
        var ex = NativeDock.GetWindowLong(hwnd, NativeDock.GWL_EXSTYLE);
        var isApp = (ex & NativeDock.WS_EX_APPWINDOW) != 0;
        if (((ex & NativeDock.WS_EX_TOOLWINDOW) != 0 || (ex & NativeDock.WS_EX_NOACTIVATE) != 0) && !isApp) return null;
        if (NativeDock.GetWindow(hwnd, NativeDock.GW_OWNER) != IntPtr.Zero && !isApp) return null;
        if (NativeDock.DwmGetWindowAttribute(hwnd, NativeDock.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return null;

        var len = NativeDock.GetWindowTextLength(hwnd);
        if (len <= 0) return null;
        var title = new StringBuilder(len + 1);
        NativeDock.GetWindowText(hwnd, title, title.Capacity);
        var cls = new StringBuilder(256);
        NativeDock.GetClassName(hwnd, cls, cls.Capacity);
        if (IgnoredClasses.Contains(cls.ToString())) return null;

        NativeDock.GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0 || pid == (uint)excludePid) return null;
        if (!exeCache.TryGetValue(pid, out var exe)) exeCache[pid] = exe = ExePath(pid);
        return new RunningWindow(hwnd.ToInt64(), (int)pid, exe, title.ToString());
    }

    private static string? ExePath(uint pid)
    {
        var h = NativeDock.OpenProcess(NativeDock.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024);
            var size = sb.Capacity;
            return NativeDock.QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString() : null;
        }
        finally { NativeDock.CloseHandle(h); }
    }
}

[SupportedOSPlatform("windows")]
public static class WindowControl
{
    public static long GetForeground() => NativeDock.GetForegroundWindow().ToInt64();

    public static void Activate(long hwnd)
    {
        var h = new IntPtr(hwnd);
        if (!NativeDock.IsWindow(h)) return;
        if (NativeDock.IsIconic(h)) NativeDock.ShowWindow(h, NativeDock.SW_RESTORE);
        NativeDock.SetForegroundWindow(h);
    }

    public static void Minimize(long hwnd)
    {
        var h = new IntPtr(hwnd);
        if (NativeDock.IsWindow(h)) NativeDock.ShowWindow(h, NativeDock.SW_MINIMIZE);
    }

    /// <summary>Hides a window from Alt+Tab and the taskbar (WS_EX_TOOLWINDOW). Used for the dock itself.</summary>
    public static void MakeToolWindow(IntPtr hwnd)
    {
        var ex = NativeDock.GetWindowLong(hwnd, NativeDock.GWL_EXSTYLE);
        NativeDock.SetWindowLong(hwnd, NativeDock.GWL_EXSTYLE, ex | NativeDock.WS_EX_TOOLWINDOW);
    }
}

/// <summary>Registers a window for the same top-level window notifications the Windows taskbar receives. No polling.</summary>
[SupportedOSPlatform("windows")]
public static class ShellHook
{
    /// <summary>Returns the window message id that will be sent to <paramref name="hwnd"/>, or 0 if registration failed.</summary>
    public static uint Register(IntPtr hwnd)
    {
        var msg = NativeDock.RegisterWindowMessage("SHELLHOOK");
        return msg != 0 && NativeDock.RegisterShellHookWindow(hwnd) ? msg : 0;
    }

    public static void Unregister(IntPtr hwnd) => NativeDock.DeregisterShellHookWindow(hwnd);
}

[SupportedOSPlatform("windows")]
public static class HotKeys
{
    public const uint ModAlt = 0x1, ModControl = 0x2, ModShift = 0x4, ModWin = 0x8, NoRepeat = 0x4000;
    public const int WmHotKey = 0x0312;

    public static bool Register(IntPtr hwnd, int id, uint modifiers, uint virtualKey) =>
        NativeDock.RegisterHotKey(hwnd, id, modifiers | NoRepeat, virtualKey);

    public static void Unregister(IntPtr hwnd, int id) => NativeDock.UnregisterHotKey(hwnd, id);
}

/// <summary>Taskbar-style screen space reservation (AppBar API). The Windows taskbar keeps working; ours sits beside it.</summary>
[SupportedOSPlatform("windows")]
public sealed class AppBarService
{
    public const int AbnPosChanged = 1, AbnFullScreenApp = 2;
    public uint CallbackMessage { get; } = NativeDock.RegisterWindowMessage("LinuXperience.AppBar");
    public bool IsRegistered { get; private set; }

    private static NativeDock.APPBARDATA Data(IntPtr hwnd) => new()
    {
        cbSize = (uint)Marshal.SizeOf<NativeDock.APPBARDATA>(),
        hWnd = hwnd,
    };

    public bool Register(IntPtr hwnd)
    {
        if (IsRegistered) return true;
        var d = Data(hwnd);
        d.uCallbackMessage = CallbackMessage;
        IsRegistered = NativeDock.SHAppBarMessage(NativeDock.ABM_NEW, ref d) != UIntPtr.Zero;
        return IsRegistered;
    }

    public void Unregister(IntPtr hwnd)
    {
        if (!IsRegistered) return;
        var d = Data(hwnd);
        NativeDock.SHAppBarMessage(NativeDock.ABM_REMOVE, ref d);
        IsRegistered = false;
    }

    public static PxRect PrimaryMonitor(out PxRect work)
    {
        var mon = NativeDock.MonitorFromPoint(new NativeDock.POINT { x = 0, y = 0 }, NativeDock.MONITOR_DEFAULTTOPRIMARY);
        var info = new NativeDock.MONITORINFO { cbSize = Marshal.SizeOf<NativeDock.MONITORINFO>() };
        if (!NativeDock.GetMonitorInfo(mon, ref info)) throw new InvalidOperationException("Cannot read the primary monitor.");
        work = new PxRect(info.rcWork.left, info.rcWork.top, info.rcWork.right, info.rcWork.bottom);
        return new PxRect(info.rcMonitor.left, info.rcMonitor.top, info.rcMonitor.right, info.rcMonitor.bottom);
    }

    public static double DpiScale(IntPtr hwnd)
    {
        var dpi = NativeDock.GetDpiForWindow(hwnd);
        return dpi == 0 ? 1.0 : dpi / 96.0;
    }

    /// <summary>Reserves a strip on <paramref name="edge"/> (pixels), moves the window onto it and returns the final rectangle.</summary>
    public PxRect Reserve(IntPtr hwnd, DockEdge edge, int thickness)
    {
        var monitor = PrimaryMonitor(out _);
        var d = Data(hwnd);
        d.uEdge = (uint)edge;
        var strip = DockGeometry.Strip(edge, monitor, thickness);
        d.rc = new NativeDock.RECT { left = strip.Left, top = strip.Top, right = strip.Right, bottom = strip.Bottom };
        NativeDock.SHAppBarMessage(NativeDock.ABM_QUERYPOS, ref d);
        var adjusted = DockGeometry.ApplyThickness(edge, new PxRect(d.rc.left, d.rc.top, d.rc.right, d.rc.bottom), thickness);
        d.rc = new NativeDock.RECT { left = adjusted.Left, top = adjusted.Top, right = adjusted.Right, bottom = adjusted.Bottom };
        NativeDock.SHAppBarMessage(NativeDock.ABM_SETPOS, ref d);
        MoveTo(hwnd, adjusted);
        return adjusted;
    }

    /// <summary>Overlay mode (auto-hide): no screen space is reserved, windows may use the full screen.</summary>
    public static void MoveTo(IntPtr hwnd, PxRect r) =>
        NativeDock.SetWindowPos(hwnd, NativeDock.HWND_TOPMOST, r.Left, r.Top, r.Width, r.Height, NativeDock.SWP_NOACTIVATE);

    /// <summary>Fullscreen apps: send the dock behind them, and bring it back afterwards.</summary>
    public static void SetTopmost(IntPtr hwnd, bool topmost) =>
        NativeDock.SetWindowPos(hwnd, topmost ? NativeDock.HWND_TOPMOST : NativeDock.HWND_BOTTOM, 0, 0, 0, 0,
            NativeDock.SWP_NOMOVE | NativeDock.SWP_NOSIZE | NativeDock.SWP_NOACTIVATE);
}

[SupportedOSPlatform("windows")]
public static class ShellIcons
{
    /// <summary>Icon handle (caller must call <see cref="Destroy"/>) for a file, shortcut or program; IntPtr.Zero if unavailable.</summary>
    public static IntPtr GetIconHandle(string path)
    {
        var info = new NativeDock.SHFILEINFO();
        var r = NativeDock.SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<NativeDock.SHFILEINFO>(), NativeDock.SHGFI_ICON);
        return r == IntPtr.Zero ? IntPtr.Zero : info.hIcon;
    }

    /// <summary>Fast generic icon for a file type or folder (no disk access per file). Caller must call <see cref="Destroy"/>.</summary>
    public static IntPtr GetGenericIconHandle(string extension, bool directory)
    {
        var info = new NativeDock.SHFILEINFO();
        var name = directory ? "folder" : "file" + (extension.StartsWith('.') ? extension : "." + extension);
        var attrs = directory ? 0x10u : 0x80u;   // FILE_ATTRIBUTE_DIRECTORY / FILE_ATTRIBUTE_NORMAL
        var r = NativeDock.SHGetFileInfo(name, attrs, ref info, (uint)Marshal.SizeOf<NativeDock.SHFILEINFO>(), NativeDock.SHGFI_ICON | NativeDock.SHGFI_USEFILEATTRIBUTES);
        return r == IntPtr.Zero ? IntPtr.Zero : info.hIcon;
    }

    public static void Destroy(IntPtr icon)
    {
        if (icon != IntPtr.Zero) NativeDock.DestroyIcon(icon);
    }
}

[SupportedOSPlatform("windows")]
public static class AppLauncher
{
    /// <summary>Starts a shortcut or program the way Explorer would (shortcut arguments and working folder are honoured).</summary>
    public static (bool Ok, string? Error) Launch(string path)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }
}

/// <summary>Moves the foreground window to a screen region (halves, quarters, centre, maximize) on its own monitor.</summary>
[SupportedOSPlatform("windows")]
public static class WindowMover
{
    private static readonly HashSet<string> Untouchable = new(StringComparer.Ordinal)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd",
    };

    public static bool Apply(TileAction action)
    {
        var hwnd = NativeDock.GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return false;
        var cls = new StringBuilder(256);
        NativeDock.GetClassName(hwnd, cls, cls.Capacity);
        if (Untouchable.Contains(cls.ToString())) return false;

        if (action == TileAction.Maximize)
        {
            NativeDock.ShowWindow(hwnd, NativeDock.IsZoomed(hwnd) ? NativeDock.SW_RESTORE : NativeDock.SW_MAXIMIZE);
            return true;
        }

        var monitor = NativeDock.MonitorFromWindow(hwnd, NativeDock.MONITOR_DEFAULTTONEAREST);
        var info = new NativeDock.MONITORINFO { cbSize = Marshal.SizeOf<NativeDock.MONITORINFO>() };
        if (!NativeDock.GetMonitorInfo(monitor, ref info)) return false;
        var work = new PxRect(info.rcWork.left, info.rcWork.top, info.rcWork.right, info.rcWork.bottom);

        if (NativeDock.IsZoomed(hwnd)) NativeDock.ShowWindow(hwnd, NativeDock.SW_RESTORE);   // a maximized window ignores SetWindowPos
        if (!NativeDock.GetWindowRect(hwnd, out var wr)) return false;
        var windowRect = new PxRect(wr.left, wr.top, wr.right, wr.bottom);
        var frame = windowRect;
        if (NativeDock.DwmGetWindowAttribute(hwnd, NativeDock.DWMWA_EXTENDED_FRAME_BOUNDS, out NativeDock.RECT fb, Marshal.SizeOf<NativeDock.RECT>()) == 0)
            frame = new PxRect(fb.left, fb.top, fb.right, fb.bottom);

        var target = WindowTiler.CompensateFrame(WindowTiler.Target(action, work), windowRect, frame);
        return NativeDock.SetWindowPos(hwnd, IntPtr.Zero, target.Left, target.Top, target.Width, target.Height,
            NativeDock.SWP_NOZORDER | NativeDock.SWP_NOACTIVATE);
    }
}

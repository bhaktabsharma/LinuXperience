namespace LinuXperience.Core.Dock;

/// <summary>Values match the Win32 ABE_* constants (left 0, top 1, right 2, bottom 3).</summary>
public enum DockEdge { Left = 0, Top = 1, Right = 2, Bottom = 3 }

public readonly record struct PxRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
}

public static class DockGeometry
{
    public const int PeekPx = 2;

    /// <summary>Strip thickness in device-independent pixels: icon + button padding + running indicator + margins.</summary>
    public static int ThicknessDip(int iconSize) => iconSize + 28;

    public static int ThicknessPx(int iconSize, double dpiScale) =>
        (int)Math.Round(ThicknessDip(iconSize) * (dpiScale < 1.0 ? 1.0 : dpiScale));

    public static bool IsHorizontal(DockEdge e) => e is DockEdge.Top or DockEdge.Bottom;

    /// <summary>Full-length strip along one edge of a monitor.</summary>
    public static PxRect Strip(DockEdge edge, PxRect monitor, int thickness) => ApplyThickness(edge, monitor, thickness);

    /// <summary>Re-applies the thickness to the edge-side of a rectangle (used after the shell adjusts it for other bars).</summary>
    public static PxRect ApplyThickness(DockEdge edge, PxRect rc, int thickness) => edge switch
    {
        DockEdge.Left => rc with { Right = rc.Left + thickness },
        DockEdge.Right => rc with { Left = rc.Right - thickness },
        DockEdge.Top => rc with { Bottom = rc.Top + thickness },
        _ => rc with { Top = rc.Bottom - thickness },
    };

    /// <summary>Auto-hide: shown strip, and the hidden position where only <paramref name="peek"/> pixels stay on screen.</summary>
    public static (PxRect Shown, PxRect Hidden) AutoHideRects(DockEdge edge, PxRect monitor, int thickness, int peek = PeekPx)
    {
        var shown = Strip(edge, monitor, thickness);
        var hidden = edge switch
        {
            DockEdge.Left => shown with { Right = monitor.Left + peek, Left = monitor.Left + peek - thickness },
            DockEdge.Right => shown with { Left = monitor.Right - peek, Right = monitor.Right - peek + thickness },
            DockEdge.Top => shown with { Bottom = monitor.Top + peek, Top = monitor.Top + peek - thickness },
            _ => shown with { Top = monitor.Bottom - peek, Bottom = monitor.Bottom - peek + thickness },
        };
        return (shown, hidden);
    }

    public static bool TryParseEdge(string? s, out DockEdge edge)
    {
        switch (s?.Trim().ToLowerInvariant())
        {
            case "left": edge = DockEdge.Left; return true;
            case "top": edge = DockEdge.Top; return true;
            case "right": edge = DockEdge.Right; return true;
            case "bottom": edge = DockEdge.Bottom; return true;
            default: edge = DockEdge.Bottom; return false;
        }
    }

    public static string EdgeName(DockEdge e) => e.ToString().ToLowerInvariant();
}

public enum AutoHideAction { None, Show, Hide, StartHideTimer, CancelHideTimer }

/// <summary>
/// Auto-hide without polling: pointer enter/leave events and one single-shot timer. A context menu or drag keeps the dock open.
/// </summary>
public sealed class AutoHideMachine
{
    private bool _enabled;
    private bool _pointerInside;
    private bool _held;

    public bool IsShown { get; private set; } = true;
    public int HideDelayMs { get; set; } = 600;

    public AutoHideAction SetEnabled(bool enabled)
    {
        _enabled = enabled;
        if (!enabled) { var wasHidden = !IsShown; IsShown = true; return wasHidden ? AutoHideAction.Show : AutoHideAction.CancelHideTimer; }
        return IsShown && !_pointerInside ? AutoHideAction.StartHideTimer : AutoHideAction.None;
    }

    public AutoHideAction PointerEntered()
    {
        _pointerInside = true;
        if (!_enabled) return AutoHideAction.None;
        if (!IsShown) { IsShown = true; return AutoHideAction.Show; }
        return AutoHideAction.CancelHideTimer;
    }

    public AutoHideAction PointerLeft()
    {
        _pointerInside = false;
        return _enabled && IsShown && !_held ? AutoHideAction.StartHideTimer : AutoHideAction.None;
    }

    /// <summary>True while a menu is open: the dock must not hide under it.</summary>
    public AutoHideAction SetHeld(bool held)
    {
        _held = held;
        return !held && _enabled && IsShown && !_pointerInside ? AutoHideAction.StartHideTimer : AutoHideAction.None;
    }

    public AutoHideAction TimerElapsed()
    {
        if (!_enabled || !IsShown || _pointerInside || _held) return AutoHideAction.None;
        IsShown = false;
        return AutoHideAction.Hide;
    }
}

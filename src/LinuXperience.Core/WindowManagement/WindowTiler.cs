using LinuXperience.Core.Dock;

namespace LinuXperience.Core.WindowManagement;

public enum TileAction
{
    LeftHalf, RightHalf, TopHalf, BottomHalf,
    TopLeft, TopRight, BottomLeft, BottomRight,
    Maximize, Center,
}

public static class WindowTiler
{
    /// <summary>Where the VISIBLE part of the window should go, inside a monitor's work area (the area not used by bars).</summary>
    public static PxRect Target(TileAction action, PxRect work)
    {
        var w = work.Width; var h = work.Height;
        var midX = work.Left + w / 2; var midY = work.Top + h / 2;
        return action switch
        {
            TileAction.LeftHalf => work with { Right = midX },
            TileAction.RightHalf => work with { Left = midX },
            TileAction.TopHalf => work with { Bottom = midY },
            TileAction.BottomHalf => work with { Top = midY },
            TileAction.TopLeft => new PxRect(work.Left, work.Top, midX, midY),
            TileAction.TopRight => new PxRect(midX, work.Top, work.Right, midY),
            TileAction.BottomLeft => new PxRect(work.Left, midY, midX, work.Bottom),
            TileAction.BottomRight => new PxRect(midX, midY, work.Right, work.Bottom),
            TileAction.Center => new PxRect(work.Left + w * 15 / 100, work.Top + h * 10 / 100, work.Right - w * 15 / 100, work.Bottom - h * 10 / 100),
            _ => work,
        };
    }

    /// <summary>
    /// Windows 10/11 give windows an invisible resize border. Expand the target by that border so the VISIBLE edges
    /// land exactly on the target (insets = window rectangle minus visible frame bounds).
    /// </summary>
    public static PxRect CompensateFrame(PxRect visibleTarget, PxRect windowRect, PxRect frameBounds) => new(
        visibleTarget.Left - (frameBounds.Left - windowRect.Left),
        visibleTarget.Top - (frameBounds.Top - windowRect.Top),
        visibleTarget.Right + (windowRect.Right - frameBounds.Right),
        visibleTarget.Bottom + (windowRect.Bottom - frameBounds.Bottom));
}

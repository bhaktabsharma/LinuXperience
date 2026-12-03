namespace LinuXperience.Core.WindowManagement;

public sealed record TilingKey(TileAction Action, uint VirtualKey, string Label);

/// <summary>Ctrl+Alt+key combinations. Windows' own Win+Arrow snapping is left untouched.</summary>
public static class TilingHotKeys
{
    public static readonly IReadOnlyList<TilingKey> All = new TilingKey[]
    {
        new(TileAction.LeftHalf, 0x25, "Ctrl+Alt+Left"), new(TileAction.RightHalf, 0x27, "Ctrl+Alt+Right"),
        new(TileAction.TopHalf, 0x26, "Ctrl+Alt+Up"), new(TileAction.BottomHalf, 0x28, "Ctrl+Alt+Down"),
        new(TileAction.TopLeft, 0x55, "Ctrl+Alt+U"), new(TileAction.TopRight, 0x49, "Ctrl+Alt+I"),
        new(TileAction.BottomLeft, 0x4A, "Ctrl+Alt+J"), new(TileAction.BottomRight, 0x4B, "Ctrl+Alt+K"),
        new(TileAction.Maximize, 0x0D, "Ctrl+Alt+Enter"), new(TileAction.Center, 0x43, "Ctrl+Alt+C"),
    };
}

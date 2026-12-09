namespace PCDynamicIsland.Core;

/// <summary>A rectangle in screen pixels.</summary>
public readonly record struct PixelBox(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
    public bool Contains(int x, int y) => x >= Left && x < Right && y >= Top && y < Bottom;
    public bool Contains(PixelBox o) => o.Left >= Left && o.Top >= Top && o.Right <= Right && o.Bottom <= Bottom;
}

/// <summary>Keeps the mouse on the game's screen when there is more than one. Pure decisions.</summary>
public static class CursorGuard
{
    /// <summary>Whether the mouse should be held now: only for a game that fills its screen (a windowed game leaves the other screen open
    /// to you), and not after you let it go yourself.</summary>
    public static bool Wanted(bool enabled, int screens, bool gameInFront, bool fillsScreen, bool letGo) =>
        enabled && screens > 1 && gameInFront && fillsScreen && !letGo;

    /// <summary>With the limit it has now the mouse can still leave the game's screen (a game already holding it tighter is left alone).</summary>
    public static bool Leaks(PixelBox limit, PixelBox screen) => !screen.Contains(limit);
}

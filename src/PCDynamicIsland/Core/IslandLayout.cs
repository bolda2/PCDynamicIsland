using System;

namespace PCDynamicIsland.Core;

/// <summary>Where the island rests. Bottom positions sit just above the taskbar and expand upward.</summary>
public enum IslandPosition { BottomRight, BottomLeft, BottomCenter, TopRight, TopLeft, TopCenter }

/// <summary>Pure placement maths (pixels): anchors the window to a corner / edge of the monitor's work area.</summary>
public static class IslandPlacement
{
    public const double EdgeMargin = 12, BottomGap = 10, TopGap = 6;

    public static bool IsBottom(IslandPosition p) => p is IslandPosition.BottomRight or IslandPosition.BottomLeft or IslandPosition.BottomCenter;
    /// <summary>-1 left, 0 centre, +1 right.</summary>
    public static int Horizontal(IslandPosition p) => p switch
    {
        IslandPosition.BottomRight or IslandPosition.TopRight => 1,
        IslandPosition.BottomLeft or IslandPosition.TopLeft => -1,
        _ => 0
    };

    /// <summary>Where a small window that belongs to the island (the quick note box, the prediction picker) goes, in the same units as the
    /// island's own rectangle: on the island's open side (above a bottom island, below a top one; the other side when there is no room),
    /// lined up with the island's near edge (right island: right edges, left island: left edges) or its middle, and inside the work area.
    /// <paramref name="gap"/> is the space between them (negative: they overlap, for a window that carries its own shadow margin).</summary>
    public static (double Left, double Top) Popup(double pillL, double pillT, double pillR, double pillB, double w, double h,
        double workL, double workT, double workR, double workB, bool bottom, int hz, double gap, double outset = 0)
    {
        double left = hz < 0 ? pillL - outset : hz > 0 ? pillR - w + outset : (pillL + pillR) / 2 - w / 2;
        double top = bottom ? pillT - h - gap : pillB + gap;
        if (bottom && top < workT) top = pillB + gap;                       // no room above: open below
        else if (!bottom && top + h > workB) top = pillT - h - gap;         // no room below: open above
        if (workR > workL && workB > workT)
        {
            left = Math.Clamp(left, workL + 4, Math.Max(workL + 4, workR - w - 4));
            top = Math.Clamp(top, workT + 4, Math.Max(workT + 4, workB - h - 4));
        }
        return (left, top);
    }

    public static bool IsCorner(IslandPosition p) => p is IslandPosition.BottomRight or IslandPosition.BottomLeft or IslandPosition.TopRight or IslandPosition.TopLeft;

    /// <summary>The corner light: the window sits flush in the work area's corner (no margin), so the L of light hugs the screen's corner.</summary>
    public static (int X, int Y) PlaceCorner(IslandPosition p, int wL, int wT, int wR, int wB, int w, int h) =>
        (Horizontal(p) < 0 ? wL : wR - w, IsBottom(p) ? wB - h : wT);

    /// <summary>Where the island's middle sits on the right-edge dock, as a share of the work area's height.</summary>
    public const double DockFrac = 0.38;

    /// <summary>Right-edge dock: the window is flush with the right edge of the work area and its vertical middle (<paramref name="mid"/> px
    /// below its top) is at <paramref name="frac"/> of the work area's height, plus the dragged offset; it never leaves the work area.</summary>
    public static (int X, int Y) PlaceDock(int wL, int wT, int wR, int wB, int w, int h, double mid, double frac, double offY)
    {
        double y = wT + (wB - wT) * Math.Clamp(frac, 0, 1) - mid + offY;
        y = Math.Clamp(y, wT, Math.Max(wT, wB - h));
        return (wR - w, (int)Math.Round(y));
    }

    /// <summary>Top-left pixel of a <paramref name="w"/> x <paramref name="h"/> window for the position (offsets in DIPs, scaled by <paramref name="ms"/>).</summary>
    public static (int X, int Y) Place(IslandPosition p, int bL, int bT, int bR, int bB, int wL, int wT, int wR, int wB,
        int w, int h, double ms, bool dockTop, double offX, double offY)
    {
        int hz = Horizontal(p);
        double x = hz < 0 ? wL + EdgeMargin * ms : hz > 0 ? wR - EdgeMargin * ms - w : (bL + bR) / 2.0 - w / 2.0;
        double y = IsBottom(p) ? wB - BottomGap * ms - h : (dockTop && hz == 0 ? bT : Math.Max(bT, wT) + TopGap * ms);
        return ((int)Math.Round(x + offX * ms), (int)Math.Round(y + offY * ms));
    }
}

/// <summary>
/// Size rules of the adaptive island. Compact width follows what is actually shown (media art + visualizer, focus badge, battery chip, network chip)
/// so several activities sit side by side without overlapping; widget cards get a width from their content instead of one fixed size.
/// The compact width is derived from the MEASURED width of the chip row (done by the window); the widget width is an estimate (text may
/// ellipsize slightly if the estimate is low). Pure maths, no WPF.
/// </summary>
public static class IslandLayout
{
    public const double IdleWidth = 84, IdleHeight = 26, ActiveHeight = 28, MaxCompactWidth = 300;
    /// <summary>Space taken by the album art (margin + art) on the left and the visualizer on the right of the compact pill.</summary>
    public const double MediaSides = 28 + 26, SidePad = 10, ChipGap = 6, MediaMinWidth = 120, ChipsMinWidth = 92;
    public const double WidgetMinWidth = 320, WidgetMaxWidth = 460, MediaWidth = 420;

    /// <summary>Compact pill size. <paramref name="chipsWidth"/> = measured width of the visible chips (0 = none).</summary>
    public static (double Width, double Height) Compact(bool hasMedia, double chipsWidth)
    {
        bool chips = chipsWidth > 0.5;
        if (!hasMedia && !chips) return (IdleWidth, IdleHeight);
        double w = hasMedia
            ? Math.Max(MediaMinWidth, MediaSides + (chips ? chipsWidth + 2 * ChipGap : 0))
            : Math.Max(ChipsMinWidth, chipsWidth + 2 * SidePad);
        return (Math.Min(Math.Ceiling(w), MaxCompactWidth), ActiveHeight);
    }

    /// <summary>Estimated width of a text of <paramref name="chars"/> characters at <paramref name="fontSize"/> (average glyph ~0.56 em, slightly generous).</summary>
    public static double TextWidth(int chars, double fontSize) => chars * fontSize * 0.58;

    /// <summary>Widget card width from its content: icon column + the wider of title/subtitle + action buttons (or the two speed readouts).</summary>
    public static double WidgetWidth(string title, string subtitle, string action1, string action2, bool hasSpeeds, bool hasTrail = false)
    {
        // the network card's small line sits to the right of its second line of text: it needs its own room
        double text = Math.Max(hasSpeeds ? 250 : TextWidth(title?.Length ?? 0, 16), TextWidth(subtitle?.Length ?? 0, 12) + (hasTrail ? 86 : 0));
        double buttons = 0;
        foreach (var a in new[] { action1, action2 })
            if (!string.IsNullOrEmpty(a)) buttons += TextWidth(a.Length, 12) + 30 + 6;
        double w = 36 + 54 + text + (buttons > 0 ? buttons + 8 : 0);
        return Math.Clamp(Math.Ceiling(w), WidgetMinWidth, WidgetMaxWidth);
    }
}

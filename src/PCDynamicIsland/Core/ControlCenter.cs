using System;

namespace PCDynamicIsland.Core;

/// <summary>Everything the control center shows. null radios / brightness = not available on this PC.</summary>
public sealed record ControlState(double Volume, bool Muted, string Device, int? Brightness, bool? Wifi, string Network, bool? Bluetooth,
    bool FocusRunning, string FocusText, bool Quiet);

/// <summary>The pull-down gesture and small rules of the control center. Pure logic.</summary>
public static class ControlCenter
{
    /// <summary>How far (DIPs) the island must be pulled toward the screen's centre to open the control center.</summary>
    public const double OpenAt = 34;

    /// <summary>Pull distance toward the centre: down for islands at the top, up for islands at the bottom.</summary>
    public static double Pull(double dx, double dy, bool bottom) => bottom ? -dy : dy;

    /// <summary>A pull starts when the movement is mostly toward the centre (otherwise it's a normal drag of the island).</summary>
    public static bool IsPull(double dx, double dy, bool bottom)
    {
        double p = Pull(dx, dy, bottom);
        return p > 6 && p > Math.Abs(dx) * 1.1;
    }

    /// <summary>Rubber band: the island stretches with the pull but ever less, like pulling something elastic (0 .. 0.55).</summary>
    public static double Stretch(double pull) => pull <= 0 ? 0 : 0.55 * (1 - Math.Exp(-pull / 70));

    /// <summary>Volume / brightness step for the mouse wheel over a slider.</summary>
    public static double Wheel(double value, int delta) => Math.Clamp(value + (delta > 0 ? 0.05 : -0.05), 0, 1);

    /// <summary>The volume glyph for a level (Segoe Fluent): muted, low, mid, high.</summary>
    public static string VolumeGlyph(double level, bool muted) =>
        muted || level <= 0.001 ? "" : level < 0.34 ? "" : level < 0.67 ? "" : "";

    /// <summary>The label under a radio tile: the network name when connected, "Off", or "Not available".</summary>
    public static string RadioLabel(bool? on, string name, string fallback) =>
        on == null ? "Not available" : on == false ? "Off" : name.Length > 0 ? name : fallback;
}

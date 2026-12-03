namespace PCDynamicIsland.Views;

/// <summary>Per-frame drawing runs on the screen's render clock but at most 60 times a second: silky on any monitor, and a 144-260 Hz
/// screen doesn't multiply the cost of the layered window.</summary>
public static class FrameGate
{
    /// <summary>Minimum gap between two drawn frames (a hair under 1/60 s so a 60 Hz clock never skips a beat).</summary>
    public const double MinMs = 1000.0 / 60 - 1.5;
}

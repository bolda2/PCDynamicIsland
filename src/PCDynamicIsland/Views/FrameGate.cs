using System;

namespace PCDynamicIsland.Views;

/// <summary>Per-frame drawing runs on the screen's render clock, paced to the monitor: 60 Hz screens get 60 fps, a 120-165 Hz screen gets
/// up to 120 fps while plugged in (60 on battery or with reduced effects), so the layered window never costs more than it gives.</summary>
public static class FrameGate
{
    /// <summary>Minimum gap between two drawn frames (a hair under one frame so the render clock never skips a beat).</summary>
    public static double MinMs { get; private set; } = 1000.0 / 60 - 1.5;
    public static int Fps { get; private set; } = 60;

    /// <summary>Gap for small, frequent motion (rolling digits, music bars, live dots): never above 60 fps. Only the island's own
    /// open / close springs use the screen's full rate; on a 144-240 Hz screen the rest would cost 2-4x the CPU for no visible gain.</summary>
    public static double SoftMinMs => Math.Max(MinMs, 1000.0 / 60 - 1.5);

    /// <summary>Gap for ambient motion that runs all day (the music bars, the veins flaring with the bass, the glow): 30 fps. The eye can't tell
    /// on a pill a few dozen pixels across, and every frame of a layered window is a copy of the window to the desktop.</summary>
    public static double AmbientMinMs => Math.Max(SoftMinMs, 1000.0 / 30 - 1.5);

    public static void Configure(int refreshHz, bool matchScreen, bool saving)
    {
        Fps = PCDynamicIsland.Core.ScreenAdapt.TargetFps(refreshHz, matchScreen, saving);
        MinMs = 1000.0 / Fps - 1.5;
    }
}

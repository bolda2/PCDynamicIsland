using System;

namespace PCDynamicIsland.Core;

/// <summary>Monitors report brightness in their own range (often 0-100, sometimes e.g. 0-255). The UI always works in percent.</summary>
public static class BrightnessLogic
{
    public static int ToPercent(uint raw, uint min, uint max)
    {
        if (max <= min) return 0;
        double p = (Math.Clamp(raw, min, max) - (double)min) / (max - min) * 100.0;
        return (int)Math.Round(p, MidpointRounding.AwayFromZero);
    }

    public static uint FromPercent(int percent, uint min, uint max)
    {
        if (max <= min) return min;
        double v = min + Math.Clamp(percent, 0, 100) / 100.0 * (max - min);
        return (uint)Math.Round(v, MidpointRounding.AwayFromZero);
    }

    /// <summary>Next percent after a +/- step, snapped to the step grid so repeated presses land on 10, 20, 30... and clamped to 0..100.</summary>
    public static int Step(int currentPercent, int delta, int step)
    {
        step = Math.Clamp(step, 1, 50);
        int target = currentPercent + delta;
        if (delta > 0) target = (int)(Math.Floor(currentPercent / (double)step) + 1) * step;
        else if (delta < 0) target = (int)(Math.Ceiling(currentPercent / (double)step) - 1) * step;
        return Math.Clamp(target, 0, 100);
    }
}

using System;
using System.Collections.Generic;

namespace PCDynamicIsland.Core;

/// <summary>How the marble's gold veins light up: a notification's quick flash, a goal's long glow, a charging breath, a light that
/// travels along the veins when a download is done, or three quick beats before a corner or a penalty.</summary>
public enum VeinPulse { Flash, Goal, Breathe, Sweep, Danger }

/// <summary>The timing of each pulse (how lit the veins are over time) and the colour a goal lights them in. Pure.</summary>
public static class VeinGlowPlan
{
    /// <summary>(milliseconds, opacity of the lit veins) keyframes: a pulse starts and ends dark, never goes above 1, and its times only grow.</summary>
    public static IReadOnlyList<(double Ms, double Opacity)> Keyframes(VeinPulse kind) => kind switch
    {
        VeinPulse.Flash => new[] { (0.0, 0.0), (160.0, 1.0), (1900.0, 0.0) },
        VeinPulse.Goal => new[] { (0.0, 0.0), (260.0, 1.0), (1700.0, 0.92), (4300.0, 0.0) },
        VeinPulse.Breathe => Breaths(3),
        VeinPulse.Danger => new[] { (0.0, 0.0), (130.0, 1.0), (420.0, 0.12), (550.0, 1.0), (840.0, 0.12), (970.0, 1.0), (1700.0, 0.0) },
        _ => new[] { (0.0, 0.0), (180.0, 1.0), (1300.0, 1.0), (1700.0, 0.0) },      // Sweep: the veins stay lit while the light travels
    };

    public static double Duration(VeinPulse kind) { var k = Keyframes(kind); return k[^1].Ms; }

    // slow breaths of 1.7 s, the same rhythm as Smart Glow's charging breath
    private static (double, double)[] Breaths(int n)
    {
        var list = new List<(double, double)> { (0.0, 0.0) };
        for (int i = 0; i < n; i++)
        {
            list.Add((i * 1700.0 + 850, 0.9));
            list.Add(((i + 1) * 1700.0, i == n - 1 ? 0.0 : 0.15));
        }
        return list.ToArray();
    }

    /// <summary>The colour the veins light in for a team's goal: the team's own colour; a near-black kit lifted so it shows on the stone; an
    /// all-white kit in gold (white light would vanish among the gold veins).</summary>
    public static uint GoalArgb(uint team)
    {
        if (StatLook.Luma(team) > 0.82 && StatLook.IsNeutral(team)) return 0xFFF2CE6B;
        if (StatLook.Luma(team) < 0.16) return CardColors.Light(team, 0.45);
        return 0xFF000000 | (team & 0x00FFFFFF);
    }
}

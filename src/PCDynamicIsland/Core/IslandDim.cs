using System;

namespace PCDynamicIsland.Core;

/// <summary>
/// How much the island is dimmed: the calm look (the resting pill while nothing plays or the song is paused) and the night dim multiply.
/// The island is darkened by a black veil inside it instead of being faded, so it always stays solid (never see-through) and readable. Pure.
/// </summary>
public static class IslandDim
{
    /// <summary>Brightness of the resting pill under the calm look (1 = full): idle 0.62, with chips (score, speed) 0.85, paused 0.85, playing 1.</summary>
    public static double Calm(bool hasSession, bool playing, bool chips) => !hasSession ? (chips ? 0.85 : 0.62) : playing ? 1.0 : 0.85;

    /// <summary>The veil's strength (0 = none, at most 0.7) for the brightness the calm look and the night dim ask for together.</summary>
    public static double Veil(double calm, double night) => Math.Clamp(1 - calm * night, 0, 0.7);
}

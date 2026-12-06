using System;

namespace PCDynamicIsland.Core;

/// <summary>
/// How numbers and their units are drawn next to ordinary words: the number a size bigger, bold and a shade brighter (darker on a light
/// body), the unit smaller and quieter. Pure data and colour maths; the views apply it.
/// </summary>
public static class StatLook
{
    /// <summary>Numbers are drawn this much bigger than the words around them.</summary>
    public const double NumberScale = 1.14;
    /// <summary>Units ("%", "PM", "MB/s") are drawn this much smaller.</summary>
    public const double UnitScale = 0.80;
    /// <summary>The unit keeps this share of its text colour's opacity, but never falls below <see cref="UnitFloor"/> (a unit of faint text must stay readable).</summary>
    public const double UnitOpacity = 0.66;
    public const uint UnitFloor = 0x70;

    /// <summary>The colour numbers get, from the colour of the words: near-white text becomes whiter, coloured text only a little lighter
    /// (a green battery stays green), dark text on a light body darker. Translucent text (a dimmed line) becomes mostly opaque.</summary>
    public static uint Number(uint argb)
    {
        uint a0 = argb >> 24;
        uint a = (uint)Math.Round(a0 + (255 - a0) * 0.8) << 24;
        if (Luma(argb) < 0.45) return a | (Mix(argb, 0, 0.45) & 0x00FFFFFF);
        return a | (CardColors.Light(argb, Saturation(argb) < 0.25 ? 0.6 : 0.3) & 0x00FFFFFF);
    }

    /// <summary>The colour units get: the words' colour, quieter.</summary>
    public static uint Unit(uint argb)
    {
        uint a0 = argb >> 24;
        uint a = (uint)Math.Round(a0 * UnitOpacity);
        a = Math.Max(a, Math.Min(a0, UnitFloor));
        return (a << 24) | (argb & 0x00FFFFFF);
    }

    /// <summary>True for white, grey and the warm whites (champagne): colours with hardly any saturation. A battery's green or a live
    /// minute's red is not, and keeps its colour when numbers turn gold.</summary>
    public static bool IsNeutral(uint argb) => Saturation(argb) < 0.30;

    public static double Luma(uint argb) => (0.2126 * ((argb >> 16) & 0xFF) + 0.7152 * ((argb >> 8) & 0xFF) + 0.0722 * (argb & 0xFF)) / 255;

    private static double Saturation(uint argb)
    {
        int r = (int)((argb >> 16) & 0xFF), g = (int)((argb >> 8) & 0xFF), b = (int)(argb & 0xFF);
        int hi = Math.Max(r, Math.Max(g, b)), lo = Math.Min(r, Math.Min(g, b));
        return hi == 0 ? 0 : (hi - lo) / (double)hi;
    }

    /// <summary>The colour mixed toward a grey level (0 = black) by <paramref name="t"/>.</summary>
    private static uint Mix(uint argb, int toward, double t)
    {
        byte M(int shift) => (byte)Math.Round(((argb >> shift) & 0xFF) + (toward - (int)((argb >> shift) & 0xFF)) * t);
        return 0xFF000000 | ((uint)M(16) << 16) | ((uint)M(8) << 8) | M(0);
    }
}

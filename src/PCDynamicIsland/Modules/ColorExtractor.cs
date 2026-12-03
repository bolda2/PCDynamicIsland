using System;
using System.Collections.Concurrent;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PCDynamicIsland.Modules;

/// <summary>Picks a vivid, readable accent colour from album art. Results cached per artwork hash.</summary>
public static class ColorExtractor
{
    private static readonly ConcurrentDictionary<string, Color> Cache = new();

    public static Color Extract(BitmapSource bmp, string cacheKey)
    {
        if (Cache.TryGetValue(cacheKey, out var hit)) return hit;

        var fmt = new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0);
        int w = fmt.PixelWidth, h = fmt.PixelHeight, stride = w * 4;
        var px = new byte[stride * h];
        fmt.CopyPixels(px, stride, 0);

        const int Buckets = 24;
        var wt = new double[Buckets]; var rs = new double[Buckets]; var gs = new double[Buckets]; var bs = new double[Buckets];
        double total = 0, avgV = 0; int n = 0;
        for (int y = 0; y < h; y += 3)
        for (int x = 0; x < w; x += 3)
        {
            int i = y * stride + x * 4;
            if (px[i + 3] < 128) continue;
            double b = px[i] / 255.0, g = px[i + 1] / 255.0, r = px[i + 2] / 255.0;
            RgbToHsv(r, g, b, out double hue, out double s, out double v);
            avgV += v; n++;
            if (v < 0.18) continue;                       // ignore near-black
            double weight = (0.15 + s) * (0.3 + v);
            int k = (int)(hue / 360.0 * Buckets) % Buckets;
            wt[k] += weight; rs[k] += r * weight; gs[k] += g * weight; bs[k] += b * weight; total += weight;
        }

        Color result;
        if (total < 1e-6 || n == 0)
        {
            result = Color.FromRgb(0xD0, 0xD0, 0xD5);
        }
        else
        {
            int best = 0;
            for (int k = 1; k < Buckets; k++) if (wt[k] > wt[best]) best = k;
            double r = rs[best] / wt[best], g = gs[best] / wt[best], b = bs[best] / wt[best];
            RgbToHsv(r, g, b, out double hue, out double s, out double v);
            if (s > 0.15) s = Math.Clamp(s, 0.35, 0.72);   // colourful but soft: fully saturated hues look neon on a black pill
            v = Math.Clamp(v, 0.78, 0.92);                  // readable on black without glaring white-hot highlights
            HsvToRgb(hue, s, v, out r, out g, out b);
            result = Color.FromRgb((byte)(r * 255), (byte)(g * 255), (byte)(b * 255));
        }

        if (Cache.Count > 64) Cache.Clear();
        Cache[cacheKey] = result;
        return result;
    }

    private static void RgbToHsv(double r, double g, double b, out double h, out double s, out double v)
    {
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        v = max; s = max <= 0 ? 0 : d / max;
        if (d <= 0) h = 0;
        else if (max == r) h = 60 * (((g - b) / d) % 6);
        else if (max == g) h = 60 * (((b - r) / d) + 2);
        else h = 60 * (((r - g) / d) + 4);
        if (h < 0) h += 360;
    }

    private static void HsvToRgb(double h, double s, double v, out double r, out double g, out double b)
    {
        double c = v * s, x = c * (1 - Math.Abs((h / 60.0) % 2 - 1)), m = v - c;
        (double r1, double g1, double b1) = h switch
        {
            < 60 => (c, x, 0.0), < 120 => (x, c, 0.0), < 180 => (0.0, c, x),
            < 240 => (0.0, x, c), < 300 => (x, 0.0, c), _ => (c, 0.0, x)
        };
        r = r1 + m; g = g1 + m; b = b1 + m;
    }
}

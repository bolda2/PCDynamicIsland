using System;
using System.Collections.Generic;
using System.Linq;

namespace PCDynamicIsland.Core;

/// <summary>One vein running out of the island across the screen: its points, how far each is from where it left the island (so the
/// whole network grows outward at one speed), and its thickness at the root.</summary>
public sealed record ScreenVein((double X, double Y)[] Points, double[] Dist, double Width);

/// <summary>The marble's veins breaking out of the island over the screen (your team's goal). Pure: the same seed, the same veins.</summary>
public static class ScreenVeins
{
    /// <summary>Six veins from the island's ends and underside to the edges of the screen, branching as they go.</summary>
    public static List<ScreenVein> Grow(double width, double height, double ix, double iy, double iw, double ih, int seed)
    {
        var rnd = new Random(seed);
        var res = new List<ScreenVein>();
        // where each leaves the island and its heading (degrees, screen coordinates: 90 is straight down)
        var roots = new (double X, double Y, double Deg, double W)[]
        {
            (ix + 4, iy + ih * 0.5, 176, 7.4), (ix + iw * 0.16, iy + ih - 4, 143, 6.2), (ix + iw * 0.4, iy + ih - 2, 104, 5),
            (ix + iw * 0.6, iy + ih - 2, 74, 5), (ix + iw * 0.84, iy + ih - 4, 37, 6.2), (ix + iw - 4, iy + ih * 0.5, 4, 7.4),
        };
        double reach = Math.Sqrt(width * width + height * height) * 0.62;
        foreach (var (x, y, deg, w) in roots)
            Walk(rnd, res, x, y, deg * Math.PI / 180, 0, reach * (0.75 + rnd.NextDouble() * 0.35), w, 0, width, height);
        return res;
    }

    private static void Walk(Random rnd, List<ScreenVein> res, double x, double y, double heading, double dist0, double length, double w, int depth, double width, double height)
    {
        const double step = 13;
        var pts = new List<(double, double)> { (x, y) };
        var d = new List<double> { dist0 };
        double a = heading, dist = dist0, bend = 0;
        int until = 3 + rnd.Next(6);
        for (double walked = 0; walked < length; walked += step)
        {
            bend = bend * 0.78 + (rnd.NextDouble() - 0.5) * 0.3;      // long soft bends, like a vein in stone
            a += bend + (rnd.NextDouble() - 0.5) * 0.14;
            a += (heading - a) * 0.14;                        // it wanders but keeps going its way
            x += Math.Cos(a) * step; y += Math.Sin(a) * step; dist += step;
            pts.Add((x, y)); d.Add(dist);
            if (x < -30 || x > width + 30 || y < -30 || y > height + 30) break;
            if (depth < 2 && w > 1.3 && --until <= 0)
            {
                until = 5 + rnd.Next(7);
                double turn = (rnd.NextDouble() < 0.5 ? -1 : 1) * (0.55 + rnd.NextDouble() * 0.55);
                Walk(rnd, res, x, y, a + turn, dist, (length - walked) * (0.22 + rnd.NextDouble() * 0.25), w * 0.5, depth + 1, width, height);
            }
        }
        res.Add(new ScreenVein(pts.ToArray(), d.ToArray(), w));
    }

    /// <summary>How far the furthest vein reaches (the growth speed is set from it).</summary>
    public static double Reach(IEnumerable<ScreenVein> veins) => veins.Select(v => v.Dist[^1]).DefaultIfEmpty(1).Max();
}

/// <summary>A speck of gold thrown out of the island when something finishes.</summary>
public readonly record struct Speck(double X, double Y, double Vx, double Vy, double Size, double Delay, double Phase, bool Glint);

/// <summary>The burst of gold dust: where each speck is at a moment. Pure.</summary>
public static class GoldDust
{
    public const double Life = 2.1;

    public static List<Speck> Burst(double ix, double iy, double iw, double ih, int count, int seed)
    {
        var rnd = new Random(seed);
        var res = new List<Speck>(count);
        for (int i = 0; i < count; i++)
        {
            // from the island's rim: along the bottom and the two ends
            double side = rnd.NextDouble();
            double x = side < 0.6 ? ix + rnd.NextDouble() * iw : side < 0.8 ? ix : ix + iw;
            double y = side < 0.6 ? iy + ih : iy + rnd.NextDouble() * ih;
            double angle = Math.Atan2(y - (iy + ih / 2), x - (ix + iw / 2)) + (rnd.NextDouble() - 0.5) * 1.3;
            double speed = 90 + rnd.NextDouble() * 360;
            res.Add(new Speck(x, y, Math.Cos(angle) * speed, Math.Sin(angle) * speed - 40, 1.1 + rnd.NextDouble() * 2.5,
                rnd.NextDouble() * 0.28, rnd.NextDouble() * 6.28, rnd.NextDouble() < 0.14));
        }
        return res;
    }

    /// <summary>Position, opacity and size at <paramref name="t"/> seconds into the burst; opacity 0 before it leaves and after it fades.</summary>
    public static (double X, double Y, double Alpha, double Size) At(Speck s, double t)
    {
        double u = t - s.Delay;
        if (u <= 0 || u >= Life - 0.3) return (s.X, s.Y, 0, s.Size);
        double drag = (1 - Math.Exp(-u * 2.4)) / 2.4;                 // it slows in the air, then drifts down
        double x = s.X + s.Vx * drag + Math.Sin(u * 3 + s.Phase) * 5 * u, y = s.Y + s.Vy * drag + 62 * u * u;
        double fade = Math.Min(1, u * 8) * Math.Clamp((Life - 0.3 - u) / 0.8, 0, 1);
        double twinkle = 0.68 + 0.32 * Math.Sin(u * 17 + s.Phase);
        return (x, y, fade * twinkle, s.Size * (1 - 0.35 * u / Life));
    }
}

/// <summary>The island's night sky: from midnight to dawn the gold veins turn into trails of stars. Pure.</summary>
public static class Galaxy
{
    /// <summary>Midnight until dawn (05:30).</summary>
    public static bool IsNight(DateTime now) => now.Hour < 5 || (now.Hour == 5 && now.Minute < 30);

    public readonly record struct Star(double X, double Y, double R, double Alpha, uint Argb, bool Bright);

    /// <summary>Stars strung along the slab's gold veins, a field of faint ones everywhere, and a few bright ones.</summary>
    public static List<Star> Sky(IReadOnlyList<MarbleVein> slab, int seed = 4)
    {
        var rnd = new Random(seed);
        var res = new List<Star>();
        uint[] tints = { 0xFFFFFFFF, 0xFFCFE0FF, 0xFFFFF0CE, 0xFFF2CE6B };
        foreach (var v in slab.Where(v => v.Gold))
        {
            int n = v.Core.Length / 2;
            double walked = 0, next = rnd.NextDouble() * 5;
            for (int i = 1; i < n; i++)
            {
                // the vein's centre line is halfway between its two sides
                var a = v.Core[i]; var b = v.Core[v.Core.Length - 1 - i];
                var pa = v.Core[i - 1]; var pb = v.Core[v.Core.Length - i];
                double cx = (a.X + b.X) / 2, cy = (a.Y + b.Y) / 2, px = (pa.X + pb.X) / 2, py = (pa.Y + pb.Y) / 2;
                walked += Math.Sqrt((cx - px) * (cx - px) + (cy - py) * (cy - py));
                if (walked < next) continue;
                walked = 0; next = 2.6 + rnd.NextDouble() * 5.5;
                double jx = (rnd.NextDouble() - 0.5) * 5, jy = (rnd.NextDouble() - 0.5) * 5;
                res.Add(new Star(cx + jx, cy + jy, 0.35 + Math.Pow(rnd.NextDouble(), 3) * 1.15, Math.Min(1, v.Alpha + 0.2 + rnd.NextDouble() * 0.35), tints[rnd.Next(tints.Length)], false));
            }
        }
        for (int i = 0; i < 330; i++)
            res.Add(new Star(rnd.NextDouble() * Marble.Width, rnd.NextDouble() * Marble.Height, 0.25 + Math.Pow(rnd.NextDouble(), 4) * 0.9, 0.18 + rnd.NextDouble() * 0.45, tints[rnd.Next(3)], false));
        // the bright ones twinkle; a few of them sit in the strip the resting pill shows
        for (int i = 0; i < 34; i++)
            res.Add(new Star(i < 8 ? Marble.Width / 2 - 100 + rnd.NextDouble() * 200 : rnd.NextDouble() * Marble.Width, i < 8 ? 2 + rnd.NextDouble() * 24 : rnd.NextDouble() * Marble.Height,
                0.8 + rnd.NextDouble() * 0.8, 0.75 + rnd.NextDouble() * 0.25, tints[rnd.Next(tints.Length)], true));
        return res;
    }
}

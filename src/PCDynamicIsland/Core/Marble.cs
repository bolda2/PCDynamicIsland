using System;
using System.Collections.Generic;

namespace PCDynamicIsland.Core;

/// <summary>
/// One vein of the marble as filled outlines: <see cref="Core"/> is the vein itself (widest in its middle, hair-thin at its ends) and
/// <see cref="Bleed"/> a wider, much fainter band around it where the colour soaks into the stone.
/// </summary>
public sealed record MarbleVein((double X, double Y)[] Core, (double X, double Y)[] Bleed, double Alpha, bool Gold);

/// <summary>
/// The black marble behind the island: one fixed slab that the island is a window onto. Its top centre sits at the island's top centre,
/// so the resting pill shows a strip of it, a big card shows more, and nothing moves while the island grows. Gold veins that wander and
/// branch, and a few faint white hairlines like real black marble. The same slab every time (seeded). Pure.
/// </summary>
public static class Marble
{
    public const double Width = 520, Height = 440;

    public static IReadOnlyList<MarbleVein> Slab(int seed = 11)
    {
        var rnd = new Random(seed);
        var res = new List<MarbleVein>();
        // the main veins: one across the top (through the resting pill), one down from the top right, a faint one low on the right
        var mains = new (Pt[] P, double Half, double Alpha)[]
        {
            (new Pt[] { new(-10, 10), new(160, -2), new(300, 14), new(530, 120) }, 0.85, 0.66),
            (new Pt[] { new(364, -10), new(330, 120), new(150, 230), new(62, 450) }, 0.72, 0.52),
            (new Pt[] { new(530, 170), new(420, 240), new(380, 330), new(250, 450) }, 0.55, 0.34),
        };
        foreach (var (p, half, alpha) in mains)
        {
            var line = Wander(Bezier(p, 110), rnd, 7);
            res.Add(Vein(line, half, alpha, true, rnd));
            // branches leave the vein at a slant and wander off; some of them split once more
            int count = 2 + rnd.Next(2);
            for (int b = 0; b < count; b++)
            {
                var (start, dir) = At(line, 0.18 + 0.66 * (b + 0.2 + rnd.NextDouble() * 0.6) / count);
                double turn = (b % 2 == 0 ? 1 : -1) * (25 + rnd.NextDouble() * 25) * Math.PI / 180;
                double len = (45 + rnd.NextDouble() * 75) * half;
                var branch = Wander(Arc(start, Rotate(dir, turn), len, (rnd.NextDouble() - 0.5) * 0.7), rnd, 3.5);
                res.Add(Vein(branch, half * 0.55, alpha * 0.65, true, rnd));
                if (rnd.NextDouble() < 0.6)
                {
                    var (ts, td) = At(branch, 0.5 + rnd.NextDouble() * 0.25);
                    var twig = Wander(Arc(ts, Rotate(td, -Math.Sign(turn) * (30 + rnd.NextDouble() * 20) * Math.PI / 180), len * 0.4, 0.3), rnd, 1.8);
                    res.Add(Vein(twig, half * 0.35, alpha * 0.5, true, rnd));
                }
            }
        }
        // fine white hairlines across the stone, from the top or left edge to the right or bottom one
        for (int i = 0; i < 5; i++)
        {
            Pt a = rnd.NextDouble() < 0.5 ? new Pt(rnd.NextDouble() * Width * 0.7, -10) : new Pt(-10, rnd.NextDouble() * Height * 0.7);
            Pt d = rnd.NextDouble() < 0.5 ? new Pt(Width + 10, Height * (0.2 + rnd.NextDouble() * 0.8)) : new Pt(Width * (0.3 + rnd.NextDouble() * 0.7), Height + 10);
            var b = new Pt(a.X + (d.X - a.X) * 0.33 + (rnd.NextDouble() - 0.5) * 120, a.Y + (d.Y - a.Y) * 0.33 + (rnd.NextDouble() - 0.5) * 120);
            var c = new Pt(a.X + (d.X - a.X) * 0.66 + (rnd.NextDouble() - 0.5) * 120, a.Y + (d.Y - a.Y) * 0.66 + (rnd.NextDouble() - 0.5) * 120);
            res.Add(Vein(Wander(Bezier(new[] { a, b, c, d }, 90), rnd, 4), 0.32, 0.06 + rnd.NextDouble() * 0.05, false, rnd));
        }
        return res;
    }

    private readonly record struct Pt(double X, double Y);

    private static List<Pt> Bezier(Pt[] p, int n)
    {
        var res = new List<Pt>(n + 1);
        for (int i = 0; i <= n; i++)
        {
            double t = (double)i / n, u = 1 - t;
            double a = u * u * u, b = 3 * u * u * t, c = 3 * u * t * t, d = t * t * t;
            res.Add(new Pt(a * p[0].X + b * p[1].X + c * p[2].X + d * p[3].X, a * p[0].Y + b * p[1].Y + c * p[2].Y + d * p[3].Y));
        }
        return res;
    }

    /// <summary>A gently curving line from a start in a direction; <paramref name="bend"/> is how far it turns over its length (radians).</summary>
    private static List<Pt> Arc(Pt start, Pt dir, double len, double bend)
    {
        int n = Math.Max(8, (int)(len / 4));
        var res = new List<Pt>(n + 1) { start };
        double ang = Math.Atan2(dir.Y, dir.X), x = start.X, y = start.Y, step = len / n;
        for (int i = 0; i < n; i++) { ang += bend / n; x += Math.Cos(ang) * step; y += Math.Sin(ang) * step; res.Add(new Pt(x, y)); }
        return res;
    }

    /// <summary>The line pushed sideways by smooth noise: slow sways, smaller wiggles and a fine tremble. Its start stays put, so a
    /// branch stays on the vein it leaves.</summary>
    private static List<Pt> Wander(List<Pt> pts, Random rnd, double amp)
    {
        var n1 = Noise(rnd, 90); var n2 = Noise(rnd, 26); var n3 = Noise(rnd, 8);
        var res = new List<Pt>(pts.Count);
        double s = 0;
        for (int i = 0; i < pts.Count; i++)
        {
            if (i > 0) s += Dist(pts[i - 1], pts[i]);
            var nrm = Normal(pts, i);
            double t = pts.Count > 1 ? (double)i / (pts.Count - 1) : 0;
            double d = amp * (n1(s) + 0.35 * n2(s) + 0.12 * n3(s)) * Math.Min(1, t * 6);
            res.Add(new Pt(pts[i].X + nrm.X * d, pts[i].Y + nrm.Y * d));
        }
        return res;
    }

    /// <summary>The vein as a ribbon: wide in the middle, tapering to hair-thin ends, its width swelling and thinning along the way.</summary>
    private static MarbleVein Vein(List<Pt> line, double half, double alpha, bool gold, Random rnd)
    {
        var thick = Noise(rnd, 34);
        int n = line.Count;
        var core = new (double X, double Y)[n * 2];
        var bleed = new (double X, double Y)[n * 2];
        double s = 0;
        for (int i = 0; i < n; i++)
        {
            if (i > 0) s += Dist(line[i - 1], line[i]);
            double t = n > 1 ? (double)i / (n - 1) : 0;
            double taper = Math.Pow(Math.Sin(Math.PI * t), 0.6);
            double w = Math.Max(0.05, half * taper * (0.65 + 0.35 * (0.5 + 0.5 * thick(s))));
            double wb = w * 3.2 + 0.8 * taper;
            var nrm = Normal(line, i);
            core[i] = (line[i].X + nrm.X * w, line[i].Y + nrm.Y * w);
            core[2 * n - 1 - i] = (line[i].X - nrm.X * w, line[i].Y - nrm.Y * w);
            bleed[i] = (line[i].X + nrm.X * wb, line[i].Y + nrm.Y * wb);
            bleed[2 * n - 1 - i] = (line[i].X - nrm.X * wb, line[i].Y - nrm.Y * wb);
        }
        return new MarbleVein(core, bleed, alpha, gold);
    }

    /// <summary>Smooth 1-D noise in -1..1 (values every <paramref name="step"/> units, eased in between).</summary>
    private static Func<double, double> Noise(Random rnd, double step)
    {
        var k = new double[64];
        for (int i = 0; i < k.Length; i++) k[i] = rnd.NextDouble() * 2 - 1;
        return s =>
        {
            double p = s / step; int i = (int)Math.Floor(p); double f = p - i; f = f * f * (3 - 2 * f);
            double a = k[(i % 64 + 64) % 64], b = k[((i + 1) % 64 + 64) % 64];
            return a + (b - a) * f;
        };
    }

    /// <summary>The point at a fraction of the line, and the line's direction there.</summary>
    private static (Pt P, Pt Dir) At(List<Pt> line, double frac)
    {
        int i = Math.Clamp((int)Math.Round(frac * (line.Count - 1)), 1, line.Count - 2);
        var a = line[i - 1]; var b = line[i + 1];
        double dx = b.X - a.X, dy = b.Y - a.Y, l = Math.Max(1e-9, Math.Sqrt(dx * dx + dy * dy));
        return (line[i], new Pt(dx / l, dy / l));
    }

    private static Pt Normal(List<Pt> p, int i)
    {
        var a = p[Math.Max(0, i - 1)]; var b = p[Math.Min(p.Count - 1, i + 1)];
        double dx = b.X - a.X, dy = b.Y - a.Y, l = Math.Sqrt(dx * dx + dy * dy);
        return l < 1e-9 ? new Pt(0, 0) : new Pt(-dy / l, dx / l);
    }

    private static Pt Rotate(Pt d, double a) => new(d.X * Math.Cos(a) - d.Y * Math.Sin(a), d.X * Math.Sin(a) + d.Y * Math.Cos(a));

    private static double Dist(Pt a, Pt b) => Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
}

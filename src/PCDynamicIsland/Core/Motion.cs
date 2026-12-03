using System;
using System.Collections.Generic;
using System.Linq;

namespace PCDynamicIsland.Core;

/// <summary>
/// A real spring (mass 1, stiffness from <c>response</c>, damping from <c>dampingRatio</c>) like the phone's island: it keeps its speed
/// when the target changes mid-motion, overshoots a little and settles. Pure math, stepped in small sub-steps so it is stable at any frame rate.
/// </summary>
public static class SpringMotion
{
    /// <summary>One step towards <paramref name="target"/>. <paramref name="response"/> = period of the undamped spring in seconds.</summary>
    public static (double X, double V) Step(double x, double v, double target, double response, double dampingRatio, double dt)
    {
        response = Math.Max(0.05, response);
        double k = Math.Pow(2 * Math.PI / response, 2), c = 4 * Math.PI * dampingRatio / response;
        int n = Math.Max(1, (int)Math.Ceiling(dt / 0.004));
        double h = dt / n;
        for (int i = 0; i < n; i++)
        {
            double a = -k * (x - target) - c * v;
            v += a * h;
            x += v * h;
        }
        return (x, v);
    }

    public static bool Settled(double x, double v, double target) => Math.Abs(x - target) < 0.3 && Math.Abs(v) < 4;

    /// <summary>How the island moves for each look: growing springs with a visible stretch (more for playful looks), shrinking glides
    /// with almost none. Reduced effects: quick and without overshoot.</summary>
    public static (double Response, double Damping) For(EntranceStyle style, bool grow, bool reduced)
    {
        if (reduced) return (0.3, 1.0);
        if (!grow) return (0.36, 0.86);
        return style switch
        {
            EntranceStyle.Elastic => (0.52, 0.55),
            EntranceStyle.Bloom => (0.46, 0.64),
            EntranceStyle.Zoom => (0.42, 0.8),
            EntranceStyle.Rise => (0.44, 0.94),
            _ => (0.44, 0.7),
        };
    }

    /// <summary>Largest overshoot (fraction of the distance) of an under-damped spring.</summary>
    public static double Overshoot(double dampingRatio) =>
        dampingRatio >= 1 ? 0 : Math.Exp(-dampingRatio * Math.PI / Math.Sqrt(1 - dampingRatio * dampingRatio));
}

/// <summary>Which characters of a changing number roll, and which way (like an odometer). Pure logic.</summary>
public static class RollLogic
{
    /// <summary>One entry per character of <paramref name="now"/> (matched from the right): 0 = unchanged, +1 = rolls up, -1 = rolls down.
    /// The whole number decides the direction (a countdown rolls down, a score or a speed going up rolls up).</summary>
    public static int[] Directions(string before, string now)
    {
        var res = new int[now.Length];
        if (before == now) return res;
        int dir = Compare(before, now);
        int shift = now.Length - before.Length;
        for (int i = 0; i < now.Length; i++)
        {
            int j = i - shift;
            char old = j >= 0 && j < before.Length ? before[j] : '\0';
            res[i] = old == now[i] ? 0 : dir;
        }
        return res;
    }

    /// <summary>+1 when the number grew (or can't be compared), -1 when it shrank.</summary>
    public static int Compare(string before, string now)
    {
        string a = new(before.Where(char.IsDigit).ToArray()), b = new(now.Where(char.IsDigit).ToArray());
        if (a.Length == 0 || b.Length == 0 || a.Length > 15 || b.Length > 15) return 1;
        return long.Parse(b) < long.Parse(a) ? -1 : 1;
    }
}

/// <summary>
/// Turns the sound that is playing into a few frequency bands (bass ... treble) for the visualizer: Hann window, FFT, log-spaced bands,
/// and an automatic level so quiet and loud songs both move the bars. Works on samples in memory only. Pure logic.
/// </summary>
public sealed class SpectrumAnalyzer
{
    public const int Size = 1024;
    private readonly float[] _ring = new float[Size];
    private int _pos, _filled;
    private readonly object _lock = new();
    private readonly double[] _re = new double[Size], _im = new double[Size];
    private double _ceiling = 1e-4;

    public int SampleRate { get; set; } = 48000;

    public void Push(ReadOnlySpan<float> mono)
    {
        lock (_lock)
            foreach (var s in mono) { _ring[_pos] = s; _pos = (_pos + 1) % Size; if (_filled < Size) _filled++; }
    }

    public void Clear() { lock (_lock) { Array.Clear(_ring); _filled = 0; _pos = 0; } }

    /// <summary><paramref name="n"/> levels 0..1 from low to high frequencies (60 Hz .. 12 kHz); all zero until enough sound arrived.</summary>
    public float[] Bands(int n)
    {
        var res = new float[n];
        lock (_lock)
        {
            if (_filled < Size) return res;
            for (int i = 0; i < Size; i++)
            {
                double w = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (Size - 1));
                _re[i] = _ring[(_pos + i) % Size] * w; _im[i] = 0;
            }
        }
        Fft(_re, _im);
        double binHz = (double)SampleRate / Size, lo = 60, hi = Math.Min(12000, SampleRate / 2.0 - binHz);
        var raw = new double[n];
        double max = 0;
        for (int b = 0; b < n; b++)
        {
            double f0 = lo * Math.Pow(hi / lo, (double)b / n), f1 = lo * Math.Pow(hi / lo, (double)(b + 1) / n);
            int i0 = Math.Max(1, (int)Math.Floor(f0 / binHz)), i1 = Math.Max(i0 + 1, (int)Math.Ceiling(f1 / binHz));
            double sum = 0;
            for (int i = i0; i < i1 && i < Size / 2; i++) sum += Math.Sqrt(_re[i] * _re[i] + _im[i] * _im[i]);
            // higher bands hold less energy in music: lift them so the treble bar moves too
            raw[b] = sum / (i1 - i0) * (1 + 1.6 * b / Math.Max(1, n - 1));
            max = Math.Max(max, raw[b]);
        }
        // automatic level: follows loud passages at once, relaxes slowly
        _ceiling = max > _ceiling ? max : Math.Max(1e-4, _ceiling * 0.985 + max * 0.015);
        for (int b = 0; b < n; b++) res[b] = (float)Math.Clamp(Math.Sqrt(raw[b] / _ceiling), 0, 1);
        return res;
    }

    /// <summary>In-place radix-2 FFT.</summary>
    public static void Fft(double[] re, double[] im)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            double ang = -2 * Math.PI / len, wr = Math.Cos(ang), wi = Math.Sin(ang);
            for (int i = 0; i < n; i += len)
            {
                double cr = 1, ci = 0;
                for (int k = 0; k < len / 2; k++)
                {
                    int a = i + k, b = a + len / 2;
                    double tr = re[b] * cr - im[b] * ci, ti = re[b] * ci + im[b] * cr;
                    re[b] = re[a] - tr; im[b] = im[a] - ti;
                    re[a] += tr; im[a] += ti;
                    double ncr = cr * wr - ci * wi; ci = cr * wi + ci * wr; cr = ncr;
                }
            }
        }
    }
}

/// <summary>Confetti that bursts from two cannons when a goal lands: each piece's position is a closed formula of time (drag + gravity),
/// so it needs no state and looks the same at any frame rate. Pure math.</summary>
public static class Confetti
{
    public sealed record Piece(double X0, double Y0, double Vx, double Vy, double Spin, double Size, int Color, double Phase);

    public static List<Piece> Burst(int count, double w, double h, int seed)
    {
        var rng = new Random(seed);
        var list = new List<Piece>(count);
        for (int i = 0; i < count; i++)
        {
            bool left = i % 2 == 0;
            double ang = (left ? -60 : -120) + (rng.NextDouble() - 0.5) * 46;          // degrees, upward and inward
            double speed = h * (1.7 + rng.NextDouble() * 1.7);
            double a = ang * Math.PI / 180;
            list.Add(new Piece(left ? 6 : w - 6, h - 4, Math.Cos(a) * speed, Math.Sin(a) * speed,
                (rng.NextDouble() - 0.5) * 18, 3 + rng.NextDouble() * 3, i % 4, rng.NextDouble() * Math.PI * 2));
        }
        return list;
    }

    private const double Drag = 2.6, Gravity = 520;

    /// <summary>Position after <paramref name="t"/> seconds (y grows downward).</summary>
    public static (double X, double Y) At(Piece p, double t)
    {
        double e = 1 - Math.Exp(-Drag * t);
        double x = p.X0 + p.Vx / Drag * e;
        double y = p.Y0 + (p.Vy - Gravity / Drag) / Drag * e + Gravity / Drag * t;
        // paper flutters sideways as it falls
        x += Math.Sin(t * 7 + p.Phase) * 6 * Math.Min(1, t);
        return (x, y);
    }
}

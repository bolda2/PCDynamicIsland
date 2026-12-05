using System;
using System.Windows;
using System.Windows.Media;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>
/// The goal celebrations, one per competition (see <see cref="Celebrations"/>). Each is drawn from the time since the scoring crest
/// landed (<c>ct</c>, 0 to 3.4 s) with fixed pseudo-random numbers, so a frame only depends on its time (the reel recorder and a
/// slow frame draw exactly the same picture). Colours: the scoring team, the other team and the competition.
/// </summary>
public sealed partial class MatchBoard
{
    private const double CelebrationEnd = 3.4;

    /// <summary>A repeatable pseudo-random number in [0, 1) for particle <paramref name="i"/> and property <paramref name="salt"/>.</summary>
    private static double R(int i, int salt)
    {
        unchecked
        {
            uint x = (uint)(i * 374761393 + salt * 668265263 + 0x5bd1e995);
            x = (x ^ (x >> 13)) * 1274126177;
            x ^= x >> 16;
            return (x & 0xFFFFFF) / (double)0x1000000;
        }
    }

    private static uint Mix(uint a, uint b, double k)
    {
        k = Math.Clamp(k, 0, 1);
        uint Ch(int s) => (uint)Math.Round(((a >> s) & 0xFF) + ((((b >> s) & 0xFF) - (double)((a >> s) & 0xFF)) * k));
        return 0xFF000000 | (Ch(16) << 16) | (Ch(8) << 8) | Ch(0);
    }

    /// <summary>Team colour that still shows on black: a near-black kit gets lifted, a near-white one stays.</summary>
    private static uint Visible(uint c)
    {
        double lum = (0.2126 * ((c >> 16) & 0xFF) + 0.7152 * ((c >> 8) & 0xFF) + 0.0722 * (c & 0xFF)) / 255;
        return lum < 0.16 ? Mix(c, 0xFFFFFFFF, 0.45) : c;
    }

    private void DrawCelebration(DrawingContext dc, Celebration kind, double ct, double w, double h, uint team, uint other, uint league, bool mine)
    {
        if (ct <= 0 || ct >= CelebrationEnd) return;
        team = Visible(team); other = Visible(other); league = Visible(league);
        double fade = ct < 2.6 ? 1 : 1 - (ct - 2.6) / (CelebrationEnd - 2.6);
        dc.PushOpacity(Math.Max(0, fade));
        int n = mine ? 2 : 1;   // my team scoring: twice the party
        switch (kind)
        {
            case Celebration.Streamers: Streamers(dc, ct, w, h, team, league, n); break;
            case Celebration.Fire: Fire(dc, ct, w, h, team, n); break;
            case Celebration.Ribbons: Ribbons(dc, ct, w, h, team, league); break;
            case Celebration.Pyro: Pyro(dc, ct, w, h, team, n); break;
            case Celebration.Lightning: Lightning(dc, ct, w, h, team, league); break;
            case Celebration.Starball: Starball(dc, ct, w, h, team, league, n); break;
            case Celebration.Drums: Drums(dc, ct, w, h, team, league, n); break;
            case Celebration.GoldRain: GoldRain(dc, ct, w, h, team, n); break;
            case Celebration.Fireworks: Fireworks(dc, ct, w, h, team, other, league, n); break;
            case Celebration.TickerTape: TickerTape(dc, ct, w, h, team, league, n); break;
            default: PaperConfetti(dc, ct, w, h, team, league, mine); break;
        }
        dc.Pop();
    }

    // ---------------------------------------------------------------- confetti (default)
    private void PaperConfetti(DrawingContext dc, double ct, double w, double h, uint team, uint league, bool mine)
    {
        _confetti ??= Confetti.Burst(mine ? 110 : 64, w, h, _key.GetHashCode());
        // a near-white kit (Real Madrid) gets gold and the competition colour so the confetti still sparkles
        uint[] cols = MatchViewLayout.DarkText(team) ? new[] { team, 0xFFFEBE10u, league, Shade(team, 0.8) } : new[] { team, Shade(team, 1.45), Shade(team, 0.62), 0xFFFFFFFFu };
        foreach (var p in _confetti)
        {
            var (x, y) = Confetti.At(p, ct);
            if (y > h + 8 || x < -8 || x > w + 8) continue;
            double flip = Math.Cos(ct * (4 + Math.Abs(p.Spin)) + p.Phase);       // paper turning over in 3D
            dc.PushTransform(new RotateTransform(p.Spin * ct * 40 + p.Phase * 57, x, y));
            dc.DrawRectangle(B(Shade(cols[p.Color], 0.75 + 0.25 * Math.Round(Math.Abs(flip) * 4) / 4)), null,
                new Rect(x - p.Size / 2 * Math.Abs(flip), y - p.Size * 0.8, Math.Max(0.6, p.Size * Math.Abs(flip)), p.Size * 1.6));
            dc.Pop();
        }
    }

    // ---------------------------------------------------------------- Premier League: neon streamers
    private void Streamers(DrawingContext dc, double ct, double w, double h, uint team, uint league, int n)
    {
        uint[] cols = { team, league, 0xFF04F5FF, 0xFFFFFFFF };
        int count = 8 * n;
        for (int i = 0; i < count; i++)
        {
            bool left = i % 2 == 0;
            double delay = R(i, 1) * 0.35, t = ct - delay;
            if (t <= 0) continue;
            double ang = (left ? -58 : -122) + (R(i, 2) - 0.5) * 40, a = ang * Math.PI / 180;
            double len = (90 + 90 * R(i, 3)) * OutCubic(t / 0.9);
            double tail = Math.Max(0, (t - 1.1) / 1.4) * len;          // the streamer's tail catches up and it is gone
            var origin = new Point(left ? 4 : w - 4, h + 2);
            double dx = Math.Cos(a), dy = Math.Sin(a), px = -dy, py = dx;
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                bool first = true;
                for (double s = tail; s <= len; s += 6)
                {
                    double wave = Math.Sin(s * 0.05 + t * 6 + i) * (3 + s * 0.025);
                    double droop = s * s * 0.0016 * t;                  // gravity pulls the far end down
                    var p = new Point(origin.X + dx * s + px * wave, origin.Y + dy * s + py * wave + droop);
                    if (first) { c.BeginFigure(p, false, false); first = false; } else c.LineTo(p, true, true);
                }
            }
            g.Freeze();
            uint col = cols[i % cols.Length];
            dc.DrawGeometry(null, new Pen(B(Alpha(col, 0.28)), 6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, g);
            dc.DrawGeometry(null, new Pen(B(col), 2.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, g);
        }
    }

    // ---------------------------------------------------------------- LaLiga: fire and embers
    private void Fire(DrawingContext dc, double ct, double w, double h, uint team, int n)
    {
        double heat = Math.Min(1, ct / 0.25) * (ct < 2.2 ? 1 : Math.Max(0, 1 - (ct - 2.2) / 1.0));
        // the bottom edge glowing hot
        var glow = new LinearGradientBrush(new GradientStopCollection
        {
            new(Color.FromArgb(0, 0xFF, 0x6A, 0x00), 0), new(Color.FromArgb((byte)(0x90 * heat), 0xFF, 0x5A, 0x00), 0.75),
            new(Color.FromArgb((byte)(0xD0 * heat), 0xFF, 0xC2, 0x30), 1)
        }, 90);
        dc.DrawRectangle(glow, null, new Rect(0, h - 46, w, 46));
        int count = 70 * n;
        for (int i = 0; i < count; i++)
        {
            double life = 0.7 + R(i, 1) * 0.9, born = R(i, 2) * 2.2;
            double t = ct - born;
            if (t < 0 || t > life) continue;
            double k = t / life;
            double x = R(i, 3) * w + Math.Sin(t * 7 + i) * 6 * k;
            double y = h + 4 - (50 + 90 * R(i, 4)) * t - 10 * k * k;
            double size = (R(i, 5) < 0.2 ? 5 : 2.8) * (1 - k * 0.7);
            // white-yellow at the core, through orange, to the team colour as it cools
            uint col = k < 0.35 ? Mix(0xFFFFF3B0, 0xFFFF9500, k / 0.35) : Mix(0xFFFF9500, R(i, 6) < 0.4 ? team : 0xFFFF2D20, (k - 0.35) / 0.65);
            dc.DrawEllipse(B(Alpha(col, 0.3 * (1 - k))), null, new Point(x, y), size * 2.4, size * 2.4);
            dc.DrawEllipse(B(Alpha(col, 1 - k * 0.8)), null, new Point(x, y), size, size * 1.35);
        }
    }

    // ---------------------------------------------------------------- Serie A: silk ribbons
    private void Ribbons(DrawingContext dc, double ct, double w, double h, uint team, uint league)
    {
        uint[] cols = { league, team, 0xFFFFFFFF };
        for (int r = 0; r < 3; r++)
        {
            double t = ct - r * 0.15;
            if (t <= 0) continue;
            double reveal = OutCubic(t / 0.8) * (w + 40), gone = Math.Max(0, (t - 1.6) / 1.2) * (w + 40);
            double baseY = h * (0.42 + r * 0.2), amp = 12 + r * 4, thick = 9 - r * 2;
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                var top = new System.Collections.Generic.List<Point>(); var bot = new System.Collections.Generic.List<Point>();
                for (double x = gone - 20; x <= reveal - 20; x += 5)
                {
                    double ph = x * 0.022 + t * 3.2 + r * 1.9;
                    double y = baseY + Math.Sin(ph) * amp;
                    double half = thick * (0.45 + 0.55 * Math.Abs(Math.Cos(ph * 0.8)));   // the silk twisting
                    top.Add(new Point(x, y - half)); bot.Add(new Point(x, y + half));
                }
                if (top.Count < 2) continue;
                c.BeginFigure(top[0], true, true);
                for (int i = 1; i < top.Count; i++) c.LineTo(top[i], true, true);
                for (int i = bot.Count - 1; i >= 0; i--) c.LineTo(bot[i], true, true);
            }
            g.Freeze();
            uint col = cols[r];
            var brush = new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromArgb(0x10, (byte)(col >> 16), (byte)(col >> 8), (byte)col), 0),
                new(Color.FromArgb(0xE0, (byte)(col >> 16), (byte)(col >> 8), (byte)col), 0.35),
                new(Color.FromArgb(0xF5, (byte)(Shade(col, 1.3) >> 16), (byte)(Shade(col, 1.3) >> 8), (byte)Shade(col, 1.3)), 1)
            }, 0);
            dc.DrawGeometry(brush, null, g);
        }
        // a few glints along the ribbons
        for (int i = 0; i < 18; i++)
        {
            double t = ct - 0.3 - R(i, 1) * 1.6;
            if (t is < 0 or > 0.5) continue;
            double k = Math.Sin(t / 0.5 * Math.PI);
            dc.DrawGeometry(B(0xFFFFFFFF), null, StarShape(R(i, 2) * w, h * (0.35 + 0.5 * R(i, 3)), 2 + 3 * k, 4));
        }
    }

    // ---------------------------------------------------------------- Bundesliga: pyro
    private void Pyro(DrawingContext dc, double ct, double w, double h, uint team, int n)
    {
        int flares = 5;
        for (int f = 0; f < flares; f++)
        {
            double fx = w * (0.1 + 0.8 * f / (flares - 1));
            double burn = Math.Min(1, ct / 0.2) * (ct < 2.3 ? 1 : Math.Max(0, 1 - (ct - 2.3) / 0.8));
            // smoke drifting up behind the flare
            for (int s = 0; s < 4; s++)
            {
                double t = (ct + s * 0.55 + f * 0.13) % 2.2, k = t / 2.2;
                dc.DrawEllipse(Glow(0xFF9A9AA0, 0.16 * (1 - k) * burn), null, new Point(fx + Math.Sin(t * 2 + f) * 8, h - 4 - 34 * k), 12 + 22 * k, 10 + 14 * k);
            }
            // the flare's red-hot glow
            var glow = new RadialGradientBrush(Color.FromArgb((byte)(0xE0 * burn), 0xFF, 0x50, 0x30), Color.FromArgb(0, 0xFF, 0x20, 0x10));
            dc.DrawEllipse(glow, null, new Point(fx, h - 2), 26, 18);
            dc.DrawEllipse(B(Alpha(0xFFFFF0E0, burn)), null, new Point(fx, h - 3), 3, 3);
            // sparks spraying up like a fountain
            int sparks = 14 * n;
            for (int i = 0; i < sparks; i++)
            {
                int id = f * 100 + i;
                double life = 0.6 + R(id, 1) * 0.5, t = (ct - R(id, 2) * 0.6) % life;
                if (ct - R(id, 2) * 0.6 < 0 || ct > 2.6) continue;
                double ang = (-90 + (R(id, 3) - 0.5) * 34) * Math.PI / 180, v = 130 + 110 * R(id, 4);
                Point At(double tt) => new(fx + Math.Cos(ang) * v * tt, h - 3 + Math.Sin(ang) * v * tt + 260 * tt * tt);
                double k = t / life;
                uint col = Mix(0xFFFFF4D0, R(id, 5) < 0.5 ? 0xFFFF3B30 : team, k);
                dc.DrawLine(new Pen(B(Alpha(col, 1 - k)), 1.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round },
                    At(Math.Max(0, t - 0.035)), At(t));
            }
        }
    }

    // ---------------------------------------------------------------- Ligue 1: lightning
    private void Lightning(DrawingContext dc, double ct, double w, double h, uint team, uint league)
    {
        double[] strikes = { 0.0, 0.32, 0.75, 1.15, 1.7 };
        for (int s = 0; s < strikes.Length; s++)
        {
            double t = ct - strikes[s];
            if (t is < 0 or > 0.32) continue;
            double a = t < 0.05 ? 1 : 1 - (t - 0.05) / 0.27;
            if (t < 0.08) dc.DrawRectangle(B(Alpha(0xFFFFFFFF, 0.08 * (1 - t / 0.08))), null, new Rect(0, 0, w, h));   // the flash
            double x = w * (0.12 + 0.76 * R(s, 1)), y = -4;
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(new Point(x, y), false, false);
                int steps = 9;
                for (int i = 1; i <= steps; i++)
                {
                    x += (R(s * 31 + i, 2) - 0.5) * 34;
                    y = h * i / steps + 4;
                    c.LineTo(new Point(x, y), true, true);
                    if (i == 4)   // a fork
                    {
                        c.BeginFigure(new Point(x, y), false, false);
                        c.LineTo(new Point(x + 26 * (R(s, 3) < 0.5 ? -1 : 1), y + h * 0.22), true, true);
                        c.BeginFigure(new Point(x, y), false, false);
                    }
                }
            }
            g.Freeze();
            uint col = s % 2 == 0 ? league : team;
            dc.DrawGeometry(null, new Pen(B(Alpha(col, 0.35 * a)), 9) { LineJoin = PenLineJoin.Round }, g);
            dc.DrawGeometry(null, new Pen(B(Alpha(col, 0.8 * a)), 3.2) { LineJoin = PenLineJoin.Round }, g);
            dc.DrawGeometry(null, new Pen(B(Alpha(0xFFFFFFFF, a)), 1.3) { LineJoin = PenLineJoin.Round }, g);
        }
        // electric sparks crackling around the crest
        var c0 = new Point(w / 2, 84);
        for (int i = 0; i < 16; i++)
        {
            double t = (ct * 3 + R(i, 1)) % 1;
            if (ct > 2.4) break;
            double ang = R(i, 2) * Math.PI * 2 + ct, r0 = 36 + 20 * t;
            var p0 = new Point(c0.X + Math.Cos(ang) * r0, c0.Y + Math.Sin(ang) * r0 * 0.7);
            var p1 = new Point(p0.X + (R(i, 3) - 0.5) * 12, p0.Y + (R(i, 4) - 0.5) * 12);
            dc.DrawLine(new Pen(B(Alpha(league, 1 - t)), 1.4), p0, p1);
        }
    }

    // ---------------------------------------------------------------- European nights: the ring of stars
    private void Starball(DrawingContext dc, double ct, double w, double h, uint team, uint league, int n)
    {
        var c0 = new Point(w / 2, 84);
        int stars = 8;
        double form = OutBack(ct / 0.6), burst = Math.Max(0, (ct - 1.3) / 1.6);
        for (int i = 0; i < stars; i++)
        {
            double ang = i * Math.PI * 2 / stars + ct * 1.4 - Math.PI / 2;
            double r = 52 * form + 160 * OutCubic(burst);
            var p = new Point(c0.X + Math.Cos(ang) * r, c0.Y + Math.Sin(ang) * r * 0.62);
            double size = (7 + 2 * Math.Sin(ct * 8 + i)) * (1 - burst * 0.5);
            dc.DrawEllipse(Glow(league, 0.6), null, p, size * 2.4, size * 2.4);
            dc.DrawGeometry(B(i % 2 == 0 ? 0xFFFFFFFF : Mix(league, 0xFFFFFFFF, 0.5)), null, StarShape(p.X, p.Y, size, 5));
        }
        // star dust drifting down and twinkling
        int dust = 40 * n;
        for (int i = 0; i < dust; i++)
        {
            double t = ct - R(i, 1) * 1.2;
            if (t < 0) continue;
            double x = R(i, 2) * w + Math.Sin(t * 2 + i) * 6, y = -6 + (h + 12) * R(i, 3) * 0.3 + 34 * t;
            double tw = 0.5 + 0.5 * Math.Sin(t * 10 + i * 1.7);
            dc.DrawGeometry(B(Alpha(i % 4 == 0 ? league : i % 4 == 1 ? team : 0xFFFFFFFF, 0.4 + 0.6 * tw)), null, StarShape(x, y, 1.6 + 2.2 * tw, 4));
        }
    }

    // ---------------------------------------------------------------- African club nights: drums
    private void Drums(DrawingContext dc, double ct, double w, double h, uint team, uint league, int n)
    {
        var c0 = new Point(w / 2, 84);
        const double beat = 0.38;
        uint[] cols = { league, 0xFFFFC72C, team };
        for (int b = 0; b * beat < ct && b < 7; b++)
        {
            double t = ct - b * beat, k = t / 1.1;
            if (k > 1) continue;
            double r = 26 + 190 * OutCubic(k);
            dc.DrawEllipse(null, new Pen(B(Alpha(cols[b % 3], (1 - k) * 0.6)), 2.6 * (1 - k) + 0.5), c0, r, r * 0.55);
        }
        // the beat thumps the whole card
        double pulse = Math.Max(0, 1 - (ct % beat) / 0.16);
        if (ct < 2.6) dc.DrawRectangle(B(Alpha(league, 0.1 * pulse)), null, new Rect(0, 0, w, h));
        // gold flakes falling
        int flakes = 36 * n;
        for (int i = 0; i < flakes; i++)
        {
            double t = ct - R(i, 1) * 1.4;
            if (t < 0) continue;
            double x = R(i, 2) * w + Math.Sin(t * 3 + i) * 8, y = -6 + 60 * t + 30 * t * t;
            if (y > h + 6) continue;
            double flip = Math.Abs(Math.Cos(t * 6 + i));
            dc.DrawRectangle(B(i % 3 == 0 ? league : Mix(0xFFFFC72C, 0xFFFFF1B8, flip)), null, new Rect(x - 2 * flip, y - 2, Math.Max(0.6, 4 * flip), 4));
        }
    }

    // ---------------------------------------------------------------- Saudi Pro League / Club World Cup: gold coins
    private void GoldRain(DrawingContext dc, double ct, double w, double h, uint team, int n)
    {
        int coins = 34 * n;
        for (int i = 0; i < coins; i++)
        {
            double t = ct - R(i, 1) * 1.3;
            if (t < 0) continue;
            double x = R(i, 2) * w, y = -10 + (90 + 60 * R(i, 3)) * t + 40 * t * t;
            if (y > h + 10) continue;
            double r = 3.5 + 2.5 * R(i, 4), turn = Math.Cos(t * (5 + 4 * R(i, 5)) + i);
            double rw = Math.Max(0.6, r * Math.Abs(turn));
            uint face = turn > 0 ? 0xFFFFD34D : 0xFFE0A526;
            dc.DrawEllipse(B(Alpha(0xFFFFE89A, 0.25)), null, new Point(x, y), rw + 2.5, r + 2.5);
            dc.DrawEllipse(B(face), new Pen(B(0xFFB07A10), 0.8), new Point(x, y), rw, r);
            if (Math.Abs(turn) > 0.85 && i % 3 == 0) dc.DrawGeometry(B(0xFFFFFFFF), null, StarShape(x + rw * 0.4, y - r * 0.4, 3, 4));   // a glint
        }
        // a band of light sweeping across, in the team colour
        double sw = (ct % 1.4) / 1.4;
        if (ct < 2.6)
        {
            var band = new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromArgb(0, (byte)(team >> 16), (byte)(team >> 8), (byte)team), 0),
                new(Color.FromArgb(0x30, (byte)(team >> 16), (byte)(team >> 8), (byte)team), 0.5),
                new(Color.FromArgb(0, (byte)(team >> 16), (byte)(team >> 8), (byte)team), 1)
            }, 0);
            dc.DrawRectangle(band, null, new Rect(-80 + (w + 160) * sw - 60, 0, 120, h));
        }
    }

    // ---------------------------------------------------------------- tournaments: fireworks
    private void Fireworks(DrawingContext dc, double ct, double w, double h, uint team, uint other, uint league, int n)
    {
        int shells = 3 + 2 * n;
        uint[] cols = { team, league, 0xFFFFD60A, 0xFFFFFFFF, Mix(team, 0xFFFFFFFF, 0.4) };
        for (int s = 0; s < shells; s++)
        {
            double launch = s * 0.33 + R(s, 1) * 0.15, t = ct - launch;
            if (t < 0) continue;
            double bx = w * (0.14 + 0.72 * R(s, 2)), by = h * (0.18 + 0.3 * R(s, 3));
            const double rise = 0.45;
            if (t < rise)
            {
                double k = OutCubic(t / rise);
                var p = new Point(bx, h + 4 + (by - h - 4) * k);
                dc.DrawLine(new Pen(B(Alpha(0xFFFFE8A0, 0.7)), 1.4), p, new Point(p.X, p.Y + 12 * (1 - k) + 2));
                dc.DrawEllipse(B(0xFFFFF4D0), null, p, 1.8, 1.8);
                continue;
            }
            double e = t - rise;
            if (e > 1.5) continue;
            uint col = cols[s % cols.Length];
            if (e < 0.18) dc.DrawEllipse(Glow(Mix(col, 0xFFFFFFFF, 0.6), 0.9 * (1 - e / 0.18)), null, new Point(bx, by), 30, 30);   // the bang
            int sparks = 22;
            for (int i = 0; i < sparks; i++)
            {
                double ang = i * Math.PI * 2 / sparks + R(s, 4);
                double v = 100 * (0.85 + 0.3 * R(s * 50 + i, 5));
                double d = v * (1 - Math.Exp(-3.2 * e)) / 3.2 * 3.2 * 0.9;
                var p = new Point(bx + Math.Cos(ang) * d, by + Math.Sin(ang) * d * 0.85 + 30 * e * e);
                var tail = new Point(bx + Math.Cos(ang) * d * 0.82, by + Math.Sin(ang) * d * 0.85 * 0.82 + 30 * e * e * 0.9);
                double a = Math.Max(0, 1 - e / 1.5) * (0.75 + 0.25 * Math.Sin(e * 30 + i));     // sparks crackle
                dc.DrawLine(new Pen(B(Alpha(col, a * 0.8)), 2) { EndLineCap = PenLineCap.Round, StartLineCap = PenLineCap.Round }, tail, p);
                dc.DrawEllipse(Glow(col, 0.5 * a), null, p, 4.5, 4.5);
                dc.DrawEllipse(B(Alpha(Mix(col, 0xFFFFFFFF, 0.55), a)), null, p, 1.8, 1.8);
            }
        }
    }

    // ---------------------------------------------------------------- FA Cup: ticker tape
    private void TickerTape(DrawingContext dc, double ct, double w, double h, uint team, uint league, int n)
    {
        uint[] cols = { team, league, 0xFFFFFFFF, 0xFFFFFFFF };
        int strips = 40 * n;
        for (int i = 0; i < strips; i++)
        {
            double t = ct - R(i, 1) * 1.1;
            if (t < 0) continue;
            double x = R(i, 2) * w + Math.Sin(t * 2.4 + i) * 14, y = -20 + (55 + 35 * R(i, 3)) * t;
            if (y > h + 20) continue;
            double len = 12 + 10 * R(i, 4), twist = Math.Sin(t * 5 + i * 0.7);
            dc.PushTransform(new RotateTransform(twist * 50 + (R(i, 5) - 0.5) * 40, x, y));
            dc.DrawRectangle(B(Shade(cols[i % cols.Length], 0.75 + 0.25 * Math.Abs(twist))), null, new Rect(x - 1.4 * (0.4 + 0.6 * Math.Abs(twist)), y - len / 2, 2.8 * (0.4 + 0.6 * Math.Abs(twist)), len));
            dc.Pop();
        }
    }

    private static Geometry StarShape(double x, double y, double r, int points)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            double inner = points == 4 ? 0.3 : 0.45;
            for (int i = 0; i < points * 2; i++)
            {
                double a = -Math.PI / 2 + i * Math.PI / points, rr = i % 2 == 0 ? r : r * inner;
                var p = new Point(x + Math.Cos(a) * rr, y + Math.Sin(a) * rr);
                if (i == 0) c.BeginFigure(p, true, true); else c.LineTo(p, false, false);
            }
        }
        g.Freeze();
        return g;
    }
}

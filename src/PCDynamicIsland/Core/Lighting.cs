using System;
using System.Collections.Generic;

namespace PCDynamicIsland.Core;

/// <summary>An RGB colour for keyboard / mouse / PC lights (0..255 per channel).</summary>
public readonly record struct Rgb(byte R, byte G, byte B)
{
    public static readonly Rgb Black = new(0, 0, 0);
    public static readonly Rgb White = new(255, 255, 255);
    public static Rgb FromArgb(uint argb) => new((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
    public Rgb Scale(double k)
    {
        k = Math.Clamp(k, 0, 1);
        return new((byte)Math.Round(R * k), (byte)Math.Round(G * k), (byte)Math.Round(B * k));
    }
    public static Rgb Lerp(Rgb a, Rgb b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return new((byte)Math.Round(a.R + (b.R - a.R) * t), (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t));
    }
    /// <summary>Hue 0..1 at full saturation and brightness.</summary>
    public static Rgb Hue(double h)
    {
        h = ((h % 1) + 1) % 1 * 6;
        int i = (int)h; double f = h - i;
        byte q = (byte)Math.Round(255 * (1 - f)), t = (byte)Math.Round(255 * f);
        return i switch { 0 => new(255, t, 0), 1 => new(q, 255, 0), 2 => new(0, 255, t), 3 => new(0, q, 255), 4 => new(t, 0, 255), _ => new(255, 0, q) };
    }
    /// <summary>LEDs look best at full strength: the colour is brightened until its strongest channel is full (a dark album
    /// colour becomes its vivid version); near-black becomes a soft white.</summary>
    public Rgb ForLeds()
    {
        int m = Math.Max(R, Math.Max(G, B));
        if (m < 40) return new Rgb(200, 200, 200);
        double k = 255.0 / m;
        return new((byte)Math.Round(R * k), (byte)Math.Round(G * k), (byte)Math.Round(B * k));
    }
    public override string ToString() => $"#{R:X2}{G:X2}{B:X2}";
}

/// <summary>What the lights react to (in order of importance: a bigger moment is never cut short by a smaller one).</summary>
public enum LightCue { Level, Notice, Success, Hot, Alert, YellowCard, RedCard, Disallowed, FullTime, Penalty, Goal, Test }

/// <summary>
/// The light show the island plays on RGB devices (keyboard, mouse, PC through OpenRGB or Logitech G HUB). Every LED has a place:
/// x 0..1 left to right and y 0..1 top to bottom (keyboards report their key grid; strips are a line through the middle), so the
/// moments have shapes: a yellow or red card rises in the middle of the keyboard like the referee holding it up, a penalty is a spot
/// that beats like a heart before the shot flies into the top corner and explodes in your team's colours, a goal sweeps the team's
/// colours diagonally, full time waves them (a win), breathes white (a draw) or lets the light down like a curtain (a loss), and a
/// volume change fills the keys like a slider. A notification flashes its app's colour, a ping spike blinks red twice, heat
/// breathes orange, a finished download sweeps green, and music breathes with the bass in the album's colour.
/// When nothing plays, <see cref="At"/> returns null: the devices go back to your own lighting. Pure logic: time in seconds.
/// </summary>
public sealed class LightShow
{
    private sealed record Effect(LightCue Cue, Rgb[] Colors, double Start, double Duration, double Value);

    private readonly object _gate = new();
    private Effect? _fx;
    private Effect? _pending;            // a moment that came while a bigger one played: it plays right after
    private double _pendingAt;
    private const double PendingFor = 6;
    private bool _music;
    private Rgb _musicColor = new(90, 200, 250);
    private double _level, _target;

    public static readonly Rgb Yellow = new(255, 214, 10);
    public static readonly Rgb Red = new(255, 28, 28);

    public static double DurationOf(LightCue c) => c switch
    {
        LightCue.Level => 1.3,
        LightCue.Notice => 0.9,
        LightCue.Success => 1.4,
        LightCue.Hot => 2.6,
        LightCue.Alert => 1.6,
        LightCue.YellowCard or LightCue.RedCard => 2.6,
        LightCue.Disallowed => 3.0,
        LightCue.FullTime => 3.4,
        LightCue.Penalty => 3.6,
        LightCue.Goal => 4.6,
        LightCue.Test => 3.2,
        _ => 1,
    };

    /// <summary>Starts an effect. A bigger one (goal over a notification) is never cut short by a smaller one; the same one restarts.</summary>
    public bool Trigger(LightCue cue, double now, params Rgb[] colors) => Trigger(cue, now, 0, colors);

    /// <param name="value">Penalty: 1 scored, 0 missed. Full time: 1 won, 0 draw, -1 lost. Level: the level 0..1.</param>
    public bool Trigger(LightCue cue, double now, double value, params Rgb[] colors)
    {
        lock (_gate)
        {
            var cols = new Rgb[Math.Max(1, colors.Length)];
            for (int i = 0; i < cols.Length; i++) cols[i] = (colors.Length > 0 ? colors[i] : DefaultColor(cue)).ForLeds();
            if (_fx != null && now - _fx.Start < _fx.Duration && _fx.Cue > cue)
            {
                // a card during the goal's celebration waits and plays right after it (small things like a notice are just skipped)
                if (cue >= LightCue.Hot) { _pending = new Effect(cue, cols, 0, DurationOf(cue), value); _pendingAt = now; }
                return false;
            }
            _fx = new Effect(cue, cols, now, DurationOf(cue), value);
            return true;
        }
    }

    public static Rgb DefaultColor(LightCue c) => c switch
    {
        LightCue.Alert => new(255, 40, 30),
        LightCue.Hot => new(255, 120, 0),
        LightCue.Success => new(48, 209, 88),
        LightCue.YellowCard => Yellow,
        LightCue.RedCard => Red,
        LightCue.Goal or LightCue.Penalty or LightCue.FullTime => Rgb.White,
        _ => new(90, 200, 250),
    };

    /// <summary>Music: on / off, the album's colour and the bass level 0..1 (smoothed here).</summary>
    public void SetMusic(bool on, Rgb color, double level)
    {
        lock (_gate)
        {
            _music = on;
            _musicColor = color.ForLeds();
            _target = Math.Clamp(level, 0, 1);
        }
    }

    /// <summary>Something is playing on the lights right now.</summary>
    public bool Active(double now)
    {
        lock (_gate) return _music || (_fx != null && now - _fx.Start < _fx.Duration) || (_pending != null && now - _pendingAt < PendingFor);
    }

    /// <summary>Advances the music smoothing once per frame (fast attack, slow release).</summary>
    public void Step(double dt)
    {
        lock (_gate)
        {
            double k = _target > _level ? 1 - Math.Exp(-dt * 22) : 1 - Math.Exp(-dt * 5);
            _level += (_target - _level) * k;
        }
    }

    /// <summary>The colour of the LED at (<paramref name="x"/>, <paramref name="y"/>) at time <paramref name="now"/>,
    /// or null when the lights should be your own again. A strip without rows is y = 0.5.</summary>
    public Rgb? At(double now, double x, double y = 0.5)
    {
        lock (_gate)
        {
            if (_fx != null)
            {
                double t = now - _fx.Start;
                if (t < _fx.Duration) return Play(_fx, t, x, y);
                _fx = null;
            }
            if (_pending != null)
            {
                if (now - _pendingAt < PendingFor) { _fx = _pending with { Start = now }; _pending = null; return Play(_fx, 0, x, y); }
                _pending = null;
            }
            if (!_music) return null;
            // the album colour breathes with the bass; a gentle drift along the keys keeps it alive between beats
            double drift = 0.08 * Math.Sin(now * 1.7 + x * 4 + y * 1.5);
            return _musicColor.Scale(0.22 + 0.78 * Math.Pow(_level, 1.3) + drift);
        }
    }

    private static double Smooth(double e0, double e1, double v)
    {
        double k = Math.Clamp((v - e0) / (e1 - e0), 0, 1);
        return k * k * (3 - 2 * k);
    }

    private static double EaseOut(double v) { v = Math.Clamp(v, 0, 1); return 1 - Math.Pow(1 - v, 3); }

    private static Rgb Play(Effect e, double t, double x, double y)
    {
        var c = e.Colors;
        double d = e.Duration;
        double fadeOut = Math.Clamp((d - t) / 0.35, 0, 1);
        switch (e.Cue)
        {
            case LightCue.Level:
            {
                // the keys fill from the left like a slider
                double edge = Math.Clamp(e.Value, 0, 1) * 1.04 - 0.02;
                double on = 1 - Smooth(edge - 0.02, edge + 0.02, x);
                return c[0].Scale((0.08 + 0.92 * on) * Math.Clamp((d - t) / 0.4, 0, 1));
            }
            case LightCue.Notice:
            {
                double env = t < 0.12 ? t / 0.12 : Math.Pow(Math.Max(0, 1 - (t - 0.12) / (d - 0.12)), 1.5);
                return c[0].Scale(env);
            }
            case LightCue.Alert:
            {
                double p = t % 0.8;
                double env = p < 0.06 ? p / 0.06 : p < 0.36 ? 1 : p < 0.46 ? 1 - (p - 0.36) / 0.1 : 0;
                return c[0].Scale(env);
            }
            case LightCue.Hot:
                return c[0].Scale((0.5 - 0.5 * Math.Cos(2 * Math.PI * t / 1.3)) * fadeOut);
            case LightCue.Success:
            {
                double pos = t / 0.9;
                double band = Math.Exp(-Math.Pow((x - pos) / 0.22, 2));
                double glow = t > 0.9 ? Math.Max(0, 1 - (t - 0.9) / 0.5) * 0.6 : 0;
                return c[0].Scale(Math.Max(band, glow));
            }
            case LightCue.YellowCard:
            case LightCue.RedCard:
            {
                // the referee raises the card: it rises into the middle of the keys, flashes twice, the rest glows faintly
                double rise = 1 - EaseOut(t / 0.38);
                double top = 0.06 + rise * 1.0, bottom = 0.94 + rise * 1.0;
                double inX = Smooth(0.36, 0.40, x) * (1 - Smooth(0.60, 0.64, x));
                double inY = Smooth(top - 0.04, top, y) * (1 - Smooth(bottom, bottom + 0.04, y));
                double card = inX * inY;
                double pulse = t < 0.4 ? 1 : 0.62 + 0.38 * Math.Pow(Math.Abs(Math.Cos((t - 0.4) * Math.PI * 1.6)), 2);
                double ambient = 0.10 * Math.Min(1, t / 0.3);
                return c[0].Scale(Math.Max(card * pulse, ambient) * fadeOut);
            }
            case LightCue.Penalty:
            {
                // the spot beats like a heart, the shot flies to the top corner, then the net: team colours (scored) or a puff (missed)
                const double sx = 0.5, sy = 0.66, gx = 0.93, gy = 0.14;
                var team = c[0]; var white = Rgb.White;
                if (t < 1.6)
                {
                    double beat = t % 0.8;
                    double heart = Math.Exp(-Math.Pow((beat - 0.05) / 0.06, 2)) + 0.7 * Math.Exp(-Math.Pow((beat - 0.27) / 0.06, 2));
                    double r = Math.Sqrt(Math.Pow((x - sx) * 1.0, 2) + Math.Pow((y - sy) * 0.45, 2));
                    double spot = Math.Exp(-Math.Pow(r / (0.065 + 0.035 * heart), 2));
                    return white.Scale(Math.Max(0.04, spot * (0.45 + 0.55 * heart)));
                }
                if (t < 2.0)
                {
                    double k = EaseOut((t - 1.6) / 0.4);
                    double bx = sx + (gx - sx) * k, by = sy + (gy - sy) * k;
                    double r = Math.Sqrt(Math.Pow(x - bx, 2) + Math.Pow((y - by) * 0.45, 2));
                    double trail = Math.Exp(-Math.Pow(r / 0.07, 2));
                    return white.Scale(Math.Max(0.03, trail));
                }
                double tt = t - 2.0;
                double dist = Math.Sqrt(Math.Pow(x - gx, 2) + Math.Pow((y - gy) * 0.45, 2));
                if (e.Value > 0)
                {
                    // a ring of colour bursts out of the corner and floods the keys
                    double ring = Math.Exp(-Math.Pow((dist - tt * 1.4) / 0.14, 2));
                    double flood = Smooth(0, 0.5, tt) * 0.75;
                    var col = c.Length > 1 && ((int)Math.Floor(dist * 6 - tt * 5) & 1) == 1 ? c[1] : team;
                    return Rgb.Lerp(col.Scale(Math.Max(ring, flood)), white, ring * 0.35).Scale(fadeOut);
                }
                double puff = Math.Exp(-Math.Pow(dist / (0.1 + tt * 0.25), 2)) * Math.Max(0, 1 - tt / 0.9);
                return white.Scale(puff * 0.8);
            }
            case LightCue.Disallowed:
            {
                // VAR: the referee draws the TV screen in the air (a purple frame), then the team's goal light flickers and goes out
                var purple = new Rgb(175, 82, 222);
                if (t < 1.0)
                {
                    double k = EaseOut(t / 0.7);
                    double fx = Math.Abs(x - 0.5) / 0.36, fy = Math.Abs(y - 0.5) / 0.4;
                    double frame = Math.Exp(-Math.Pow((Math.Max(fx, fy) - 1) / 0.12, 2));
                    // the frame is drawn round from the top-left corner
                    double ang = (Math.Atan2(y - 0.5, x - 0.5) + Math.PI * 1.75) % (Math.PI * 2) / (Math.PI * 2);
                    return purple.Scale(frame * (ang <= k ? 1 : 0) + 0.05);
                }
                double tt = t - 1.0;
                double flicker = tt < 0.6 ? (Math.Sin(tt * 55) > 0 ? 1 : 0.25) : 1;
                double line = (tt - 0.5) / (d - 1.6);                // the light sinks from the top down and is gone
                double lit = Smooth(line - 0.15, line, y);
                return c[0].Scale(0.85 * flicker * lit * fadeOut);
            }
            case LightCue.FullTime:
            {
                if (e.Value > 0)
                {
                    // victory: the team's colours wave across the keys
                    double f = x * 2.2 + y * 0.8 - t * 2.0;
                    int i = (int)Math.Floor(f);
                    var col = c[((i % c.Length) + c.Length) % c.Length];
                    double wave = 0.55 + 0.45 * Math.Sin((x * 3 - t * 4) * Math.PI);
                    return col.Scale(wave * Math.Min(1, t / 0.25) * fadeOut);
                }
                if (e.Value < 0)
                {
                    // a loss: the light comes down like a curtain and fades
                    double line = t / (d * 0.8);
                    double lit = Smooth(line - 0.12, line, y);
                    return new Rgb(180, 30, 30).Scale(lit * 0.55 * fadeOut);
                }
                return Rgb.White.Scale((0.5 - 0.5 * Math.Cos(2 * Math.PI * t / 1.6)) * 0.85 * fadeOut);
            }
            case LightCue.Goal:
            {
                if (t < 0.22) return Rgb.White.Scale(t / 0.22);
                if (t < 0.45) return Rgb.Lerp(Rgb.White, c[0], (t - 0.22) / 0.23);
                double tt = t - 0.45;
                int n = c.Length;
                double f = x * 2.5 + y * 0.7 - tt * 2.4;
                int i = (int)Math.Floor(f);
                double frac = f - i;
                var a = c[((i % n) + n) % n]; var b = c[(((i + 1) % n) + n) % n];
                var col = Rgb.Lerp(a, b, Math.Clamp((frac - 0.8) / 0.2, 0, 1));
                double pulse = 0.6 + 0.4 * Math.Abs(Math.Cos(tt * Math.PI * 2.0));
                return col.Scale(pulse * fadeOut);
            }
            case LightCue.Test:
                return Rgb.Hue(x * 0.8 + y * 0.2 + t * 0.6).Scale(fadeOut);
        }
        return c[0];
    }

    /// <summary>One colour per LED for a strip of <paramref name="count"/> LEDs (null = give the lights back).</summary>
    public Rgb[]? Frame(double now, int count)
    {
        if (count <= 0) return null;
        var arr = new Rgb[count];
        for (int i = 0; i < count; i++)
        {
            var c = At(now, count == 1 ? 0.5 : (double)i / (count - 1));
            if (c == null) return null;
            arr[i] = c.Value;
        }
        return arr;
    }

    /// <summary>One colour per LED at the given places (null = give the lights back).</summary>
    public Rgb[]? Frame(double now, IReadOnlyList<(double X, double Y)> places)
    {
        if (places.Count == 0) return null;
        var arr = new Rgb[places.Count];
        for (int i = 0; i < places.Count; i++)
        {
            var c = At(now, places[i].X, places[i].Y);
            if (c == null) return null;
            arr[i] = c.Value;
        }
        return arr;
    }

    /// <summary>A grid of colours (rows × columns, row by row), for previews and the promo video.</summary>
    public Rgb[]? Grid(double now, int cols, int rows)
    {
        var places = new List<(double, double)>(cols * rows);
        for (int r = 0; r < rows; r++)
            for (int col = 0; col < cols; col++) places.Add(((double)col / (cols - 1), rows == 1 ? 0.5 : (double)r / (rows - 1)));
        return Frame(now, places);
    }

    /// <summary>The team's colours for a goal: its kit colour and white; a white kit gets gold so the sweep is visible.</summary>
    public static Rgb[] GoalColors(uint teamArgb)
    {
        var team = Rgb.FromArgb(teamArgb);
        bool white = team.R > 225 && team.G > 225 && team.B > 225;
        return white ? new[] { Rgb.White, new Rgb(255, 184, 28) } : new[] { team, Rgb.White };
    }

    /// <summary>Full time for my team: 1 won, 0 draw, -1 lost.</summary>
    public static int Result(FootballMatch m, bool mineIsHome) =>
        Math.Sign(mineIsHome ? m.HomeScore - m.AwayScore : m.AwayScore - m.HomeScore);
}

/// <summary>Logitech's lighting SDK takes 0..100 per channel.</summary>
public static class LedPercent
{
    public static (int R, int G, int B) Of(Rgb c) => ((int)Math.Round(c.R / 2.55), (int)Math.Round(c.G / 2.55), (int)Math.Round(c.B / 2.55));
}

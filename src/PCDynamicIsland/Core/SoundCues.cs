using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace PCDynamicIsland.Core;

public enum Cue { Goal, Whistle, Reminder, Timer, Pop, Welcome, Break, Connect, Cannon }

/// <summary>
/// The island's own sounds, synthesized (no audio files): short, soft, each with its own character. And the rules that keep them
/// smart: during a call or a focus session, at night or while you're away only what you asked for (timers, reminders) speaks,
/// and never the same cue twice in a row within a few seconds. Pure logic.
/// </summary>
public static class SoundCues
{
    public const int Rate = 44100;

    public static bool IsQuietHour(int hour, int start, int end) =>
        start != end && (start < end ? hour >= start && hour < end : hour >= start || hour < end);

    /// <summary>Whether to play, and how loud relative to the user's volume (0..1).</summary>
    public static (bool Play, double Gain) Decide(Cue c, bool enabled, bool onCall, bool focusRunning, bool away, int hour, int quietStart, int quietEnd)
    {
        if (!enabled || away) return (false, 0);
        bool asked = c is Cue.Timer or Cue.Reminder or Cue.Cannon;          // things the user set up themselves
        if (onCall) return asked ? (true, 0.45) : (false, 0);
        if (focusRunning && !asked && c != Cue.Break) return (false, 0);
        if (IsQuietHour(hour, quietStart, quietEnd)) return asked ? (true, 0.55) : (false, 0);
        return (true, 1);
    }

    /// <summary>Same cue within 4 s is dropped (a burst of goals, several downloads at once).</summary>
    public static bool NotRepeated(Cue c, DateTime nowUtc, Dictionary<Cue, DateTime> last)
    {
        if (last.TryGetValue(c, out var t) && (nowUtc - t).TotalSeconds < 4) return false;
        last[c] = nowUtc;
        return true;
    }

    private static readonly double C5 = 523.25, D5 = 587.33, E5 = 659.25, G5 = 783.99, A5 = 880, B5 = 987.77, C6 = 1046.5, E6 = 1318.5, G4 = 392, G6 = 1568;

    /// <summary>(start s, frequency Hz, length s, level) notes of each cue.</summary>
    public static (double At, double Hz, double Len, double Level)[] Notes(Cue c) => c switch
    {
        Cue.Goal => new[] { (0.0, C5, 0.16, 0.8), (0.09, E5, 0.16, 0.8), (0.18, G5, 0.18, 0.85), (0.28, C6, 0.55, 1.0), (0.30, E6, 0.5, 0.35), (0.42, G6, 0.35, 0.2) },
        Cue.Whistle => new[] { (0.0, 2200.0, 0.12, 0.35), (0.16, 2200.0, 0.32, 0.4) },
        Cue.Reminder => new[] { (0.0, E6, 0.45, 0.7), (0.2, B5, 0.6, 0.6) },
        Cue.Timer => new[] { (0.0, A5, 0.25, 0.7), (0.22, A5, 0.25, 0.7), (0.44, E6, 0.5, 0.7) },
        Cue.Pop => new[] { (0.0, 900.0, 0.09, 0.6), (0.04, 1400.0, 0.12, 0.5) },
        Cue.Welcome => new[] { (0.0, G4, 0.3, 0.55), (0.12, C5, 0.3, 0.6), (0.24, E5, 0.55, 0.65) },
        Cue.Break => new[] { (0.0, E5, 0.35, 0.55), (0.2, C5, 0.6, 0.5) },
        Cue.Connect => new[] { (0.0, G5, 0.22, 0.5), (0.11, C6, 0.45, 0.55) },
        _ => Array.Empty<(double, double, double, double)>()
    };

    /// <summary>The sound of a goal replay, in time with its drawing: a soft knock for each pass, a thump for the shot, the swish of the
    /// net as the ball hits it (on the pitch and again from behind the shooter) and a small shimmer after.</summary>
    public static byte[] MoveTrack(GoalMove m, double volume)
    {
        double hit = GoalStage.HitAt(m), again = GoalStage.CutInAt(m) + 0.95;
        int count = (int)(Rate * (again + 0.9));
        var buf = new double[count];
        var rnd = new Random(21);
        void Add(double at, double len, Func<double, double> wave)
        {
            int s0 = (int)(at * Rate), n = (int)(len * Rate);
            for (int i = 0; i < n && s0 + i < count && s0 + i >= 0; i++) buf[s0 + i] += wave((double)i / Rate);
        }
        void Knock(double at, double level) => Add(at, 0.06, t => level * Math.Exp(-t * 75) * (Math.Sin(2 * Math.PI * 210 * t) + 0.5 * (rnd.NextDouble() * 2 - 1)));
        void Thump(double at) => Add(at, 0.2, t => 1.4 * Math.Exp(-t * 22) * Math.Sin(2 * Math.PI * (95 - 180 * t) * t) + 0.5 * Math.Exp(-t * 160) * (rnd.NextDouble() * 2 - 1));
        void Swish(double at, double level)
        {
            double low = 0, prev = 0;
            Add(at, 0.55, t =>
            {
                double noise = rnd.NextDouble() * 2 - 1, high = noise - prev; prev = noise;        // brighter
                low += 0.35 * (high - low);                                                          // not harsh
                return level * Math.Min(1, t / 0.025) * Math.Exp(-t * 7.5) * low * 2.2;
            });
        }
        // a penalty or a free kick: the referee's whistle as the taker steps back, before the run-up
        if (GoalStage.Prelude(m) > 0 && GoalMoves.KindOf(m) is GoalKind.Penalty or GoalKind.FreeKick)
        {
            double at = GoalStage.StrikeAt(m) - GoalStage.RunUp(m) - 0.2;
            Add(at, 0.42, t =>
            {
                double env = Math.Min(1, t / 0.012) * Math.Exp(-Math.Max(0, t - 0.26) * 16);
                return 0.3 * env * (Math.Sin(2 * Math.PI * 2850 * t + 4.2 * Math.Sin(2 * Math.PI * 38 * t)) + 0.25 * Math.Sin(2 * Math.PI * 5700 * t) + 0.06 * (rnd.NextDouble() * 2 - 1));
            });
        }
        for (int i = 0; i < m.Steps.Count; i++)
        {
            var kind = m.Steps[i].Kind;
            double at = GoalStage.StartOf(m, i);
            if (kind is MoveKind.Pass or MoveKind.Cross) Knock(at, 0.5);
            else if (kind is MoveKind.Shot or MoveKind.Goal) Thump(at);
        }
        Swish(hit, 0.9);
        Thump(again - 0.95);
        Swish(again, 0.7);
        foreach (var (f, d) in new[] { (C6, 0.0), (E6, 0.07), (G6, 0.14) })
            Add(again + 0.1 + d, 0.6, t => 0.16 * Math.Min(1, t / 0.01) * Math.Exp(-t * 6) * Math.Sin(2 * Math.PI * f * t));
        return Pcm(buf, volume);
    }

    /// <summary>16-bit mono PCM WAV: bell-like notes (fundamental + soft overtones, quick attack, exponential decay).</summary>
    public static byte[] Wav(Cue c, double volume)
    {
        if (c == Cue.Cannon) return Boom(volume);
        var notes = Notes(c);
        double total = 0;
        foreach (var n in notes) total = Math.Max(total, n.At + n.Len);
        int count = (int)(Rate * (total + 0.05));
        var buf = new double[count];
        foreach (var (at, hz, len, level) in notes)
        {
            int s0 = (int)(at * Rate), sn = (int)(len * Rate);
            for (int i = 0; i < sn && s0 + i < count; i++)
            {
                double t = (double)i / Rate;
                double env = Math.Min(1, t / 0.006) * Math.Exp(-t * (c == Cue.Whistle ? 9 : 5.5) / Math.Max(0.15, len));
                double w = Math.Sin(2 * Math.PI * hz * t) + 0.28 * Math.Sin(4 * Math.PI * hz * t) + 0.08 * Math.Sin(6 * Math.PI * hz * t);
                if (c == Cue.Whistle) w += 0.3 * Math.Sin(2 * Math.PI * (hz + 35 * Math.Sin(2 * Math.PI * 28 * t)) * t);   // a little trill
                buf[s0 + i] += w * env * level;
            }
        }
        return Pcm(buf, volume);
    }

    /// <summary>The iftar cannon: a deep thud with its crack, and one echo coming back off the buildings.</summary>
    private static byte[] Boom(double volume)
    {
        var buf = new double[(int)(Rate * 1.18)];
        var rnd = new Random(7);
        void Shot(double at, double level)
        {
            double low = 0;
            int from = (int)(at * Rate);
            for (int i = 0; from + i < buf.Length; i++)
            {
                double t = (double)i / Rate, noise = rnd.NextDouble() * 2 - 1;
                low += 0.045 * (noise - low);                                    // the rumble: noise with the highs taken off
                double thud = Math.Sin(2 * Math.PI * (62 - 18 * Math.Min(1, t)) * t) * Math.Exp(-t * 4.2);
                buf[from + i] += level * Math.Min(1, t / 0.004) * (thud + 3.2 * low * Math.Exp(-t * 4.6) + 0.6 * noise * Math.Exp(-t * 55));
            }
        }
        Shot(0, 1);
        Shot(0.42, 0.28);
        for (int i = 0, n = Rate / 8; i < n; i++) buf[buf.Length - n + i] *= 1 - i / (double)n;      // no click at the end
        return Pcm(buf, volume);
    }

    /// <summary>The samples as a 16-bit mono WAV, the loudest brought to the same level for every sound.</summary>
    private static byte[] Pcm(double[] buf, double volume)
    {
        int count = buf.Length;
        double peak = 1e-9;
        foreach (var v in buf) peak = Math.Max(peak, Math.Abs(v));
        double gain = Math.Clamp(volume, 0, 1) * 0.42 / peak * 32767;
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.ASCII);
        bw.Write("RIFF"u8); bw.Write(36 + count * 2); bw.Write("WAVE"u8);
        bw.Write("fmt "u8); bw.Write(16); bw.Write((short)1); bw.Write((short)1); bw.Write(Rate); bw.Write(Rate * 2); bw.Write((short)2); bw.Write((short)16);
        bw.Write("data"u8); bw.Write(count * 2);
        foreach (var v in buf) bw.Write((short)Math.Clamp(Math.Round(v * gain), short.MinValue, short.MaxValue));
        bw.Flush();
        return ms.ToArray();
    }
}

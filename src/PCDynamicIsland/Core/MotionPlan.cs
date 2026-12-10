using System;
using System.Collections.Generic;
using System.Linq;

namespace PCDynamicIsland.Core;

/// <summary>How a motion eases into place.</summary>
public enum MotionEase { Silk, Soft, Glide, Whip, Back, Settle, Elastic, Anticipate }

/// <summary>How a piece of motion feels. A battery card arrives calmly, a goal lively, a warning snappily; a choreography is drawn from the feel.</summary>
public enum Feel { Silk, Calm, Lively, Snappy, Liquid }

/// <summary>How much the island moves (a setting): 0 = the plain motion the island always had, 1 = comfortable (soft, small, never dizzy), 2 = expressive.</summary>
public enum MotionRichness { Off = 0, Comfortable = 1, Expressive = 2 }

/// <summary>
/// Where a thing starts before it comes to rest, and how it gets there: an offset (layout units), a scale, a turn (degrees), a skew and an
/// opacity, over some milliseconds with an ease. Written for an island that grows from the right and from below; <see cref="Flow"/> turns it
/// to the side the island really opens from.
/// </summary>
public readonly record struct MotionStep(string Name, double Dx = 0, double Dy = 0, double Sx = 1, double Sy = 1, double Rot = 0, double Skew = 0,
    double Op = 0, double Ms = 360, MotionEase Ease = MotionEase.Silk, double Over = 0.3, double OriginX = 0.5, double OriginY = 0.5)
{
    /// <summary>The step as seen from the island's open side: <paramref name="hx"/> is the side it hugs (+1 right, -1 left, 0 middle: as written),
    /// <paramref name="vy"/> the way it grows (+1 upward from a bottom edge, -1 downward from a top edge). Moves, turns and skews follow them.</summary>
    public MotionStep Flow(int hx, int vy)
    {
        int h = hx == 0 ? 1 : hx;
        return this with
        {
            Dx = Dx * h, Dy = Dy * vy, Rot = Rot * h, Skew = Skew * h,
            OriginX = hx > 0 ? 1 - OriginX : OriginX,
            OriginY = vy > 0 ? 1 - OriginY : OriginY,
        };
    }

    /// <summary>The step kept comfortable: turns, skews, overshoot, scale and distance stay small, and nothing is quicker than a blink.
    /// Expressive keeps it as written; Off leaves nothing to play.</summary>
    public MotionStep Tame(MotionRichness level) => level switch
    {
        MotionRichness.Expressive => this,
        _ => this with
        {
            Dx = Math.Clamp(Dx, -30, 30), Dy = Math.Clamp(Dy, -22, 22), Rot = Math.Clamp(Rot, -9, 9), Skew = Math.Clamp(Skew, -10, 10),
            Sx = Math.Clamp(Sx, 0.72, 1.22), Sy = Math.Clamp(Sy, 0.72, 1.22), Over = Math.Min(Over, 0.34), Ms = Math.Max(Ms, 220),
        },
    };

    /// <summary>True when the step really moves something.</summary>
    public bool Moves => Dx != 0 || Dy != 0 || Sx != 1 || Sy != 1 || Rot != 0 || Skew != 0 || Op < 1;
}

/// <summary>A card's arrival: one step for the icon tile, one for the texts, one for the body and bar, one for the buttons, a delay between
/// them, and an optional flourish played on the icon once it is there.</summary>
public sealed record Choreo(string Name, Feel[] Feels, string Tile, string Text, string Body, string Buttons, int Stagger, string? Flourish = null);

/// <summary>The island's motion library: every entrance, exit, flourish and choreography by name. Pure data, so it can be checked.</summary>
public static class MotionCatalog
{
    private static MotionStep S(string name, double dx = 0, double dy = 0, double s = 1, double rot = 0, double skew = 0, double ms = 360, MotionEase e = MotionEase.Silk,
        double over = 0.3, double sx = 0, double sy = 0, double ox = 0.5, double oy = 0.5, double op = 0) =>
        new(name, dx, dy, sx > 0 ? sx : s, sy > 0 ? sy : s, rot, skew, op, ms, e, over, ox, oy);

    /// <summary>How things arrive (37).</summary>
    public static readonly MotionStep[] Entrances =
    {
        S("rise", dy: 12, ms: 380),
        S("float-up", dy: 18, ms: 520, e: MotionEase.Glide),
        S("drift-in", dx: 22, ms: 360),
        S("sweep-in", dx: 40, skew: -10, ms: 320, e: MotionEase.Whip),
        S("slide-snap", dx: 30, ms: 340, e: MotionEase.Back, over: 0.35),
        S("spring-up", dy: 16, ms: 560, e: MotionEase.Elastic),
        S("settle-down", dy: -10, ms: 420, e: MotionEase.Settle),
        S("swoop", dx: 20, dy: 12, ms: 400, e: MotionEase.Soft),
        S("arc-in", dx: 26, dy: 10, rot: 4, ms: 440),
        S("pop", s: 0.6, ms: 420, e: MotionEase.Back, over: 0.55),
        S("pop-soft", s: 0.8, ms: 380, e: MotionEase.Settle),
        S("bloom", s: 1.14, ms: 460),
        S("inflate", s: 0.3, ms: 520, e: MotionEase.Back, over: 0.9),
        S("unfold-y", sy: 0.5, ms: 420, e: MotionEase.Back, over: 0.25, oy: 0),
        S("unfold-x", sx: 0.5, ms: 400, e: MotionEase.Back, over: 0.2, ox: 0),
        S("flip-x", sx: 0.02, ms: 380, e: MotionEase.Soft),
        S("flip-y", sy: 0.02, ms: 380, e: MotionEase.Soft),
        S("swing-in", dy: 6, rot: -9, ms: 460, e: MotionEase.Settle, ox: 0, oy: 0),
        S("tilt-in", dy: 10, rot: 6, ms: 420),
        S("wobble-in", rot: -14, s: 0.8, ms: 620, e: MotionEase.Elastic),
        S("skew-slide", dx: 28, skew: 16, ms: 340, e: MotionEase.Whip),
        S("shear-rise", dy: 14, skew: -8, ms: 400),
        S("zoom-out", s: 1.35, ms: 360, e: MotionEase.Whip),
        S("squash-drop", dy: -10, sx: 1.18, sy: 0.8, ms: 420, e: MotionEase.Settle),
        S("stretch-rise", dy: 14, sx: 0.88, sy: 1.16, ms: 440, e: MotionEase.Settle),
        S("elastic-x", dx: 18, ms: 560, e: MotionEase.Elastic),
        S("breathe-in", s: 0.94, ms: 600, e: MotionEase.Glide),
        S("slow-fade", ms: 520, e: MotionEase.Glide),
        S("snap", s: 0.9, ms: 220, e: MotionEase.Whip),
        S("stamp", s: 1.5, ms: 300, e: MotionEase.Settle, over: 0.3),
        S("corkscrew", rot: -20, s: 0.6, ms: 520, e: MotionEase.Back, over: 0.5),
        S("spin-settle", rot: -35, s: 0.7, ms: 520, e: MotionEase.Settle),
        S("drop-bounce", dy: -22, ms: 640, e: MotionEase.Elastic),
        S("lift-off", dy: 8, s: 1.06, ms: 460),
        S("glide-back", dx: -20, ms: 380),
        S("anticipate", dx: 16, ms: 420, e: MotionEase.Anticipate, over: 0.4),
        S("hush", dy: 5, ms: 700, e: MotionEase.Glide),
    };

    /// <summary>How things leave (12): the step is where they go, and they ease in.</summary>
    public static readonly MotionStep[] Exits =
    {
        S("sink", s: 0.94, ms: 160), S("lift", dy: -6, ms: 170), S("slide-away", dx: 18, ms: 170), S("shrink", s: 0.86, ms: 190),
        S("fold-y", sy: 0.86, ms: 180, oy: 0), S("fall", dy: 10, ms: 200), S("whoosh", dx: 30, skew: 8, ms: 160), S("puff", s: 1.06, ms: 150),
        S("tilt-out", dy: 6, rot: 4, ms: 180), S("collapse-x", sx: 0.8, ms: 170), S("swish", dx: -16, ms: 160), S("dissolve", ms: 140),
    };

    /// <summary>What an icon does once it is there (10), played on the glyph: scale and turn keyframes (scale, degrees) over milliseconds.</summary>
    public static readonly (string Name, double[] Scale, double[] Turn, double[] Rise, double Ms)[] Flourishes =
    {
        ("pulse", new[] { 1, 1.14, 1 }, new double[] { 0, 0, 0 }, new double[] { 0, 0, 0 }, 380),
        ("heartbeat", new[] { 1, 1.16, 1, 1.1, 1 }, new double[] { 0, 0, 0, 0, 0 }, new double[] { 0, 0, 0, 0, 0 }, 640),
        ("wiggle", new double[] { 1, 1, 1, 1, 1 }, new double[] { 0, -9, 7, -4, 0 }, new double[] { 0, 0, 0, 0, 0 }, 520),
        ("bounce", new double[] { 1, 1, 1, 1, 1 }, new double[] { 0, 0, 0, 0, 0 }, new double[] { 0, -7, 0, -3, 0 }, 520),
        ("nod", new double[] { 1, 1, 1 }, new double[] { 0, 6, 0 }, new double[] { 0, 3, 0 }, 420),
        ("spin", new double[] { 1, 1, 1 }, new double[] { 0, 180, 360 }, new double[] { 0, 0, 0 }, 760),
        ("shine", new[] { 1, 1.06, 1 }, new double[] { 0, 0, 0 }, new double[] { 0, 0, 0 }, 420),
        ("jelly", new[] { 1, 1.12, 0.92, 1.05, 1 }, new double[] { 0, 0, 0, 0, 0 }, new double[] { 0, 0, 0, 0, 0 }, 560),
        ("swing", new double[] { 1, 1, 1, 1, 1 }, new double[] { 0, -12, 9, -5, 0 }, new double[] { 0, 0, 0, 0, 0 }, 700),
        ("tada", new[] { 1, 0.92, 1.12, 1.12, 1 }, new double[] { 0, -4, 4, -3, 0 }, new double[] { 0, 0, 0, 0, 0 }, 640),
    };

    /// <summary>How the content of a card arrives, as a whole (24). Each is drawn for the feels it suits.</summary>
    public static readonly Choreo[] Choreos =
    {
        new("cascade", F(Feel.Silk, Feel.Calm, Feel.Lively), "pop", "drift-in", "rise", "drift-in", 55),
        new("rise-stack", F(Feel.Silk, Feel.Calm, Feel.Liquid), "pop-soft", "rise", "rise", "rise", 50),
        new("drop-stack", F(Feel.Lively, Feel.Snappy), "squash-drop", "settle-down", "settle-down", "settle-down", 50, "bounce"),
        new("fan", F(Feel.Lively, Feel.Liquid), "inflate", "sweep-in", "swoop", "sweep-in", 40, "pulse"),
        new("curtain", F(Feel.Silk, Feel.Snappy), "flip-x", "unfold-x", "unfold-y", "unfold-x", 60),
        new("spring-chain", F(Feel.Lively), "spring-up", "elastic-x", "spring-up", "elastic-x", 55, "jelly"),
        new("swing-bar", F(Feel.Lively, Feel.Liquid), "swing-in", "tilt-in", "tilt-in", "tilt-in", 55, "swing"),
        new("bloom-all", F(Feel.Calm, Feel.Silk, Feel.Liquid), "bloom", "bloom", "bloom", "bloom", 35),
        new("whip", F(Feel.Snappy), "snap", "sweep-in", "sweep-in", "skew-slide", 35),
        new("float", F(Feel.Calm, Feel.Silk), "float-up", "float-up", "hush", "hush", 70),
        new("stretch", F(Feel.Liquid, Feel.Lively), "stretch-rise", "shear-rise", "shear-rise", "shear-rise", 50, "jelly"),
        new("wobble", F(Feel.Lively), "wobble-in", "arc-in", "arc-in", "arc-in", 50, "wiggle"),
        new("stamp", F(Feel.Snappy, Feel.Lively), "stamp", "zoom-out", "zoom-out", "zoom-out", 40),
        new("slide-snap", F(Feel.Snappy, Feel.Lively, Feel.Liquid), "pop", "slide-snap", "slide-snap", "slide-snap", 45),
        new("lift", F(Feel.Calm, Feel.Silk, Feel.Liquid), "lift-off", "lift-off", "float-up", "lift-off", 60, "shine"),
        new("diagonal", F(Feel.Liquid, Feel.Silk), "swoop", "swoop", "swoop", "swoop", 65),
        new("unfold", F(Feel.Silk, Feel.Calm), "unfold-y", "unfold-y", "unfold-y", "unfold-y", 45),
        new("breathe", F(Feel.Calm), "breathe-in", "slow-fade", "slow-fade", "slow-fade", 80),
        new("corkscrew", F(Feel.Lively), "corkscrew", "skew-slide", "skew-slide", "skew-slide", 50, "tada"),
        new("tilt", F(Feel.Liquid, Feel.Silk), "tilt-in", "tilt-in", "arc-in", "tilt-in", 55),
        new("settle", F(Feel.Calm, Feel.Lively), "settle-down", "settle-down", "settle-down", "settle-down", 55, "nod"),
        new("anticipate", F(Feel.Snappy, Feel.Liquid), "pop-soft", "anticipate", "anticipate", "anticipate", 45),
        new("spin-in", F(Feel.Lively, Feel.Snappy), "spin-settle", "glide-back", "rise", "glide-back", 50, "spin"),
        new("echo", F(Feel.Silk, Feel.Calm, Feel.Liquid), "pop-soft", "drift-in", "hush", "drift-in", 60, "heartbeat"),
    };

    private static Feel[] F(params Feel[] f) => f;

    public static MotionStep Entrance(string name) => Entrances.First(s => s.Name == name);
    public static MotionStep Exit(string name) => Exits.First(s => s.Name == name);

    /// <summary>The entrances that suit a whole panel arriving (a card, the player): gentle, short, no turning.</summary>
    public static readonly string[] PanelEntrances = { "rise", "float-up", "drift-in", "pop-soft", "bloom", "unfold-y", "breathe-in", "lift-off", "settle-down", "swoop", "hush", "slide-snap" };

    /// <summary>The feel of an activity: what kind of arrival suits it.</summary>
    public static Feel FeelFor(IslandKind? widget, bool media, bool notice, bool goal)
    {
        if (goal) return Feel.Lively;
        if (media) return Feel.Liquid;
        if (notice) return Feel.Lively;
        return widget switch
        {
            IslandKind.Battery or IslandKind.Weather or IslandKind.Calendar or IslandKind.Thermal => Feel.Calm,
            IslandKind.SystemStats or IslandKind.Network or IslandKind.GpuStats => Feel.Snappy,
            IslandKind.Timer or IslandKind.Shelf or IslandKind.Update => Feel.Silk,
            IslandKind.Football => Feel.Lively,
            _ => Feel.Silk,
        };
    }

    /// <summary>The number of different things the library can play: steps, exits, flourishes and choreographies.</summary>
    public static int Designs => Entrances.Length + Exits.Length + Flourishes.Length + Choreos.Length;
}

/// <summary>Chooses what plays: never the same choreography twice running in a channel, and the same app always arrives its own way.</summary>
public sealed class MotionDirector
{
    private readonly Random _rng;
    private readonly Dictionary<string, List<string>> _recent = new();

    public MotionDirector(int? seed = null) => _rng = seed is int s ? new Random(s) : new Random();

    /// <summary>One of <paramref name="options"/>, not one of the last <paramref name="avoid"/> picked in the channel (when there is a choice).</summary>
    public T Pick<T>(string channel, IReadOnlyList<T> options, Func<T, string> name, int avoid = 2)
    {
        if (options.Count == 0) throw new ArgumentException("nothing to pick from", nameof(options));
        if (!_recent.TryGetValue(channel, out var last)) _recent[channel] = last = new List<string>();
        var fresh = options.Where(o => !last.Contains(name(o))).ToList();
        var pick = fresh.Count > 0 ? fresh[_rng.Next(fresh.Count)] : options[_rng.Next(options.Count)];
        last.Add(name(pick));
        while (last.Count > Math.Min(avoid, Math.Max(0, options.Count - 1))) last.RemoveAt(0);
        return pick;
    }

    public Choreo Choreo(Feel feel, string channel = "card")
    {
        var set = MotionCatalog.Choreos.Where(c => c.Feels.Contains(feel)).ToList();
        return Pick(channel, set.Count > 0 ? set : MotionCatalog.Choreos.ToList(), c => c.Name);
    }

    /// <summary>An app's own way of arriving: the same key always gives the same choreography (so you know who is calling by how it comes in).</summary>
    public static Choreo Signature(string key, Feel feel = Feel.Lively)
    {
        var set = MotionCatalog.Choreos.Where(c => c.Feels.Contains(feel)).ToList();
        return set[(int)(StableHash(key) % (uint)set.Count)];
    }

    public MotionStep Exit(string channel = "exit") => Pick(channel, MotionCatalog.Exits, s => s.Name);

    public MotionStep PanelEntrance(Feel feel)
    {
        var names = MotionCatalog.PanelEntrances;
        return MotionCatalog.Entrance(Pick("panel", names, n => n));
    }

    public static uint StableHash(string s)
    {
        uint h = 2166136261;
        foreach (char ch in s.ToLowerInvariant()) { h ^= ch; h *= 16777619; }
        return h;
    }
}

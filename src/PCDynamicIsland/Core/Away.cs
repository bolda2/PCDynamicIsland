using System;
using System.Collections.Generic;
using System.Linq;

namespace PCDynamicIsland.Core;

public enum AwayChange { None, Left, Back }

/// <summary>Away = the screen is locked, or no keyboard / mouse for <c>awayMinutes</c>. Back = unlocked and input again. Pure logic.</summary>
public sealed class AwayTracker
{
    private DateTime _since;
    public bool Away { get; private set; }

    public (AwayChange Change, TimeSpan Duration) Update(double idleSeconds, bool locked, DateTime nowUtc, int awayMinutes)
    {
        if (!Away)
        {
            if (!locked && (awayMinutes <= 0 || idleSeconds < awayMinutes * 60)) return (AwayChange.None, TimeSpan.Zero);
            Away = true;
            // idle-based: the absence started when the last input happened, not when we noticed it
            _since = locked ? nowUtc : nowUtc - TimeSpan.FromSeconds(idleSeconds);
            return (AwayChange.Left, TimeSpan.Zero);
        }
        if (locked || idleSeconds >= 10) return (AwayChange.None, TimeSpan.Zero);
        Away = false;
        return (AwayChange.Back, nowUtc - _since);
    }
}

/// <summary>
/// What happened while you were away, grouped so it reads in one glance: notifications per app (with the latest message),
/// goals and full-time results, finished downloads, reminders that went off. Volume, songs and other passing things are left out.
/// </summary>
public sealed class AwayDigest
{
    private readonly List<(string App, int Count, string Last)> _apps = new();
    private readonly List<string> _football = new(), _other = new();
    private int _downloads, _reminders;

    public bool Any => _apps.Count > 0 || _football.Count > 0 || _other.Count > 0;

    public void Add(IslandRequest r)
    {
        if (r.Kind == IslandKind.Notification && r.Key.StartsWith("n:", StringComparison.Ordinal))
        {
            string app = r.Key[2..].Split('|')[0];
            if (app is "reminder" or "timer") { _reminders++; Other("⏰ " + r.Title); return; }
            if (app is "reminder-set" or "focus") return;                     // our own confirmations
            int i = _apps.FindIndex(a => a.App == app);
            string last = r.Subtitle.Length > 0 ? $"{r.Title}: {r.Subtitle}" : r.Title;
            if (i >= 0) _apps[i] = (app, _apps[i].Count + 1, last); else _apps.Add((app, 1, last));
            return;
        }
        if (r.Match is { Kind: MatchViewKind.Goal, Tag: "replay" }) return;     // a goal's replay is not another goal
        if (r.Match is { Kind: MatchViewKind.Goal }) { Football(MissedRecap.Line(r)); return; }
        if (r.Match is { Kind: MatchViewKind.Update, Tag: "fulltime" } u && u.Match is { } m) { Football($"🏁 FT {m.HomeTag} {m.HomeScore}-{m.AwayScore} {m.AwayTag}"); return; }
        if (r.Kind == IslandKind.Shelf && r.Key.StartsWith("dl:", StringComparison.Ordinal)) { _downloads++; Other("📥 " + r.Title); return; }
        if (r.Key.StartsWith("net:", StringComparison.Ordinal) || r.Key.StartsWith("netback:", StringComparison.Ordinal)) { Other("📶 " + r.Title + (r.Subtitle.Length > 0 ? " - " + r.Subtitle : "")); return; }
        if (r.Kind == IslandKind.Discord && r.Voice != null) { Other($"🎧 Voice: {r.Voice.Name}"); return; }
    }

    private void Football(string line) { if (line.Length > 0 && !_football.Contains(line)) _football.Add(line); }
    private void Other(string line) { if (!_other.Contains(line)) _other.Add(line); if (_other.Count > 8) _other.RemoveAt(0); }

    /// <summary>"4 notifications · 2 goals · 1 download".</summary>
    public string Headline()
    {
        var parts = new List<string>();
        int n = _apps.Sum(a => a.Count);
        if (n > 0) parts.Add(Plural(n, "notification"));
        int goals = _football.Count(f => f.StartsWith("⚽", StringComparison.Ordinal));
        if (goals > 0) parts.Add(Plural(goals, "goal"));
        if (_downloads > 0) parts.Add(Plural(_downloads, "download"));
        if (_reminders > 0) parts.Add(Plural(_reminders, "reminder"));
        return parts.Count > 0 ? string.Join(" · ", parts) : "A few updates";
    }

    /// <summary>Most important first: messages by app (busiest first), football, then the rest. At most <paramref name="max"/> lines.</summary>
    public List<string> Lines(int max = 8)
    {
        var l = new List<string>();
        foreach (var a in _apps.OrderByDescending(a => a.Count))
            l.Add(a.Count > 1 ? $"{a.App} ×{a.Count} · {a.Last}" : $"{a.App} · {a.Last}");
        l.AddRange(_football);
        l.AddRange(_other);
        return l.Take(max).ToList();
    }

    public void Clear() { _apps.Clear(); _football.Clear(); _other.Clear(); _downloads = _reminders = 0; }

    private static string Plural(int n, string w) => $"{n} {w}{(n == 1 ? "" : "s")}";
}

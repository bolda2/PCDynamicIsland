using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace PCDynamicIsland.Core;

/// <summary>A score guessed before kick-off. <see cref="Points"/> is null until full time.</summary>
public sealed record Prediction(string MatchId, string LeagueId, string Home, string HomeTag, string Away, string AwayTag, DateTime StartUtc,
    int HomeGoals, int AwayGoals, DateTime MadeUtc, int? Points = null, int FinalHome = -1, int FinalAway = -1);

/// <summary>How a week of guesses went.</summary>
public sealed record PredictionWeek(int Points, int Settled, int Exact, int Right, int Pending);

/// <summary>
/// Score predictions: guess before kick-off, points at full time. 3 points for the exact score, 2 for the right winner and goal
/// difference (or any draw), 1 for the right winner. Kept in predictions.json next to the settings; closed at kick-off.
/// </summary>
public sealed class PredictionStore
{
    private readonly string _path;
    private readonly object _gate = new();
    private readonly List<Prediction> _items = new();
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public PredictionStore(string path)
    {
        _path = path;
        try
        {
            if (File.Exists(path)) _items.AddRange(JsonSerializer.Deserialize<List<Prediction>>(File.ReadAllText(path)) ?? new List<Prediction>());
        }
        catch (Exception ex) { Logger.Error("Failed to load predictions", ex); }
    }

    public IReadOnlyList<Prediction> All { get { lock (_gate) return _items.OrderByDescending(p => p.StartUtc).ToList(); } }

    public Prediction? For(string matchId) { lock (_gate) return _items.FirstOrDefault(p => p.MatchId == matchId); }

    /// <summary>Guessing is open until kick-off.</summary>
    public static bool IsOpen(FootballMatch m, DateTime nowUtc) => m.State == "pre" && nowUtc < m.StartUtc;

    /// <summary>Saves (or changes) a guess; false once the match has kicked off.</summary>
    public bool Guess(FootballMatch m, int home, int away, DateTime nowUtc)
    {
        if (!IsOpen(m, nowUtc) || home is < 0 or > 20 || away is < 0 or > 20) return false;
        lock (_gate)
        {
            _items.RemoveAll(p => p.MatchId == m.Id);
            _items.Add(new Prediction(m.Id, m.LeagueId, m.Home, m.HomeTag, m.Away, m.AwayTag, m.StartUtc, home, away, nowUtc));
            if (_items.Count > 400) _items.RemoveRange(0, _items.Count - 400);
            Save();
        }
        return true;
    }

    /// <summary>Full time: scores the guess for this match (once); null when there was none.</summary>
    public Prediction? Settle(FootballMatch m)
    {
        lock (_gate)
        {
            int i = _items.FindIndex(p => p.MatchId == m.Id);
            if (i < 0) return null;
            if (_items[i].Points != null) return _items[i];
            var p = _items[i] with { Points = Score(_items[i].HomeGoals, _items[i].AwayGoals, m.HomeScore, m.AwayScore), FinalHome = m.HomeScore, FinalAway = m.AwayScore };
            _items[i] = p;
            Save();
            return p;
        }
    }

    public static int Score(int gh, int ga, int fh, int fa)
    {
        if (gh == fh && ga == fa) return 3;
        int g = Math.Sign(gh - ga), f = Math.Sign(fh - fa);
        if (g != f) return 0;
        return gh - ga == fh - fa ? 2 : 1;
    }

    /// <summary>The week (Monday to Sunday, local time) that contains <paramref name="localNow"/>.</summary>
    public PredictionWeek Week(DateTime localNow)
    {
        var start = localNow.Date.AddDays(-(((int)localNow.DayOfWeek + 6) % 7));
        var end = start.AddDays(7);
        lock (_gate)
        {
            var wk = _items.Where(p => p.StartUtc.ToLocalTime() >= start && p.StartUtc.ToLocalTime() < end).ToList();
            var settled = wk.Where(p => p.Points != null).ToList();
            return new PredictionWeek(settled.Sum(p => p.Points ?? 0), settled.Count, settled.Count(p => p.Points == 3),
                settled.Count(p => p.Points > 0), wk.Count - settled.Count);
        }
    }

    /// <summary>"Your guess 2–1 · +3" (after full time) or "Your guess 2–1" (before).</summary>
    public static string Line(Prediction p) =>
        $"Your guess {p.HomeGoals}–{p.AwayGoals}" + (p.Points is int pts ? (pts > 0 ? $" · +{pts}" : " · 0") : "");

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(_items, Json));
        }
        catch (Exception ex) { Logger.Error("Failed to save predictions", ex); }
    }
}

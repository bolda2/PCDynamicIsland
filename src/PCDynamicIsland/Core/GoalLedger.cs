using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace PCDynamicIsland.Core;

/// <summary>
/// Who has been told about which goal, when two feeds report the same match. The play-by-play runs ahead of the scoreboard, so a goal can be
/// announced from there first; the scoreboard, still behind, must then neither announce it again nor mistake its own older score for a goal
/// taken back, and a goal that the scoreboard never confirms is withdrawn. Pure state (the caller guards it with its own lock).
/// </summary>
public sealed class GoalLedger
{
    private sealed record Told(int Home, int Away, DateTime At);

    private readonly Dictionary<string, FootballMatch> _ahead = new();     // match id -> the match as the play-by-play has it, while the scoreboard is behind
    private readonly Dictionary<string, Told> _told = new();

    public void Clear() { _ahead.Clear(); _told.Clear(); }

    /// <summary>The play-by-play's version of a match while it is ahead of the scoreboard; null when it is not.</summary>
    public FootballMatch? Ahead(string matchId) => _ahead.TryGetValue(matchId, out var m) ? m : null;

    /// <summary>The scoreboard's match with the play-by-play's score while that is ahead; once the scoreboard has caught up (or the match is
    /// over) the play-by-play's version is forgotten.</summary>
    public FootballMatch Overlaid(FootballMatch m)
    {
        if (!_ahead.TryGetValue(m.Id, out var o)) return m;
        if (m.State != "in" || (m.HomeScore >= o.HomeScore && m.AwayScore >= o.AwayScore)) { _ahead.Remove(m.Id); return m; }
        return m with { HomeScore = Math.Max(m.HomeScore, o.HomeScore), AwayScore = Math.Max(m.AwayScore, o.AwayScore), Goals = o.Goals.Count > m.Goals.Count ? o.Goals : m.Goals };
    }

    /// <summary>What the scoreboard saw between two reads, without the goals the play-by-play has already announced. Once the scoreboard has
    /// the score the play-by-play announced, the ledger forgets it (and says how far ahead the play-by-play was).</summary>
    public List<MatchChange> WithoutTold(List<MatchChange> diff, FootballMatch? old, FootballMatch now, DateTime at, Action<string>? log = null)
    {
        if (!_told.TryGetValue(now.Id, out var told)) return diff;
        var kept = new List<MatchChange>();
        int h = old?.HomeScore ?? now.HomeScore, a = old?.AwayScore ?? now.AwayScore;
        foreach (var c in diff)
        {
            if (c.Kind == "goal" && c.Goal != null)
            {
                if (c.Goal.ForHome) h++; else a++;
                if (h <= told.Home && a <= told.Away) continue;                  // already told, from the play-by-play
            }
            kept.Add(c);
        }
        bool caught = now.HomeScore >= told.Home && now.AwayScore >= told.Away;
        if (diff.Any(c => c.Kind == "var") || now.State != "in") { _told.Remove(now.Id); _ahead.Remove(now.Id); }
        else if (caught)
        {
            log?.Invoke($"Goal {now.HomeTag} {now.HomeScore}-{now.AwayScore} {now.AwayTag}: the play-by-play was {(at - told.At).TotalSeconds:0} s ahead of the scoreboard");
            _told.Remove(now.Id); _ahead.Remove(now.Id);
        }
        else if ((at - told.At).TotalSeconds > 150) { _told.Remove(now.Id); _ahead.Remove(now.Id); }   // it never showed there: not a goal after all
        return kept;
    }

    /// <summary>Reads the plays that just arrived against the scoreboard's last word (<paramref name="board"/>): a goal it hasn't shown yet is
    /// announced now; a goal announced earlier that the feed's own score has fallen below, twice running, is withdrawn like a VAR decision.</summary>
    public List<MatchChange> FromPlays(FootballMatch board, PlayWindow window, IReadOnlyList<JsonElement> fresh, DateTime at, Action<string>? log = null)
    {
        var changes = new List<MatchChange>();
        if (board.State != "in") return changes;
        var cur = _ahead.TryGetValue(board.Id, out var ahead) ? ahead : board;
        _told.TryGetValue(board.Id, out var told);
        var goals = GoalWire.Find(fresh, cur, Math.Max(board.HomeScore, told?.Home ?? 0), Math.Max(board.AwayScore, told?.Away ?? 0));
        foreach (var g in goals)
        {
            cur = GoalWire.Apply(cur, g);
            changes.Add(new MatchChange(cur, "goal", g.Goal));
            told = new Told(cur.HomeScore, cur.AwayScore, at);
            log?.Invoke($"Goal from the play-by-play: {cur.HomeTag} {cur.HomeScore}-{cur.AwayScore} {cur.AwayTag} {g.Goal.Minute}");
        }
        if (goals.Count > 0)
        {
            _ahead[board.Id] = cur; _told[board.Id] = told!; window.Reverts = 0;
        }
        else if (told != null && GoalWire.Latest(window.Plays) is { } feed && (feed.Home < told.Home || feed.Away < told.Away))
        {
            if (++window.Reverts >= 2)
            {
                bool homeDown = feed.Home < told.Home;
                var gone = cur.Goals.LastOrDefault(g => g.ForHome == homeDown);
                var back = cur with { HomeScore = feed.Home, AwayScore = feed.Away, Goals = gone == null ? cur.Goals : cur.Goals.Where(g => !ReferenceEquals(g, gone)).ToList() };
                changes.Add(new MatchChange(back, "var", gone ?? new GoalInfo("", cur.Clock, homeDown, false, false)));
                _told.Remove(board.Id); _ahead.Remove(board.Id); window.Reverts = 0;
                log?.Invoke($"Goal taken back (play-by-play): {back.HomeTag} {back.HomeScore}-{back.AwayScore} {back.AwayTag}");
            }
        }
        else window.Reverts = 0;
        return changes;
    }
}

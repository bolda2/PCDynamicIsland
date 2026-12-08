using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using PCDynamicIsland.Core;

namespace PCDynamicIsland;

/// <summary>How a goal came about (added to the goal card when the commentary has it) and the penalty shootout kick by kick.</summary>
public sealed partial class App
{
    private readonly Dictionary<string, IReadOnlyList<PlayEvent>> _buildUps = new();
    private string _shootoutId = "";
    private int _shootoutKicks = -1;
    private DateTime _shootoutAt = DateTime.MinValue;
    private bool _shootoutBusy;

    /// <summary>The goal card gets the moments before the goal: the commentary is read a moment after the goal, and again a few
    /// times if it hasn't caught up yet (half a minute at most).</summary>
    private async Task AddBuildUpAsync(IslandRequest card, FootballMatch m, GoalInfo g)
    {
        if (card.Match == null) return;
        try
        {
            for (int attempt = 0; attempt < 4; attempt++)
            {
                await Task.Delay(attempt == 0 ? 1500 : 7000);
                var json = await _football.SummaryJsonAsync(m.LeagueId, m.Id);
                if (json == null) continue;
                var bu = MatchCentre.BuildUp(MatchCentre.ParseCommentary(json, m), g);
                if (bu.Count == 0) continue;
                _buildUps[card.Key] = bu;
                if (_buildUps.Count > 20) _buildUps.Remove(_buildUps.Keys.First());
                var upd = WithBuildUp(Latest(card));
                if (_island.ShowingKey == card.Key) _island.RefreshWidget(upd); else _mgr.Refresh(upd);
                return;
            }
        }
        catch (Exception ex) { Logger.Info("Goal build-up: " + ex.GetType().Name); }
    }

    /// <summary>A refreshed goal card (the scorer filled in) keeps its build-up and its drawing.</summary>
    private IslandRequest WithBuildUp(IslandRequest card)
    {
        if (card.Match != null && _buildUps.TryGetValue(card.Key, out var bu)) card = card with { Match = card.Match with { Plays = bu } };
        if (_assists.TryGetValue(card.Key, out var assist)) card = MoreCards.WithAssist(card, assist);
        return _moves.TryGetValue(card.Key, out var move) ? Replayable(MoreCards.WithMove(card, move)) : card;
    }

    /// <summary>A shootout started: its card comes up and follows every kick until it's decided.</summary>
    private void StartShootout(FootballMatch m)
    {
        _shootoutId = m.Id; _shootoutKicks = -1; _shootoutAt = DateTime.MinValue;
        _mgr.Submit(MoreCards.Shootout(m, Array.Empty<Kick>()));
        _ = RefreshShootoutAsync(m);
    }

    /// <summary>Every poll while a shootout runs: the kicks so far; a new kick brings the card back up (and lights the keys for your team).</summary>
    private async Task RefreshShootoutAsync(FootballMatch m)
    {
        if (_shootoutBusy || (DateTime.UtcNow - _shootoutAt).TotalSeconds < 5) return;
        _shootoutBusy = true; _shootoutAt = DateTime.UtcNow;
        try
        {
            var json = await _football.SummaryJsonAsync(m.LeagueId, m.Id);
            if (json == null) return;
            var fresh = AllMatches().FirstOrDefault(x => x.Id == m.Id) ?? m;
            var kicks = MatchCentre.ParseShootout(json, fresh);
            var card = MoreCards.Shootout(fresh, kicks);
            if (kicks.Count != _shootoutKicks)
            {
                bool first = _shootoutKicks < 0;
                _shootoutKicks = kicks.Count;
                if (_island.ShowingKey == card.Key) _island.RefreshWidget(card);
                else if (!_mgr.Refresh(card)) _mgr.Submit(card);
                if (!first && kicks.Count > 0) Play(kicks[^1].Scored ? Cue.Goal : Cue.Pop);
            }
            if (fresh.Finished) _shootoutId = "";
        }
        catch (Exception ex) { Logger.Info("Shootout refresh: " + ex.GetType().Name); }
        finally { _shootoutBusy = false; }
    }

    /// <summary>From every poll: keeps the shootout card going while its shootout runs.</summary>
    private void FollowShootout()
    {
        if (_shootoutId.Length == 0) return;
        if (AllMatches().FirstOrDefault(x => x.Id == _shootoutId) is { } m) _ = RefreshShootoutAsync(m);
        else _shootoutId = "";
    }
}

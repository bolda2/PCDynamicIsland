using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using PCDynamicIsland.Core;
using PCDynamicIsland.Modules;

namespace PCDynamicIsland;

/// <summary>The match centre (live commentary and pressure) and the full-time summary.</summary>
public sealed partial class App
{
    private FootballMatch? _tickerMatch;
    private SpotifyQueueModule _spotifyQ = null!;
    private string _goalFocusId = "";
    private DateTime _goalFocusUntil = DateTime.MinValue;
    private string _centreId = "";
    private readonly Dictionary<string, (DateTime At, List<PlayEvent> Plays)> _plays = new();
    private bool _centreBusy;

    /// <summary>A live activity was clicked: a live match opens its match centre, everything else its own card.</summary>
    private void OpenActivity(LiveActivity a)
    {
        if (a.Id == "download") { OpenDownloadsFolder(); return; }
        if (a.Id == "iftar") { ShowIftar(false); return; }
        FootballMatch? m = a.Id == "match" ? _tickerMatch
            : a.Id.StartsWith("match:", StringComparison.Ordinal) ? AllMatches().FirstOrDefault(x => x.Id == a.Id[6..]) : null;
        if (m is { Live: true } && _s.FootballEnabled) { ShowMatchCentre(m); return; }
        _mgr.Show(BuildCard(a.Opens), true);
    }

    private void ShowMatchCentre(FootballMatch m)
    {
        _centreId = m.Id;
        _mgr.Show(CentreCard(m), true);
        _ = RefreshCentreAsync(m, force: true);
    }

    private IslandRequest CentreCard(FootballMatch m)
    {
        List<PlayEvent>? plays = _plays.TryGetValue(m.Id, out var p) ? p.Plays : null;
        return MoreCards.MatchCentre(m, plays, async () =>
        {
            var st = await _football.StatsAsync(m.LeagueId, m.Id);
            if (st.Count > 0) _mgr.Show(MoreCards.LiveStats(Fresh(m), st, () => _ = ShowShotMapAsync(Fresh(m))), true);
        });
    }

    private FootballMatch Fresh(FootballMatch m) => AllMatches().FirstOrDefault(x => x.Id == m.Id) ?? m;

    /// <summary>Every poll while the match centre is open: the new score at once, the commentary at most every 15 seconds.</summary>
    private void RefreshCentre()
    {
        if (_centreId.Length == 0) return;
        if (!_island.ShowingKey.StartsWith("centre:" + _centreId, StringComparison.Ordinal)) { _centreId = ""; return; }
        if (AllMatches().FirstOrDefault(x => x.Id == _centreId) is { } m) _ = RefreshCentreAsync(m, force: false);
    }

    private async Task RefreshCentreAsync(FootballMatch m, bool force)
    {
        bool stale = force || !_plays.TryGetValue(m.Id, out var c) || (DateTime.UtcNow - c.At).TotalSeconds >= 15;
        if (stale && !_centreBusy)
        {
            _centreBusy = true;
            try
            {
                var json = await _football.SummaryJsonAsync(m.LeagueId, m.Id);
                if (json != null) _plays[m.Id] = (DateTime.UtcNow, MatchCentre.ParseCommentary(json, Fresh(m)));
                else if (!_plays.ContainsKey(m.Id)) _plays[m.Id] = (DateTime.UtcNow, new List<PlayEvent>());
                if (_plays.Count > 12) foreach (var old in _plays.OrderBy(x => x.Value.At).Take(_plays.Count - 12).Select(x => x.Key).ToList()) _plays.Remove(old);
            }
            catch (Exception ex) { Logger.Error("Match centre refresh failed", ex); }
            finally { _centreBusy = false; }
        }
        if (_centreId != m.Id) return;
        // a card opened by a click is pinned (the manager doesn't hold it): refresh it on the island directly
        var card = CentreCard(Fresh(m));
        if (_island.ShowingKey == card.Key) _island.RefreshWidget(card);
        else if (!_mgr.Refresh(card)) _centreId = "";
    }

    /// <summary>Full time: the stats (when the card turns over), the player of the match and a highlights button, from one summary
    /// download that waits six seconds at most; the card shows without them otherwise.</summary>
    private async Task<IslandRequest> FullTimeSummaryAsync(IslandRequest card, FootballMatch m)
    {
        try
        {
            var json = await _football.SummaryJsonAsync(m.LeagueId, m.Id).WaitAsync(TimeSpan.FromSeconds(6));
            StarPlayer? star = null;
            var shots = new List<ShotDot>();
            if (json != null)
            {
                if (_s.MatchStatsFlip && Football.ParseStats(json) is { Count: > 0 } stats) card = MoreCards.WithStats(card, stats);
                star = MatchCentre.Star(MatchCentre.ParseCommentary(json, m));
                shots = GoalMoves.ParseShots(json, m);
            }
            string url = MatchCentre.HighlightsUrl(m);
            card = MoreCards.WithSummary(card, star, () => OpenUrl(url));
            // the second button: every shot of the match where it was taken
            return shots.Count == 0 ? card : card with { Action2 = "Shot map", OnAction2 = () => _mgr.Show(MoreCards.ShotMap(m, shots), true) };
        }
        catch (Exception ex) { Logger.Info("Full-time summary: " + ex.GetType().Name); return MoreCards.WithSummary(card, null, () => OpenUrl(MatchCentre.HighlightsUrl(m))); }
    }

    private System.Collections.Generic.IReadOnlyList<DownloadItem> _downloads = Array.Empty<DownloadItem>();

    private static void OpenDownloadsFolder()
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")) { UseShellExecute = true }); }
        catch (Exception ex) { Logger.Error("Opening Downloads failed", ex); }
    }

    private static void OpenUrl(string url)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { Logger.Error("Opening a link failed", ex); }
    }
}

using System;
using System.Globalization;
using System.Linq;
using System.Windows.Media;
using PCDynamicIsland.Core;
using PCDynamicIsland.Modules;

namespace PCDynamicIsland;

/// <summary>Big matches (a reminder before kick-off and an evening card), Epic's free games, and heat / cold alerts.</summary>
public sealed partial class App
{
    private bool _bigBusy;

    /// <summary>A big match not involving your team is about to start: the pre-match card, with why it's big.</summary>
    private bool PrematchIfBig(FootballPrematch p)
    {
        if (!_s.FootballBigMatches || BigMatches.Why(p.Match, _football.CachedTable(p.Match.LeagueId)) is not { } why) return false;
        var card = MoreCards.Prematch(p.Match, p.Home, p.Away);
        SubmitPrematch(card with { Subtitle = why + " · " + card.Subtitle }, p.Match);
        Play(Cue.Whistle);
        UpdateBadge();
        return true;
    }

    /// <summary>
    /// Once an evening (from 5 PM): the big matches still to come today - derbies, Egypt, giants meeting, top-four clashes - and your
    /// team's, in one card with their kick-off times. The league tables are read first, for the top-four clashes.
    /// </summary>
    private async void CheckBigMatches()
    {
        if (!_s.FootballEnabled || !_s.FootballBigMatches || _bigBusy) return;
        var local = DateTime.Now;
        if (local.Hour is < 17 or >= 23) return;
        string day = local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (_s.BigMatchesDay == day) return;
        var today = AllMatches().Where(m => m.State == "pre" && m.StartUtc > DateTime.UtcNow && m.StartUtc.ToLocalTime().Date == local.Date).ToList();
        if (today.Count == 0) return;
        _bigBusy = true;
        try
        {
            foreach (var lg in today.Select(m => m.LeagueId).Distinct())
                try { await _football.TableAsync(lg); } catch { }
            var big = today.OrderBy(m => m.StartUtc)
                .Select(m => (Match: m, Why: Football.IsFollowed(m, _s.FootballTeams) ? "your team" : BigMatches.Why(m, _football.CachedTable(m.LeagueId))))
                .Where(x => x.Why != null).Take(6).ToList();
            _s.BigMatchesDay = day; _s.Commit();
            if (big.Count == 0) return;
            var first = big[0].Match;
            string title = big.Count == 1 ? $"Tonight · {first.Home} v {first.Away}" : $"Tonight's big matches · {big.Count}";
            string sub = big.Count == 1 ? $"{Formatters.Time(first.StartUtc.ToLocalTime())} · {big[0].Why} · {Leagues.Find(first.LeagueId).Name}"
                : $"First at {Formatters.Time(first.StartUtc.ToLocalTime())} · a reminder comes before each";
            _mgr.Submit(new IslandRequest(IslandKind.Football, 2, "bigday:" + day, 14, title, sub, Glyph: "⚽",
                Body: big.Count > 1 ? string.Join("\n", big.Select(x => BigMatches.Line(x.Match, x.Why!))) : "", Expandable: big.Count > 2));
            Logger.Info($"Big matches tonight: {big.Count}");
        }
        catch (Exception ex) { Logger.Error("Big matches check failed", ex); }
        finally { _bigBusy = false; }
    }

    /// <summary>New free games on Epic: one card, the button opens the game's store page.</summary>
    private void OnEpicFree(EpicFreeChanged e)
    {
        if (!_s.EpicFreeGames || e.Now.Count == 0) return;
        var (title, sub, body) = EpicFree.Card(e.Now, e.Next);
        string url = e.Now.Count == 1 ? e.Now[0].Url : EpicFree.FreeGamesPage;
        _mgr.Submit(new IslandRequest(IslandKind.Launcher, 2, "epic:" + EpicFree.Key(e.Now), 12, title, sub, Glyph: "\uE7FC",
            Body: body, Expandable: body.Contains('\n'), Action1: "Open store", OnAction1: () => OpenUrl(url), Tint: Color.FromRgb(0xE6, 0xE6, 0xEA)));
    }

    /// <summary>A heat wave or a cold night ahead.</summary>
    private void OnTempAlert(TempAlertDue t)
    {
        if (!_s.SkyWatch) return;
        uint col = t.Hot ? 0xFFFF7A45u : 0xFF9BD3FFu;
        _mgr.Submit(new IslandRequest(IslandKind.Weather, 2, "temp:" + t.Title, 10, t.Title, t.Subtitle, Glyph: t.Hot ? "\u2600" : "\u2744", EmojiGlyph: true,
            IconKey: t.Hot ? "wx:sun" : "wx:moon", Fx: new FxSpec(t.Hot ? FxKind.Sun : FxKind.Night),
            Tint: Color.FromRgb((byte)(col >> 16), (byte)(col >> 8), (byte)col)));
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;
using PCDynamicIsland.Core;
using PCDynamicIsland.Views;

namespace PCDynamicIsland;

/// <summary>Derby day's card, and the danger alerts for my team's live matches.</summary>
public sealed partial class App
{
    private bool _derbyBusy;

    /// <summary>Derby day: a card in the morning (from 10) and again two hours before kick-off; my team's derbies first.</summary>
    private async void CheckDerby()
    {
        if (!_s.FootballEnabled || !_s.ClasicoMode || _derbyBusy) return;
        var m = AllMatches().Where(x => x.State == "pre" && x.StartUtc > DateTime.UtcNow && x.StartUtc.ToLocalTime().Date == DateTime.Today && Derby.Name(x) != null
                && (Football.IsFollowed(x, _s.FootballTeams) || _s.FootballBigMatches))
            .OrderByDescending(x => Football.IsFollowed(x, _s.FootballTeams)).ThenBy(x => x.StartUtc).FirstOrDefault();
        if (m == null) return;
        bool soon = (m.StartUtc - DateTime.UtcNow).TotalMinutes <= 120;
        if (!soon && DateTime.Now.Hour < 10) return;
        string key = m.Id + (soon ? ":soon" : ":day");
        var shown = _s.DerbyShown.Split('|', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (shown.Contains(key)) return;
        _derbyBusy = true;
        try
        {
            var card = await DerbyCardAsync(m);
            shown.Add(key);
            _s.DerbyShown = string.Join("|", shown.TakeLast(12)); _s.Commit();
            _mgr.Submit(card);
            Play(Cue.Whistle);
        }
        catch (Exception ex) { Logger.Info("Derby card: " + ex.GetType().Name); }
        finally { _derbyBusy = false; }
    }

    private async Task<IslandRequest> DerbyCardAsync(FootballMatch m)
    {
        var json = await _football.SummaryJsonAsync(m.LeagueId, m.Id);
        return MoreCards.DerbyDay(m, Derby.Name(m) ?? "Derby", json != null ? Derby.ParseHeadToHead(json) : new List<Meeting>());
    }

    /// <summary>Terminal preview (<c>--widget clasico</c>), with sample results.</summary>
    private void DemoDerby()
    {
        var m = new FootballMatch("demo-derby", "esp.1", "Real Madrid", "RMA", 0xFFF5F5F5, 0, "Barcelona", "BAR", 0xFFA50044, 0, "pre", "STATUS_SCHEDULED", "", "",
            DateTime.UtcNow.AddHours(3).AddMinutes(12), Array.Empty<GoalInfo>(), Array.Empty<CardInfo>(), "86", "83");
        Meeting Past(int monthsAgo, bool rmaHome, int h, int a) => new(DateTime.UtcNow.AddMonths(-monthsAgo), rmaHome ? "86" : "83", rmaHome ? "83" : "86", h, a);
        _mgr.Show(MoreCards.DerbyDay(m, "El Clásico", new[] { Past(2, false, 1, 2), Past(7, true, 0, 4), Past(9, false, 3, 2), Past(11, true, 2, 2), Past(14, false, 1, 3) }), false);
    }

    // ------------------------------------------------------------------ danger alerts
    private DispatcherTimer? _dangerTimer;
    private readonly Dictionary<string, HashSet<string>> _dangerSeen = new();
    private readonly Dictionary<string, DateTime> _dangerLast = new();
    private bool _dangerBusy;

    private void InitDanger()
    {
        _dangerTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
        _dangerTimer.Tick += (_, _) => CheckDanger();
        _dangerTimer.Start();
    }

    /// <summary>My team's live matches (two at most): the newest plays, every 12 seconds.</summary>
    private async void CheckDanger()
    {
        // with the fast goals on, the plays are already being read every 2 s for the goals: the danger watch looks at them every 3 s for nothing
        double every = _s.FootballFastGoals ? 3 : 12;
        if (_dangerTimer != null && Math.Abs(_dangerTimer.Interval.TotalSeconds - every) > 0.1) _dangerTimer.Interval = TimeSpan.FromSeconds(every);
        if (!_s.FootballEnabled || !_s.DangerAlerts || _dangerBusy || _studio) return;
        var mine = AllMatches().Where(m => m.Live && !m.HalfTime && Football.IsFollowed(m, _s.FootballTeams)).Take(2).ToList();
        if (mine.Count == 0) return;
        _dangerBusy = true;
        try
        {
            foreach (var m in mine)
            {
                var plays = _football.CachedPlays(m.Id) ?? await _football.LatestPlaysAsync(m.LeagueId, m.Id);
                if (plays == null) continue;
                bool first = !_dangerSeen.TryGetValue(m.Id, out var seen);
                if (seen == null) seen = _dangerSeen[m.Id] = new HashSet<string>();
                var found = DangerWatch.Find(plays, m, seen);
                if (first || found.Count == 0) continue;                   // what happened before we were watching isn't news
                var d = found[^1];
                if (d.Kind != DangerKind.Penalty && _dangerLast.TryGetValue(m.Id, out var at) && (DateTime.UtcNow - at).TotalSeconds < 20) continue;
                _dangerLast[m.Id] = DateTime.UtcNow;
                ShowDanger(m, d);
            }
        }
        catch (Exception ex) { Logger.Info("Danger watch: " + ex.GetType().Name); }
        finally { _dangerBusy = false; }
    }

    /// <summary>The island beats in the attacking side's colour and says what's coming.</summary>
    private void ShowDanger(FootballMatch m, Danger d)
    {
        var colour = Argb(VeinGlowPlan.GoalArgb(d.ForHome ? m.HomeArgb : m.AwayArgb));
        bool penalty = d.Kind == DangerKind.Penalty;
        if (BarOn) _bar!.Flash(new GameBarFlash("⚠", DangerWatch.Title(d, m) + " " + d.Minute, penalty ? GameBarLogic.Bad : GameBarLogic.Warn, 5));
        _mgr.Submit(new IslandRequest(IslandKind.Football, penalty ? 3 : 2, $"danger:{m.Id}:{d.PlayId}", penalty ? 7 : 4,
            DangerWatch.Title(d, m), $"{d.Minute} · {m.ScoreLine}", Glyph: "\uE7BA", Tint: colour, Shape: IslandShape.Mini));
        _island.PulseVeins(colour, VeinPulse.Danger, _island.ReducedOnlyForIdle);
        if (penalty) Play(Cue.Whistle);
    }

    /// <summary>Terminal preview (<c>--widget danger</c>).</summary>
    private void DemoDanger()
    {
        var m = new FootballMatch("demo-danger", "esp.1", "Real Madrid", "RMA", 0xFFF5F5F5, 1, "Barcelona", "BAR", 0xFFA50044, 1, "in", "STATUS_IN_PROGRESS", "83'", "",
            DateTime.UtcNow, Array.Empty<GoalInfo>(), Array.Empty<CardInfo>(), "86", "83");
        ShowDanger(m, new Danger("demo" + DateTime.Now.Ticks, DangerKind.Corner, false, "83'", 0));
    }
}

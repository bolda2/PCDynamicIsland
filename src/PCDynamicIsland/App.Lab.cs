using System;
using System.Linq;
using PCDynamicIsland.Core;
using PCDynamicIsland.Views;

namespace PCDynamicIsland;

/// <summary>The league lab window (what-if table and season race).</summary>
public sealed partial class App
{
    private LeagueLabWindow? _lab;

    /// <summary>Opens on the competition on show, or the first followed league (cups have no table to play with).</summary>
    private void OpenLeagueLab(bool race)
    {
        if (!_s.FootballEnabled) { Toast("League lab", "Turn on live football first (Settings > Football)"); return; }
        var leagues = _s.FootballLeagues.Select(Leagues.Find).Where(l => l.GoalStyle == 0 && l.Id != "eng.fa").Take(5).ToList();
        if (leagues.Count == 0) leagues = Leagues.All.Where(l => l.Id is "eng.1" or "esp.1").ToList();
        // my team's league first
        var mineLeague = AllMatches().FirstOrDefault(m => Football.IsFollowed(m, _s.FootballTeams) && leagues.Any(l => l.Id == m.LeagueId))?.LeagueId;
        string current = mineLeague ?? (leagues.Any(l => l.Id == CurrentLeague().Id) ? CurrentLeague().Id
            : leagues.FirstOrDefault(l => l.Id == "esp.1")?.Id ?? leagues[0].Id);
        _lab?.Close();
        _lab = new LeagueLabWindow(leagues, current, _s.FootballTeams, _football.SeasonAsync, _football.TableAsync, race);
        _lab.Closed += (s, _) => { if (ReferenceEquals(s, _lab)) _lab = null; };
        _lab.Show();
        _lab.Activate();
    }
}

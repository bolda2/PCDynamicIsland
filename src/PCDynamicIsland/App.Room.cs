using System;
using System.Collections.Generic;
using System.Linq;
using PCDynamicIsland.Core;
using PCDynamicIsland.Modules;
using PCDynamicIsland.Views;
using Screen = System.Windows.Forms.Screen;

namespace PCDynamicIsland;

/// <summary>The match room on the second screen.</summary>
public sealed partial class App
{
    private MatchRoomWindow? _room;
    private bool _roomDismissed;

    private void InitRoom() => _bus.Subscribe<FootballUpdated>(_ => UI(RefreshRoom));

    private void ToggleRoom()
    {
        if (_room != null) { _room.Close(); return; }
        _football.Poke();
        OpenRoom();
        RefreshRoom();
    }

    private void OpenRoom()
    {
        try
        {
            var screens = Screen.AllScreens;
            var target = screens.FirstOrDefault(s => !s.Primary) ?? screens[0];
            var room = new MatchRoomWindow();
            room.ClosedByUser += () => _roomDismissed = true;
            room.Closed += (s, _) => { if (ReferenceEquals(s, _room)) _room = null; };
            _room = room;
            room.Fill(target);
            WakeScreens();
        }
        catch (Exception ex) { Logger.Error("Match room failed", ex); _room = null; }
    }

    private void RefreshRoom()
    {
        var all = AllMatches().ToList();
        // by itself only when asked for in Settings: two or more matches on, a free second screen, no game
        if (_room == null)
        {
            int live = all.Count(m => m.Live);
            if (live < 2) _roomDismissed = false;
            if (!_s.MatchRoomAuto || !_s.FootballEnabled || _roomDismissed || live < 2 || Screen.AllScreens.Length < 2 || _games.Current != null) return;
            OpenRoom();
        }
        _room?.Update(MatchRoomPlan.Pick(all, _s.FootballTeams, _s.FootballLeagues, DateTime.Now), _fbPolledAt);
    }

    /// <summary><c>--widget room-demo</c>: a made-up evening, with a goal after a few seconds.</summary>
    private void DemoRoom()
    {
        _room?.Close();
        OpenRoom();
        if (_room == null) return;
        var now = DateTime.UtcNow;
        FootballMatch M(string id, string league, string home, string ht, string hid, uint hc, int hs, string away, string at, string aid, uint ac, int ass, string state, string clock,
            params GoalInfo[] goals) => new(id, league, home, ht, hc, hs, away, at, ac, ass, state, state == "in" && clock == "HT" ? "STATUS_HALFTIME" : "", clock, "", state == "pre" ? now.AddHours(2) : now.AddMinutes(-70),
            goals, id == "3" ? new[] { new CardInfo("Rúben Dias", "58'", false) } : Array.Empty<CardInfo>(), hid, aid);
        var matches = new List<FootballMatch>
        {
            M("1", "esp.1", "Real Madrid", "RMA", "86", 0xFF3A3F77, 2, "Barcelona", "BAR", "83", 0xFFA50044, 1, "in", "67'",
                new GoalInfo("Mbappé", "12'", true, false, false), new GoalInfo("Lewandowski", "31'", false, false, true), new GoalInfo("Vinícius Júnior", "54'", true, false, false)),
            M("2", "eng.1", "Liverpool", "LIV", "364", 0xFFC8102E, 0, "Arsenal", "ARS", "359", 0xFFEF0107, 0, "in", "HT"),
            M("3", "eng.1", "Chelsea", "CHE", "363", 0xFF034694, 3, "Manchester City", "MCI", "382", 0xFF6CABDD, 2, "in", "84'",
                new GoalInfo("Palmer", "8'", true, false, false), new GoalInfo("Haaland", "20'", false, false, false), new GoalInfo("Palmer", "77'", true, false, true)),
            M("4", "uefa.champions", "Inter", "INT", "110", 0xFF0057A8, 0, "Bayern Munich", "BAY", "132", 0xFFDC052D, 0, "pre", ""),
        };
        _room.Update(matches, DateTime.UtcNow);
        After(5, () =>
        {
            matches[0] = matches[0] with { HomeScore = 3, Goals = matches[0].Goals.Append(new GoalInfo("Bellingham", "68'", true, false, false)).ToList(), Clock = "68'" };
            _room?.Update(matches, DateTime.UtcNow);
        });
    }
}

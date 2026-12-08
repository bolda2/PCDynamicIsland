using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using PCDynamicIsland.Core;
using Xunit;

namespace PCDynamicIsland.Tests;

public class DerbyAndLeagueTests
{
    private static FootballMatch M(string id, string home, string homeId, string away, string awayId, string state = "in", int hs = 0, int @as = 0, DateTime? start = null) =>
        new(id, "esp.1", home, home[..3].ToUpperInvariant(), 0xFFFFFFFF, hs, away, away[..3].ToUpperInvariant(), 0xFFA50044, @as, state,
            state == "in" ? "STATUS_IN_PROGRESS" : state == "post" ? "STATUS_FULL_TIME" : "STATUS_SCHEDULED", "50'", "", start ?? DateTime.UtcNow,
            Array.Empty<GoalInfo>(), Array.Empty<CardInfo>(), homeId, awayId);

    private static List<JsonElement> Plays(string json) => JsonDocument.Parse(json).RootElement.EnumerateArray().Select(e => e.Clone()).ToList();

    [Fact]
    public void DangerIsACornerACloseFreeKickOrAPenalty()
    {
        var m = M("1", "Real Madrid", "86", "Barcelona", "83");
        string P(string id, string type, string team, double x, double y, string text = "") =>
            $"{{\"id\":\"{id}\",\"type\":{{\"type\":\"{type}\"}},\"team\":{{\"$ref\":\"http://x/teams/{team}\"}},\"clock\":{{\"displayValue\":\"51'\"}},\"fieldPositionX\":{x},\"fieldPositionY\":{y},\"text\":\"{text}\"}}";
        var plays = Plays("[" + string.Join(",",
            P("1", "corner-awarded", "83", 97, 60),
            P("2", "foul", "86", 15, 50),                                   // Madrid fouls near their own box: Barça's free kick, close
            P("3", "foul", "86", 60, 50),                                   // too far out
            P("4", "foul", "83", 8, 50, "Penalty Real Madrid. Someone draws a foul in the penalty area."),
            P("5", "pass", "86", 90, 50)) + "]");
        var seen = new HashSet<string>();
        var d = DangerWatch.Find(plays, m, seen);
        Assert.Equal(new[] { DangerKind.Corner, DangerKind.FreeKick, DangerKind.Penalty }, d.Select(x => x.Kind).ToArray());
        Assert.False(d[0].ForHome);                                          // Barcelona's corner
        Assert.False(d[1].ForHome);
        Assert.True(d[2].ForHome);                                           // Barcelona fouled: Madrid's penalty
        Assert.InRange(d[1].Metres, 14, 18);
        Assert.Empty(DangerWatch.Find(plays, m, seen));                       // each play once
        Assert.Equal("PENALTY · Real Madrid", DangerWatch.Title(d[2], m));
        Assert.StartsWith("Free kick 16 m out", DangerWatch.Title(d[1], m));
    }

    [Fact]
    public void DerbiesAreTheNamedRivalriesAndTheirLastMeetingsAreRead()
    {
        Assert.Equal("El Clásico", Derby.Name(M("1", "Real Madrid", "86", "Barcelona", "83")));
        Assert.Null(Derby.Name(M("2", "Real Madrid", "86", "Bayern Munich", "132")));       // big, not a derby
        Assert.Null(Derby.Name(M("3", "Getafe", "9812", "Elche", "1")));
        string Game(string date, string h, int hs, string a, int @as) =>
            $"{{\"date\":\"{date}\",\"status\":\"post\",\"competitors\":[{{\"homeAway\":\"home\",\"team\":{{\"id\":\"{h}\"}},\"score\":\"{hs}\"}},{{\"homeAway\":\"away\",\"team\":{{\"id\":\"{a}\"}},\"score\":\"{@as}\"}}]}}";
        string json = "{\"seasonseries\":[{\"events\":[" + string.Join(",",
            Game("2025-10-26T15:00:00Z", "86", 2, "83", 1), Game("2026-05-10T19:00:00Z", "83", 4, "86", 0), Game("2026-01-11T19:00:00Z", "83", 3, "86", 3)) + "]}]}";
        var h = Derby.ParseHeadToHead(json);
        Assert.Equal(3, h.Count);
        Assert.Equal(new DateTime(2026, 5, 10, 19, 0, 0, DateTimeKind.Utc), h[0].Date);    // newest first
        Assert.Equal((1, 1, 1), Derby.Record(h, "86"));
        Assert.Equal("3h 05m", Derby.Countdown(new TimeSpan(3, 5, 40)));
        Assert.Equal("12m 09s", Derby.Countdown(new TimeSpan(0, 12, 9)));
        var card = MoreCards.DerbyDay(M("9", "Real Madrid", "86", "Barcelona", "83", "pre"), "El Clásico", h);
        Assert.Equal(MatchViewKind.Derby, card.Match!.Kind);
        Assert.Equal(226, MatchViewLayout.Size(card.Match, false).H);
        Assert.Empty(Derby.ParseHeadToHead("{}"));
    }

    [Fact]
    public void TheSeasonIsReadRoundByRound()
    {
        var d = new DateTime(2026, 8, 15, 18, 0, 0, DateTimeKind.Utc);
        var games = new[]
        {
            M("1", "Aaa", "1", "Bbb", "2", "post", 2, 0, d), M("2", "Ccc", "3", "Ddd", "4", "post", 1, 1, d.AddHours(2)),
            M("3", "Bbb", "2", "Ccc", "3", "post", 3, 0, d.AddDays(7)), M("4", "Ddd", "4", "Aaa", "1", "post", 0, 0, d.AddDays(7).AddHours(2)),
            M("5", "Aaa", "1", "Ccc", "3", "pre", 0, 0, d.AddDays(14)), M("6", "Bbb", "2", "Ddd", "4", "pre", 0, 0, d.AddDays(14)),
        };
        var frames = LeagueRace.Frames(games);
        Assert.Equal(3, frames.Count);                                        // the start and two rounds
        Assert.Equal("1", frames[1].Table[0].TeamId);
        Assert.Equal(new[] { 4, 3, 2, 1 }, frames[2].Table.Select(r => r.Points).ToArray());
        var next = LeagueRace.Upcoming(games, d.AddDays(8));
        Assert.Single(next);
        Assert.Equal(2, next[0].Count);
        Assert.Equal(new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc), LeagueRace.SeasonStart(new DateTime(2027, 3, 1)));
        Assert.Equal(new[] { 2026, 2027 }, LeagueRace.Years(new DateTime(2027, 3, 1)));
    }

    [Fact]
    public void WhatIfMovesTheTable()
    {
        var table = new List<TableRow> { new(1, "AAA", "Aaa", 2, 6, 3, "1"), new(2, "BBB", "Bbb", 2, 4, 1, "2") };
        var after = LeagueRace.WhatIf(table, new[] { (M("5", "Bbb", "2", "Aaa", "1", "pre"), 1) });
        Assert.Equal("2", after[0].TeamId);
        Assert.Equal(7, after[0].Points);
        Assert.Equal(1, after[0].Move);
        var level = LeagueRace.WhatIf(table, new[] { (M("5", "Bbb", "2", "Aaa", "1", "pre"), 0) });
        Assert.Equal(new[] { 7, 5 }, level.Select(r => r.Points).ToArray());
    }

    [Fact]
    public void TheDangerPulseBeatsThreeTimesAndEndsDark()
    {
        var k = VeinGlowPlan.Keyframes(VeinPulse.Danger);
        Assert.Equal(3, k.Count(p => p.Opacity >= 1));
        Assert.Equal(0, k[^1].Opacity);
        Assert.True(k.Zip(k.Skip(1)).All(p => p.Second.Ms > p.First.Ms));
    }
}

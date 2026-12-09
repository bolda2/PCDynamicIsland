using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using PCDynamicIsland.Core;
using Xunit;

namespace PCDynamicIsland.Tests;

public class GoalMoveTests
{
    private static readonly FootballMatch Match = new("1", "eng.1", "Home Town", "HOM", 0xFF0044AA, 1, "Away City", "AWY", 0xFFFFFFFF, 1,
        "in", "STATUS_IN_PROGRESS", "22'", "", DateTime.UtcNow, Array.Empty<GoalInfo>(), Array.Empty<CardInfo>(), "368", "370");

    // a made-up play in the shape of ESPN's play-by-play: type, team link, place from / to, wall-clock second
    private static string Play(string type, string team, double x, double y, double? x2 = null, double? y2 = null, int second = 0, string name = "", string extra = "")
    {
        string F(double v) => v.ToString(CultureInfo.InvariantCulture);
        string action = type == "pass" ? "Pass" : type == "cross" ? "Cross" : type == "goal" ? "Goal" : type;
        string to = x2 is { } a && y2 is { } b ? $",\"fieldPosition2X\":{F(a)},\"fieldPosition2Y\":{F(b)}" : "";
        return $"{{\"type\":{{\"type\":\"{type}\",\"text\":\"{action}\"}},\"team\":{{\"$ref\":\"http://x/teams/{team}?lang=en\"}},\"clock\":{{\"displayValue\":\"22'\"}}," +
               $"\"wallclock\":\"2026-12-06T15:{22 + second / 60:00}:{second % 60:00}Z\",\"fieldPositionX\":{F(x)},\"fieldPositionY\":{F(y)}{to},\"shortText\":\"{name} {action}\"{extra}}}";
    }

    private static List<JsonElement> Plays(params string[] items) =>
        JsonDocument.Parse("[" + string.Join(",", items) + "]").RootElement.EnumerateArray().Select(e => e.Clone()).ToList();

    private const string GoalExtra = ",\"scoringPlay\":true,\"goalPositionY\":47.4,\"text\":\"Goal! Cc Three (Away City) right footed shot from the centre of the box to the bottom right corner. Assisted by Bb Two.\"";

    [Fact]
    public void ThePassingMoveRunsFromWinningTheBallToTheGoal()
    {
        var plays = Plays(
            Play("pass", "368", 40, 40, 55, 45, 1),                                   // the other side's pass: before the move
            Play("tackle", "370", 45, 6, second: 3, name: "Aa One"),                   // winning it back: the move starts here
            Play("pass", "370", 52, 10, 53, 26, 5, "Aa One"),
            Play("ball-touch", "368", 54, 97, second: 6),                              // a deflection doesn't end the move
            Play("pass", "370", 53, 26, 70, 60, 8, "Dd Four"),
            Play("pass", "370", 80, 68, 87, 44, 12, "Bb Two"),                         // after a run of ten units
            Play("goal", "370", 93.6, 51, 100, 47.4, 14, "Cc Three", GoalExtra));
        var m = GoalMoves.Parse(plays, Match, new GoalInfo("Cc Three", "22'", false, false, false))!;
        Assert.Equal(new[] { MoveKind.Pass, MoveKind.Pass, MoveKind.Carry, MoveKind.Pass, MoveKind.Carry, MoveKind.Goal }, m.Steps.Select(s => s.Kind).ToArray());
        Assert.Equal(3, m.Passes);
        Assert.Equal("Aa One", m.Steps[0].Player);
        Assert.Equal("Cc Three", m.Steps[^1].Player);
        Assert.Equal("Bb Two", m.Assist);
        Assert.Equal(NetHeight.Low, m.Height);
        Assert.Equal(47.4, m.GoalY, 3);
        Assert.Equal(100, m.Steps[^1].X2);
    }

    [Fact]
    public void ACornerIsDrawnFromTheFlagAndASaveInBetweenIsKept()
    {
        var plays = Plays(
            Play("corner-awarded", "368", 97.6, 31.6, second: 1),
            Play("cross", "368", 99.5, 99.5, 95.4, 50.7, 30, "Ee Five"),
            Play("shot-blocked", "368", 95.4, 50.7, 96.2, 51.4, 33, "Ff Six"),
            Play("save", "370", 4.5, 47.8, second: 34),
            Play("goal", "368", 97.3, 49, 100, 49, 37, "Gg Seven", ",\"scoringPlay\":true,\"goalPositionY\":49,\"text\":\"Goal! left footed shot to the high centre of the goal following a corner.\""));
        var m = GoalMoves.Parse(plays, Match, new GoalInfo("Gg Seven", "22'", true, false, false))!;
        Assert.Equal(new[] { MoveKind.Cross, MoveKind.Shot, MoveKind.Goal }, m.Steps.Select(s => s.Kind).ToArray());
        Assert.Equal(NetHeight.High, m.Height);
        Assert.Equal("", m.Assist);
        Assert.Equal(99.5, m.Steps[0].Y1, 3);                                          // the corner flag
    }

    [Fact]
    public void AStoppageOrALongPauseStartsTheMoveAfterIt()
    {
        var afterOut = Plays(
            Play("pass", "370", 20, 20, 30, 30, 1, "Old"),
            Play("out", "370", 30, 30, second: 2),
            Play("pass", "370", 60, 40, 80, 50, 20, "New"),
            Play("goal", "370", 82, 50, 100, 50, 22, "Cc Three", GoalExtra));
        var m = GoalMoves.Parse(afterOut, Match, new GoalInfo("Cc Three", "22'", false, false, false))!;
        Assert.Equal(1, m.Passes);
        var paused = Plays(
            Play("pass", "370", 20, 20, 60, 40, 1, "Old"),
            Play("pass", "370", 60, 40, 80, 50, 40, "New"),                             // 39 s later
            Play("goal", "370", 82, 50, 100, 50, 42, "Cc Three", GoalExtra));
        Assert.Equal(1, GoalMoves.Parse(paused, Match, new GoalInfo("Cc Three", "22'", false, false, false))!.Passes);
    }

    [Fact]
    public void APenaltyIsJustTheKickAndAGoalNotInTheDataIsNothing()
    {
        var plays = Plays(Play("penalty---scored", "370", 88, 50, 100, 52, 5, "Cc Three", ",\"scoringPlay\":true,\"penaltyKick\":true,\"goalPositionY\":52,\"text\":\"Goal! converts the penalty to the bottom left corner.\""));
        var m = GoalMoves.Parse(plays, Match, new GoalInfo("Cc Three", "22'", false, false, true))!;
        Assert.True(m.Penalty);
        Assert.Single(m.Steps);
        Assert.Equal(GoalMoves.PenaltySpotX, m.Steps[0].X1);
        Assert.Null(GoalMoves.Parse(plays, Match, new GoalInfo("Cc Three", "70'", false, false, false)));   // another minute: not there yet
        Assert.Null(GoalMoves.Parse(plays, Match, new GoalInfo("Cc Three", "22'", true, false, false)));    // the home side didn't score here
    }

    [Theory]
    [InlineData("shot from the centre of the box to the high centre of the goal.", NetHeight.High)]
    [InlineData("header to the top left corner.", NetHeight.High)]
    [InlineData("shot to the bottom right corner.", NetHeight.Low)]
    [InlineData("shot to the centre of the goal.", NetHeight.Mid)]
    [InlineData("left footed shot from a low cross to the top right corner.", NetHeight.High)]    // only where it went into the net counts
    public void TheHeightComesFromWhereTheCommentaryPutsTheBall(string text, NetHeight h) => Assert.Equal(h, GoalMoves.HeightOf(text));

    [Fact]
    public void EveryShotOfTheMatchGoesOnTheShotMapOnce()
    {
        string Line(string type, string team, double x, double y, string id, string clock, string extra = "") =>
            $"{{\"time\":{{\"displayValue\":\"{clock}\"}},\"text\":\"x\",\"play\":{{\"id\":\"{id}\",\"type\":{{\"type\":\"{type}\"}},\"team\":{{\"displayName\":\"{team}\"}}," +
            $"\"fieldPositionX\":{x.ToString(CultureInfo.InvariantCulture)},\"fieldPositionY\":{y.ToString(CultureInfo.InvariantCulture)}{extra},\"participants\":[{{\"athlete\":{{\"displayName\":\"Zz\"}}}}]}}}}";
        string json = "{\"commentary\":[" + string.Join(",",
            Line("goal", "Home Town", 90, 50, "1", "12'"),
            Line("shot-on-target", "Away City", 80, 40, "2", "20'"),
            Line("shot-on-target", "Away City", 80, 40, "2", "20'"),                      // the same play on a second line
            Line("corner-awarded", "Away City", 99, 99, "3", "21'"),                      // not a shot
            Line("shot-off-target", "Home Town", 75, 60, "4", "30'"),
            Line("shot-blocked", "Away City", 85, 55, "5", "44'")) + "]}";
        var shots = GoalMoves.ParseShots(json, Match);
        Assert.Equal(new[] { ShotOutcome.Goal, ShotOutcome.Saved, ShotOutcome.Missed, ShotOutcome.Blocked }, shots.Select(s => s.Outcome).ToArray());
        Assert.Equal(new[] { true, false, true, false }, shots.Select(s => s.Home).ToArray());
        Assert.Equal(12, shots[0].Minute);
        Assert.Equal("Zz", shots[0].Player);
        Assert.Empty(GoalMoves.ParseShots("not json", Match));
    }

    [Fact]
    public void NamesAndTeamsAreReadFromThePlayItself()
    {
        var p = Plays(Play("pass", "370", 1, 1, 2, 2, name: "Hugo Larsson"))[0];
        Assert.Equal("Hugo Larsson", GoalMoves.NameOf(p));
        Assert.Equal("370", GoalMoves.TeamId(p));
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using PCDynamicIsland.Core;
using Xunit;

namespace PCDynamicIsland.Tests;

/// <summary>How a goal came about (penalty, free kick, corner, throw-in, counter-attack, own goal) as ESPN files it, and the lead-in the
/// replay gives each dead ball.</summary>
public class GoalKindTests
{
    private static readonly FootballMatch Match = new("1", "eng.1", "Home Town", "HOM", 0xFF0044AA, 1, "Away City", "AWY", 0xFFFFFFFF, 1,
        "in", "STATUS_IN_PROGRESS", "22'", "", DateTime.UtcNow, Array.Empty<GoalInfo>(), Array.Empty<CardInfo>(), "368", "370");

    private static string F(double v) => v.ToString(CultureInfo.InvariantCulture);

    // a play in the shape of ESPN's play-by-play
    private static string Play(string type, string team, double x, double y, double? x2 = null, double? y2 = null, int second = 0, string name = "")
    {
        string to = x2 is { } a && y2 is { } b ? $",\"fieldPosition2X\":{F(a)},\"fieldPosition2Y\":{F(b)}" : "";
        return $"{{\"type\":{{\"type\":\"{type}\",\"text\":\"{type}\"}},\"team\":{{\"$ref\":\"http://x/teams/{team}?lang=en\"}},\"clock\":{{\"displayValue\":\"22'\"}}," +
               $"\"wallclock\":\"2026-12-06T15:22:{second:00}Z\",\"fieldPositionX\":{F(x)},\"fieldPositionY\":{F(y)}{to},\"shortText\":\"{name} {type}\"}}";
    }

    // the goal: its type, the situation ESPN files it under, its words and where it was struck from (the away side, team 370, scores)
    private static string Goal(string type, string? info, string words, double x, double y, double goalY = 47.4, double z = 2.5, int second = 20, bool own = false, bool pen = false)
    {
        string shot = info == null ? "" : $",\"shotInfo\":{{\"text\":\"{info}\"}}";
        return $"{{\"type\":{{\"type\":\"{type}\",\"text\":\"Goal\"}},\"team\":{{\"$ref\":\"http://x/teams/370?lang=en\"}},\"clock\":{{\"displayValue\":\"22'\"}}," +
               $"\"wallclock\":\"2026-12-06T15:22:{second:00}Z\",\"fieldPositionX\":{F(x)},\"fieldPositionY\":{F(y)},\"fieldPosition2X\":100,\"fieldPosition2Y\":{F(goalY)}," +
               $"\"scoringPlay\":true,\"goalPositionY\":{F(goalY)},\"goalPositionZ\":{F(z)},\"ownGoal\":{(own ? "true" : "false")},\"penaltyKick\":{(pen ? "true" : "false")}{shot},\"text\":\"{words}\"}}";
    }

    private static GoalMove Read(params string[] plays)
    {
        var list = JsonDocument.Parse("[" + string.Join(",", plays) + "]").RootElement.EnumerateArray().Select(e => e.Clone()).ToList();
        return GoalMoves.Parse(list, Match, new GoalInfo("Cc Three", "22'", false, false, false))!;
    }

    private const string Words = "Goal! Away City 1, Home Town 0. Cc Three (Away City) right footed shot from the centre of the box to the bottom right corner.";

    [Fact]
    public void ADirectFreeKickIsAFreeKickAndNamesItsDistance()
    {
        var m = Read(Play("foul", "368", 30, 40, second: 2), Goal("goal---free-kick", "Free Kick", "Goal! Cc Three from a free kick with a right footed shot to the top right corner.", 79.5, 30.4, 47.8, 22.2));
        Assert.Equal(GoalKind.FreeKick, m.Kind);
        Assert.Single(m.Steps);
        Assert.StartsWith("Free kick · ", GoalMoves.Caption(m));
        Assert.EndsWith(" m", GoalMoves.Caption(m));
    }

    [Fact]
    public void ACornerHeaderIsACornerAndStillAHeader()
    {
        var m = Read(Play("corner-awarded", "368", 97.6, 31.6, second: 1), Play("cross", "370", 99.5, 99.5, 95.4, 50.7, 12, "Ee Five"),
            Goal("goal---header", "From Corner", "Goal! Cc Three header from the centre of the box to the bottom right corner. Assisted by Ee Five with a cross following a corner.", 95.4, 50.7, second: 14));
        Assert.Equal(GoalKind.Corner, m.Kind);
        Assert.True(m.Header);
        Assert.Equal(new[] { MoveKind.Cross, MoveKind.Goal }, m.Steps.Select(s => s.Kind).ToArray());
        Assert.True(GoalStage.Prelude(m) > 0);                                       // it starts at the flag: a lead-in with the flag and the taker
        Assert.Equal("From a corner · assist " + Lineup.ShortName("Ee Five"), GoalMoves.Caption(m));
    }

    [Fact]
    public void ACornerTheOtherSideIsCreditedWithStillBeginsTheMoveThere()
    {
        // the pass before the corner belongs to another phase of play: the corner is where this move began, whoever the feed credits it to
        var m = Read(Play("pass", "370", 60, 40, 80, 50, 2, "Aa One"), Play("corner-awarded", "368", 97.6, 31.6, second: 10), Play("cross", "370", 99.5, 99.5, 95.4, 50.7, 14, "Ee Five"),
            Goal("goal", "From Corner", Words + " following a corner.", 95.4, 50.7, second: 16));
        Assert.Equal(GoalKind.Corner, m.Kind);
        Assert.Equal(new[] { MoveKind.Cross, MoveKind.Goal }, m.Steps.Select(s => s.Kind).ToArray());
    }

    [Fact]
    public void AThrowInAFastBreakAndAnOwnGoalAreEachRead()
    {
        var thrown = Read(Play("throw-in", "370", 86, 97.5, 91, 62, 10, "Bb Two"), Goal("goal", "Throw-in Set Piece", Words, 91, 62, second: 13));
        Assert.Equal(GoalKind.ThrowIn, thrown.Kind);
        Assert.True(GoalStage.Prelude(thrown) > 0);                                   // from the touchline

        var counter = Read(Play("pass", "370", 40, 50, 70, 30, 4, "Aa One"), Goal("goal", "Fast Break", Words + " following a fast break.", 88, 44, second: 9));
        Assert.Equal(GoalKind.Counter, counter.Kind);
        Assert.Equal(0, GoalStage.Prelude(counter));
        Assert.StartsWith("Counter-attack", GoalMoves.Caption(counter));

        var own = Read(Goal("own-goal", "Own Goal", "Own Goal by Dd Four, Home Town. Home Town 0, Away City 1.", 15, 55, 52, 3, own: true));
        Assert.Equal(GoalKind.OwnGoal, own.Kind);
        Assert.Equal("OWN GOAL", GoalMoves.KindLabel(GoalMoves.KindOf(own)));
    }

    [Fact]
    public void ASetPieceIsAFreeKickWhenOneBeganTheMoveAndRegularPlayStaysOpen()
    {
        var free = Read(Play("foul", "368", 60, 20, second: 1), Play("free-kick", "370", 62, 20, 90, 45, 8, "Bb Two"), Goal("goal---header", "Set Piece", Words + " following a set piece situation.", 92, 47, second: 10));
        Assert.Equal(GoalKind.FreeKick, free.Kind);
        var plain = Read(Goal("goal", "Set Piece", Words + " following a set piece situation.", 92, 47, second: 10));
        Assert.Equal(GoalKind.SetPiece, plain.Kind);
        var regular = Read(Play("throw-in", "370", 86, 97.5, 91, 62, 10, "Bb Two"), Goal("goal", "Regular Play", Words, 91, 62, second: 13));
        Assert.Equal(GoalKind.Open, regular.Kind);                                    // the feed says regular play: not a throw-in goal
    }

    [Fact]
    public void WithoutASituationInTheFeedTheDeadBallTheMoveBeganWithDecides()
    {
        var m = Read(Play("corner-awarded", "370", 97.6, 31.6, second: 1), Play("cross", "370", 99.5, 99.5, 95.4, 50.7, 12, "Ee Five"), Goal("goal", null, Words, 95.4, 50.7, second: 14));
        Assert.Equal(GoalKind.Corner, m.Kind);
    }

    [Fact]
    public void APenaltyStartsOnTheSpotTheReplayDraws()
    {
        var m = Read(Goal("penalty---scored", "Penalty", "Goal! Cc Three converts the penalty with a right footed shot to the bottom right corner.", 88.5, 50, 46.5, 1.3, pen: true));
        Assert.Equal(GoalKind.Penalty, m.Kind);
        Assert.Equal(GoalMoves.PenaltySpotX, m.Steps[0].X1, 3);
        // the spot is 11 m from the goal line on the replay's 105 m pitch
        Assert.Equal(11.0, GoalStage.HalfLength - GoalStage.WorldX(m.Steps[0].X1), 1);
    }

    private static GoalMove Spot(GoalKind kind) => App.DemoDeadBall(kind switch { GoalKind.Penalty => "pen", GoalKind.FreeKick => "fk", GoalKind.Corner => "corner", GoalKind.ThrowIn => "throw", _ => "counter" })!;

    [Fact]
    public void ALeadInShiftsEverythingAfterItAndTheBallStandsStillInIt()
    {
        var pen = Spot(GoalKind.Penalty);
        Assert.Equal(2.0, GoalStage.Prelude(pen), 3);
        Assert.Equal(GoalStage.Intro + 2.0 + GoalStage.FinalShot, GoalStage.HitAt(pen), 3);
        Assert.Equal(GoalStage.Intro + 2.0, GoalStage.StrikeAt(pen), 3);
        Assert.Equal(GoalStage.StrikeAt(pen), GoalStage.StartOf(pen, 0), 3);
        var still = GoalStage.BallAt(pen, GoalStage.StrikeAt(pen) - 0.2);
        Assert.Equal(GoalMoves.PenaltySpotX, still.X, 3);
        Assert.Equal(0, still.K, 3);
        Assert.True(GoalStage.BallAt(pen, GoalStage.StrikeAt(pen) + 0.4).X > GoalMoves.PenaltySpotX + 1);

        var counter = Spot(GoalKind.Counter);                                         // open play: nothing is shifted
        Assert.Equal(0, GoalStage.Prelude(counter));
        Assert.Equal(GoalStage.Intro + counter.Steps.Sum(s => GoalStage.StepSeconds(s.Kind)), GoalStage.HitAt(counter), 3);
    }

    [Fact]
    public void ALeadInOnlyHappensWhereTheFirstActionStartsAtTheDeadBall()
    {
        var corner = Spot(GoalKind.Corner);
        var middle = corner with { Steps = new[] { corner.Steps[0] with { X1 = 60, Y1 = 50 }, corner.Steps[1] } };
        Assert.True(GoalStage.Prelude(corner) > 0);
        Assert.Equal(0, GoalStage.Prelude(middle));                                   // a "corner" goal whose move doesn't start at the flag
        var throwIn = Spot(GoalKind.ThrowIn);
        Assert.Equal(0, GoalStage.Prelude(throwIn with { Steps = new[] { throwIn.Steps[0] with { Y1 = 50 }, throwIn.Steps[1] } }));
        var wide = Spot(GoalKind.FreeKick) with { Steps = new[] { new MoveStep(MoveKind.Cross, 60, 8, 92, 50, "A B"), new MoveStep(MoveKind.Goal, 92, 50, 100, 47, "C D") } };
        Assert.Equal(1.2, GoalStage.Prelude(wide), 3);                                // a free kick swung in from the wing: a run-up, no wall
        Assert.Null(GoalStage.Wall(wide));
    }

    [Fact]
    public void TheTakerStepsBackWaitsAndArrivesAtTheBallAsItIsStruck()
    {
        foreach (var kind in new[] { GoalKind.Penalty, GoalKind.FreeKick, GoalKind.Corner, GoalKind.ThrowIn })
        {
            var m = Spot(kind);
            double bx = GoalStage.WorldX(m.Steps[0].X1), bz = GoalStage.WorldZ(m.Steps[0].Y1), strike = GoalStage.StrikeAt(m);
            double Away(GoalStage.Taker k) => Math.Sqrt((k.X - bx) * (k.X - bx) + (k.Z - bz) * (k.Z - bz));
            Assert.False(GoalStage.TakerAt(m, GoalStage.Intro - 0.1).Visible);
            Assert.False(GoalStage.TakerAt(m, strike).Visible);                       // from the strike the ordinary player disc takes over
            var last = GoalStage.TakerAt(m, strike - 0.01);
            Assert.True(last.Visible && last.Running);
            Assert.True(Away(last) < 0.35, $"{kind}: {Away(last):0.00} m from the ball at the strike");
            var wait = GoalStage.TakerAt(m, strike - GoalStage.RunUp(m) - 0.05);
            Assert.False(wait.Running);
            Assert.True(Away(wait) > 1.2, $"{kind}: stands {Away(wait):0.00} m off the ball");
        }
    }

    [Fact]
    public void TheWallStandsNineMetresFromTheBallOnTheLineToGoal()
    {
        var m = Spot(GoalKind.FreeKick);
        var w = GoalStage.Wall(m)!.Value;
        double bx = GoalStage.WorldX(m.Steps[0].X1), bz = GoalStage.WorldZ(m.Steps[0].Y1);
        double dx = w.X - bx, dz = w.Z - bz;
        Assert.Equal(9.15, Math.Sqrt(dx * dx + dz * dz), 2);
        double gx = GoalStage.HalfLength - bx, gz = -bz;                              // ball to the middle of the goal
        Assert.Equal(0, dx * gz - dz * gx, 3);                                        // on that line
        Assert.Equal(0, dx * w.AlongX + dz * w.AlongZ, 3);                            // and the wall runs across it
        Assert.Null(GoalStage.Wall(Spot(GoalKind.Penalty)));
    }

    [Fact]
    public void TheCameraHasNoJumpAtTheStrikeOrWhenItSettlesOnTheSpot()
    {
        foreach (var kind in new[] { GoalKind.Penalty, GoalKind.FreeKick, GoalKind.Corner, GoalKind.ThrowIn })
        {
            var m = Spot(kind);
            foreach (double at in new[] { GoalStage.StrikeAt(m), GoalStage.Intro + 0.25 })
            {
                var a = GoalStage.CameraAt(m, at - 0.002);
                var b = GoalStage.CameraAt(m, at + 0.002);
                Assert.True(Math.Abs(a.X - b.X) < 0.2 && Math.Abs(a.Z - b.Z) < 0.2 && Math.Abs(a.Zoom - b.Zoom) < 0.02, $"{kind}: the camera jumps at {at:0.00} s");
            }
        }
    }

    [Fact]
    public void OnlyAPenaltyAndAFreeKickGetTheWhistle()
    {
        // the whistle is a loud, high tone just before the run-up; the corner has none
        static double Peak(GoalMove m, double from, double len)
        {
            var wav = SoundCues.MoveTrack(m, 1.0);
            int rate = BitConverter.ToInt32(wav, 24), start = 44 + 2 * (int)(from * rate), end = Math.Min(wav.Length - 1, start + 2 * (int)(len * rate));
            double peak = 0;
            for (int i = start; i + 1 < end; i += 2) peak = Math.Max(peak, Math.Abs((double)BitConverter.ToInt16(wav, i)));
            return peak;
        }
        var pen = Spot(GoalKind.Penalty);
        double at = GoalStage.StrikeAt(pen) - GoalStage.RunUp(pen) - 0.2;
        Assert.True(Peak(pen, at, 0.3) > 3000);
        var corner = Spot(GoalKind.Corner);
        double cornerAt = GoalStage.StrikeAt(corner) - GoalStage.RunUp(corner) - 0.2;
        Assert.True(Peak(corner, cornerAt, 0.3) < 500);
    }
}

using System.Linq;
using PCDynamicIsland.Core;
using Xunit;

namespace PCDynamicIsland.Tests;

public class CelebrationTests
{
    [Fact]
    public void EveryMajorLeagueHasItsOwnCelebration()
    {
        string[] majors = { "eng.1", "esp.1", "ita.1", "ger.1", "fra.1" };
        var kinds = majors.Select(Celebrations.For).ToList();
        Assert.Equal(majors.Length, kinds.Distinct().Count());
        Assert.DoesNotContain(Celebration.Confetti, kinds);
        Assert.Equal(Celebration.Starball, Celebrations.For("uefa.champions"));
        Assert.Equal(Celebration.Fireworks, Celebrations.For("fifa.world"));
        Assert.Equal(Celebration.Confetti, Celebrations.For("unknown.league"));
    }

    [Fact]
    public void GoalWordFollowsTheCompetitionLanguage()
    {
        Assert.Equal("GOAL!", Celebrations.Word("eng.1"));
        Assert.Equal("TOR!", Celebrations.Word("ger.1"));
        Assert.Equal("BUT!", Celebrations.Word("fra.1"));
        Assert.True(Celebrations.IsArabic(Celebrations.Word("caf.champions")));
        Assert.False(Celebrations.IsArabic(Celebrations.Word("esp.1")));
    }
}

public class ImageCropTests
{
    [Fact]
    public void FaceSquareCentresTheFaceAndStaysInside()
    {
        // a 400x600 portrait with the face near the top
        var (x, y, s) = ImageCrop.FaceSquare(400, 600, (170, 90, 60, 70));
        Assert.InRange(s, 150, 400);
        Assert.True(x >= 0 && y >= 0 && x + s <= 400 && y + s <= 600);
        double fx = 170 + 30, fy = 90 + 35;
        Assert.InRange(fx, x + s * 0.35, x + s * 0.65);
        Assert.InRange(fy, y + s * 0.2, y + s * 0.6);
    }

    [Fact]
    public void FaceAtTheEdgeIsClampedIntoTheImage()
    {
        var (x, y, s) = ImageCrop.FaceSquare(300, 300, (270, 0, 30, 30));
        Assert.True(x >= 0 && y >= 0 && x + s <= 300 && y + s <= 300);
    }

    [Fact]
    public void WithoutAFaceAPortraitIsCutFromTheTop()
    {
        var (x, y, s) = ImageCrop.FaceSquare(400, 800, null);
        Assert.Equal(400, s);
        Assert.Equal(0, x);
        Assert.InRange(y, 0, 40);
        var land = ImageCrop.FaceSquare(800, 400, null);
        Assert.Equal((200, 0, 400), land);
    }

    [Fact]
    public void OpaqueBoundsFindsTheCrest()
    {
        int w = 10, h = 8, stride = w * 4;
        var px = new byte[stride * h];
        for (int yy = 2; yy <= 5; yy++) for (int xx = 3; xx <= 7; xx++) px[yy * stride + xx * 4 + 3] = 255;
        Assert.Equal((3, 2, 5, 4), ImageCrop.OpaqueBounds(px, w, h, stride));
        Assert.Null(ImageCrop.OpaqueBounds(new byte[stride * h], w, h, stride));
    }

    [Fact]
    public void DarkShareTellsNavyFromWhite()
    {
        int w = 4, h = 1, stride = 16;
        var navy = new byte[] { 80, 20, 10, 255, 80, 20, 10, 255, 80, 20, 10, 255, 80, 20, 10, 255 };
        var white = Enumerable.Repeat((byte)255, 16).ToArray();
        Assert.True(ImageCrop.DarkShare(navy, w, h, stride) > 0.9);
        Assert.True(ImageCrop.DarkShare(white, w, h, stride) < 0.1);
    }
}

public class FootballExtrasTests
{
    private static FootballMatch M(string id, string h, string a, int hs, int @as, string state = "in") =>
        new(id, "eng.1", h, h, 0, hs, a, a, 0, @as, state, "", "60'", "", System.DateTime.UtcNow.AddHours(1), System.Array.Empty<GoalInfo>(), System.Array.Empty<CardInfo>(), h, a);

    [Fact]
    public void TableAsItStandsCountsLiveScoresAndArrows()
    {
        var table = new System.Collections.Generic.List<TableRow> { new(1, "A", "A", 10, 25, 10, "A"), new(2, "B", "B", 10, 24, 12, "B"), new(3, "C", "C", 10, 20, 3, "C") };
        var now = Standings.AsItStands(table, new[] { M("1", "B", "C", 2, 0), M("2", "X", "Y", 0, 0, "post") });
        Assert.Equal("B", now[0].TeamId); Assert.Equal(1, now[0].Move); Assert.True(now[0].Live);
        Assert.Equal(27, now[0].Points); Assert.Equal(11, now[0].Played); Assert.Equal(14, now[0].GoalDiff);
        Assert.Equal("A", now[1].TeamId); Assert.Equal(-1, now[1].Move); Assert.False(now[1].Live);
        Assert.Equal("now 1st ▲1", Standings.PlaceLine(now, "B"));
        Assert.Equal(table, Standings.AsItStands(table, new[] { M("3", "A", "B", 1, 0, "post") }));
        Assert.Equal("22nd", Standings.Ordinal(22)); Assert.Equal("11th", Standings.Ordinal(11)); Assert.Equal("3rd", Standings.Ordinal(3));
    }

    [Fact]
    public void PredictionPoints()
    {
        Assert.Equal(3, PredictionStore.Score(2, 1, 2, 1));
        Assert.Equal(2, PredictionStore.Score(3, 2, 2, 1));
        Assert.Equal(2, PredictionStore.Score(0, 0, 1, 1));
        Assert.Equal(1, PredictionStore.Score(3, 0, 2, 1));
        Assert.Equal(0, PredictionStore.Score(1, 2, 2, 1));
    }

    [Fact]
    public void PredictionsCloseAtKickOffAndSettleOnce()
    {
        string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pred-" + System.Guid.NewGuid() + ".json");
        try
        {
            var store = new PredictionStore(path);
            var m = M("77", "LIV", "ARS", 0, 0, "pre");
            Assert.True(store.Guess(m, 2, 1, System.DateTime.UtcNow));
            Assert.False(store.Guess(m with { State = "in" }, 3, 0, System.DateTime.UtcNow));
            var p = store.Settle(m with { State = "post", HomeScore = 2, AwayScore = 1 });
            Assert.Equal(3, p!.Points);
            Assert.Equal(3, store.Settle(m with { State = "post", HomeScore = 0, AwayScore = 5 })!.Points);   // once
            Assert.Equal(3, new PredictionStore(path).For("77")!.Points);                                      // kept on disk
            Assert.Equal("Your guess 2–1 · +3", PredictionStore.Line(p));
        }
        finally { System.IO.File.Delete(path); }
    }

    [Fact]
    public void VarDisallowedGoalIsReported()
    {
        var before = M("5", "LIV", "ARS", 1, 0) with { Goals = new[] { new GoalInfo("Salah", "60'", true, false, false) } };
        var after = M("5", "LIV", "ARS", 0, 0);
        var c = Football.Diff(before, after).Single();
        Assert.Equal("var", c.Kind); Assert.True(c.Goal!.ForHome); Assert.Equal("Salah", c.Goal.Scorer);
        var card = MoreCards.MatchUpdate(c);
        Assert.Equal("GOAL DISALLOWED", card.Match!.Headline);
        Assert.Equal(1, card.Match.PrevHome);
        // a goal after that is a new goal again
        Assert.Equal("goal", Football.Diff(after, before).Single().Kind);
    }

    [Fact]
    public void LineupPlacesFormationAndSides()
    {
        var xi = new TeamLineup("4-3-3", new[] { "G", "RB", "CD-R", "CD-L", "LB", "CM-R", "DM", "CM-L", "RW", "F", "LW" }
            .Select((p, i) => new LineupPlayer("P" + i, (i + 1).ToString(), p)).ToList());
        var places = Lineup.Place(xi);
        Assert.Equal(11, places.Count);
        Assert.Equal(0, places[0].Depth);
        Assert.Equal(4, places.Count(p => p.Depth == 1.0 / 3));
        var back = places.Where(p => p.Depth == 1.0 / 3).OrderBy(p => p.Across).ToList();
        Assert.Equal("RB", back[0].Player.Pos); Assert.Equal("LB", back[^1].Player.Pos);
        Assert.Equal("van Dijk", Lineup.ShortName("Virgil van Dijk"));
        Assert.Equal("Mac Allister", Lineup.ShortName("Alexis Mac Allister"));
        Assert.Equal("Salah", Lineup.ShortName("Mohamed Salah"));
        Assert.Equal("Gabriel", Lineup.ShortName("Gabriel"));
    }

    [Fact]
    public void DisallowedLightIsBetweenCardsAndFullTime()
    {
        Assert.True(LightCue.Disallowed > LightCue.RedCard && LightCue.Disallowed < LightCue.FullTime);
        var show = new LightShow();
        Assert.True(show.Trigger(LightCue.Disallowed, 0, new Rgb(200, 0, 0)));
        Assert.NotNull(show.At(0.5, 0.14, 0.1));
        Assert.NotNull(show.At(1.5, 0.5, 0.9));
    }
}

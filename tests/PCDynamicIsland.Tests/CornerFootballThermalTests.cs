using System;
using System.Buffers.Binary;
using System.Linq;
using System.Text;
using PCDynamicIsland.Core;
using Xunit;

namespace PCDynamicIsland.Tests;

// Corner placement, live football parsing / change detection, Argus Monitor shared-memory parsing, private-repo release assets.
public class CornerFootballThermalTests
{
    // ------------------------------------------------------------------ placement
    [Fact]
    public void Placement_BottomRightSitsAboveTaskbarAndRightAligned()
    {
        // 1920x1080 monitor, 48 px taskbar at the bottom, 100 % scale, 200x50 window
        var (x, y) = IslandPlacement.Place(IslandPosition.BottomRight, 0, 0, 1920, 1080, 0, 0, 1920, 1032, 200, 50, 1.0, false, 0, 0);
        Assert.Equal(1920 - 12 - 200, x);
        Assert.Equal(1032 - 10 - 50, y);
    }

    [Fact]
    public void Placement_TopCentreDockAndScaledOffsets()
    {
        var (x, y) = IslandPlacement.Place(IslandPosition.TopCenter, 0, 0, 1920, 1080, 0, 0, 1920, 1032, 200, 50, 1.5, true, 4, 2);
        Assert.Equal(860 + 6, x);
        Assert.Equal(0 + 3, y);
        var (lx, ly) = IslandPlacement.Place(IslandPosition.TopLeft, 0, 0, 1920, 1080, 0, 40, 1920, 1080, 100, 40, 1.0, false, 0, 0);
        Assert.Equal(12, lx); Assert.Equal(46, ly);   // below a top taskbar
        Assert.True(IslandPlacement.IsBottom(IslandPosition.BottomCenter));
        Assert.Equal(-1, IslandPlacement.Horizontal(IslandPosition.BottomLeft));
    }

    // ------------------------------------------------------------------ football
    private static string Board(string state, string name, int hs, int aws, string clock, string detailsJson) => $$$"""
    {"events":[{"id":"777","date":"2026-12-03T20:00Z","competitions":[{
      "status":{"displayClock":"{{{clock}}}","type":{"name":"{{{name}}}","state":"{{{state}}}","shortDetail":"{{{clock}}}"}},
      "competitors":[
        {"homeAway":"home","score":"{{{hs}}}","team":{"id":"1","abbreviation":"LIV","shortDisplayName":"Liverpool","color":"000000","alternateColor":"c8102e"}},
        {"homeAway":"away","score":"{{{aws}}}","team":{"id":"2","abbreviation":"MCI","shortDisplayName":"Man City","color":"6cabdd"}}],
      "details":[{{{detailsJson}}}]}]}]}
    """;

    private const string Goal1 = """{"type":{"text":"Goal"},"clock":{"displayValue":"12'"},"team":{"id":"1"},"scoringPlay":true,"ownGoal":false,"penaltyKick":false,"athletesInvolved":[{"displayName":"Mohamed Salah"}]}""";
    private const string Goal2 = """{"type":{"text":"Penalty - Scored"},"clock":{"displayValue":"55'"},"team":{"id":"2"},"scoringPlay":true,"ownGoal":false,"penaltyKick":true,"athletesInvolved":[{"displayName":"Erling Haaland"}]}""";
    private const string Red = """{"type":{"text":"Red Card"},"clock":{"displayValue":"60'"},"team":{"id":"2"},"scoringPlay":false,"athletesInvolved":[{"displayName":"Rodri"}]}""";

    [Fact]
    public void Football_ParsesTeamsScorersColoursAndStatus()
    {
        var m = Football.ParseScoreboard(Board("in", "STATUS_SECOND_HALF", 1, 1, "55'", Goal1 + "," + Goal2), "eng.1").Single();
        Assert.Equal("LIV", m.HomeTag); Assert.Equal("Man City", m.Away);
        Assert.Equal(0xFFC8102Eu, m.HomeArgb);                  // black primary colour falls back to the alternate one
        Assert.Equal("LIV 1 – 1 MCI", m.ScoreLine);
        Assert.True(m.Live); Assert.Equal("55'", m.Status);
        Assert.Equal(2, m.Goals.Count);
        Assert.True(m.Goals[0].ForHome); Assert.Equal("Mohamed Salah", m.Goals[0].Scorer);
        Assert.True(m.Goals[1].Penalty); Assert.False(m.Goals[1].ForHome);
    }

    [Fact]
    public void Football_DiffReportsKickoffGoalsRedHalfAndFullTimeOnce()
    {
        FootballMatch P(string st, string name, int h, int a, string det) => Football.ParseScoreboard(Board(st, name, h, a, "x", det), "eng.1").Single();
        var pre = P("pre", "STATUS_SCHEDULED", 0, 0, "");
        var ko = P("in", "STATUS_FIRST_HALF", 0, 0, "");
        var g1 = P("in", "STATUS_FIRST_HALF", 1, 0, Goal1);
        var ht = P("in", "STATUS_HALFTIME", 1, 0, Goal1);
        var red = P("in", "STATUS_SECOND_HALF", 1, 1, Goal1 + "," + Goal2 + "," + Red);
        var ft = P("post", "STATUS_FULL_TIME", 1, 1, Goal1 + "," + Goal2 + "," + Red);

        Assert.Empty(Football.Diff(null, g1));                                         // first sight never replays old goals
        Assert.Equal("kickoff", Football.Diff(pre, ko).Single().Kind);
        var goal = Football.Diff(ko, g1).Single();
        Assert.Equal("goal", goal.Kind); Assert.Equal("Mohamed Salah", goal.Goal!.Scorer);
        Assert.Equal("halftime", Football.Diff(g1, ht).Single().Kind);
        var kinds = Football.Diff(ht, red).Select(c => c.Kind).ToList();
        Assert.Equal(new[] { "goal", "red" }, kinds);
        Assert.Equal("fulltime", Football.Diff(red, ft).Single().Kind);
        Assert.Empty(Football.Diff(ft, ft));
    }

    [Fact]
    public void Football_GoalAnnouncedOnceThenScorerFilledIn()
    {
        var a = Football.ParseScoreboard(Board("in", "STATUS_FIRST_HALF", 0, 0, "11'", ""), "eng.1").Single();
        var b = Football.ParseScoreboard(Board("in", "STATUS_FIRST_HALF", 1, 0, "12'", ""), "eng.1").Single();       // score first
        var c = Football.ParseScoreboard(Board("in", "STATUS_FIRST_HALF", 1, 0, "13'", Goal1), "eng.1").Single();    // then the scorer
        Assert.Equal("goal", Football.Diff(a, b).Single().Kind);
        var fill = Football.Diff(b, c).Single();
        Assert.Equal("scorer", fill.Kind);
        Assert.Equal("Mohamed Salah", fill.Goal!.Scorer);
        // score and details together: one goal, nothing more
        Assert.Equal("goal", Football.Diff(a, c).Single().Kind);
        // two goals in one poll, details for one: two goals
        var d = Football.ParseScoreboard(Board("in", "STATUS_SECOND_HALF", 1, 1, "56'", Goal1 + "," + Goal2), "eng.1").Single();
        var two = Football.Diff(a, d);
        Assert.Equal(2, two.Count(x => x.Kind == "goal"));
    }

    [Fact]
    public void Football_PollsFastOnlyWhileLive()
    {
        var now = new DateTime(2026, 12, 5, 20, 0, 0, DateTimeKind.Utc);
        FootballMatch M(string state, DateTime start) => Football.ParseScoreboard(Board(state, "x", 0, 0, "1'", ""), "eng.1").Single() with { StartUtc = start };
        Assert.Equal(PCDynamicIsland.Modules.FootballModule.LiveEvery, PCDynamicIsland.Modules.FootballModule.NextPoll(new[] { M("in", now) }, now, 15));
        Assert.True(PCDynamicIsland.Modules.FootballModule.LiveEvery <= TimeSpan.FromSeconds(8));
        Assert.Equal(PCDynamicIsland.Modules.FootballModule.SoonEvery, PCDynamicIsland.Modules.FootballModule.NextPoll(new[] { M("pre", now.AddMinutes(20)) }, now, 15));
        Assert.Equal(PCDynamicIsland.Modules.FootballModule.IdleEvery, PCDynamicIsland.Modules.FootballModule.NextPoll(new[] { M("post", now.AddHours(-3)) }, now, 15));
    }

    [Fact]
    public void Football_ScoreBeforeDetailsStillCountsAsGoal()
    {
        var a = Football.ParseScoreboard(Board("in", "STATUS_FIRST_HALF", 0, 0, "20'", ""), "eng.1").Single();
        var b = Football.ParseScoreboard(Board("in", "STATUS_FIRST_HALF", 0, 1, "21'", ""), "eng.1").Single();
        var c = Football.Diff(a, b).Single();
        Assert.Equal("goal", c.Kind); Assert.False(c.Goal!.ForHome);
    }

    [Fact]
    public void Football_FollowedTeamsAndLeagueCatalogue()
    {
        var m = Football.ParseScoreboard(Board("in", "STATUS_FIRST_HALF", 0, 0, "1'", ""), "eng.1").Single();
        Assert.True(Football.IsFollowed(m, "Real Madrid, liverpool"));
        Assert.True(Football.IsFollowed(m, "MCI"));
        Assert.False(Football.IsFollowed(m, "Arsenal"));
        Assert.False(Football.IsFollowed(m, ""));
        Assert.Equal(1, Leagues.Find("uefa.champions").GoalStyle);
        Assert.Equal(2, Leagues.Find("fifa.world").GoalStyle);
        Assert.Equal("x.y", Leagues.Find("x.y").Name);
        Assert.Equal(Leagues.All.Length, Leagues.All.Select(l => l.Id).Distinct().Count());
    }

    [Fact]
    public void Football_StandingsSortedByRank()
    {
        const string json = """
        {"children":[{"standings":{"entries":[
          {"team":{"abbreviation":"MCI","shortDisplayName":"Man City"},"stats":[{"name":"rank","value":2},{"name":"points","value":28},{"name":"gamesPlayed","value":13},{"name":"pointDifferential","value":14}]},
          {"team":{"abbreviation":"ARS","shortDisplayName":"Arsenal"},"stats":[{"name":"rank","value":1},{"name":"points","value":30},{"name":"gamesPlayed","value":13},{"name":"pointDifferential","value":10}]}]}}]}
        """;
        var t = Football.ParseStandings(json);
        Assert.Equal("ARS", t[0].Tag); Assert.Equal(30, t[0].Points); Assert.Equal(14, t[1].GoalDiff);
    }

    // ------------------------------------------------------------------ Argus Monitor
    private static byte[] ArgusSnapshot(params (byte Type, double Value)[] sensors)
    {
        var b = new byte[ArgusData.Size];
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(0), ArgusData.Signature);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(12), 3);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(16), 42);
        var ordered = sensors.OrderBy(s => s.Type).ToArray();
        for (int t = 0; t < 32; t++)
        {
            int first = Array.FindIndex(ordered, s => s.Type == t);
            int count = ordered.Count(s => s.Type == t);
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(20 + t * 4), (uint)(first < 0 ? 0 : first));
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(20 + 128 + t * 4), (uint)count);
        }
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(276), (uint)ordered.Length);
        for (int i = 0; i < ordered.Length; i++)
        {
            int o = 344 + i * 209;
            b[o] = ordered[i].Type;
            Encoding.Unicode.GetBytes("Sensor").CopyTo(b, o + 1);
            BinaryPrimitives.WriteDoubleLittleEndian(b.AsSpan(o + 193), ordered[i].Value);
        }
        return b;
    }

    [Fact]
    public void Argus_ReadsHottestTemperaturesAndLoads()
    {
        var r = ArgusData.Parse(ArgusSnapshot((ArgusData.CpuTemperature, 61.5), (ArgusData.CpuTemperature, 70.25), (ArgusData.GpuTemperature, 64),
            (ArgusData.CpuLoad, 40), (ArgusData.CpuLoad, 60), (ArgusData.GpuLoad, 91), (3, 1200)))!;
        Assert.Equal(70.25, r.CpuTemp); Assert.Equal(64, r.GpuTemp);
        Assert.Equal(50, r.CpuLoad); Assert.Equal(91, r.GpuLoad); Assert.Equal(42u, r.Cycle);
    }

    [Fact]
    public void Argus_RejectsMissingOrCorruptData()
    {
        Assert.Null(ArgusData.Parse(new byte[ArgusData.Size]));                         // Argus closed: signature 0
        var bad = ArgusSnapshot((ArgusData.CpuTemperature, 50));
        BinaryPrimitives.WriteUInt32LittleEndian(bad.AsSpan(20 + 128 + 6 * 4), 600);   // count larger than the total
        Assert.Null(ArgusData.Parse(bad));
        var none = ArgusData.Parse(ArgusSnapshot((3, 900)))!;
        Assert.Null(none.CpuTemp); Assert.Null(none.GpuTemp);
    }

    // ------------------------------------------------------------------ private-repo updates
    [Fact]
    public void Release_KeepsTheAssetApiUrlForPrivateDownloads()
    {
        const string json = """
        {"tag_name":"v0.4.12","html_url":"https://github.com/o/r/releases/tag/v0.4.12","body":"","draft":false,"prerelease":false,"assets":[
          {"name":"PCDynamicIsland-win-x64-v0.4.12.zip","url":"https://api.github.com/repos/o/r/releases/assets/99",
           "browser_download_url":"https://github.com/o/r/releases/download/v0.4.12/PCDynamicIsland-win-x64-v0.4.12.zip",
           "digest":"sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"}]}
        """;
        var r = UpdateLogic.ParseLatest(json, false)!;
        Assert.Equal("https://api.github.com/repos/o/r/releases/assets/99", r.ZipApiUrl);
        Assert.Equal(new string('a', 64), r.Sha256);
        Assert.True(UpdateLogic.IsNewer(r, "0.4.0"));
    }
}

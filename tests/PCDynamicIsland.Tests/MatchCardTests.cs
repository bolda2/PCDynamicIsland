using System;
using System.Linq;
using PCDynamicIsland.Core;
using Xunit;

namespace PCDynamicIsland.Tests;

// Broadcast match cards, pre-match line-ups, scorer pictures and the rotating compact pill styles.
public class MatchCardTests
{
    private static FootballMatch M(string state = "in", int h = 2, int a = 1) =>
        new("401", "eng.1", "Liverpool", "LIV", 0xFFC8102E, h, "Everton", "EVE", 0xFF003399, a, state, "STATUS_SECOND_HALF", "67'", "67'",
            new DateTime(2026, 12, 3, 20, 0, 0, DateTimeKind.Utc), Array.Empty<GoalInfo>(), Array.Empty<CardInfo>(), "364", "368");

    [Fact]
    public void GoalCard_RollsTheScoringSideFromThePreviousScore()
    {
        var home = MoreCards.Goal(M(h: 2, a: 1), new GoalInfo("Mohamed Salah", "67'", true, false, true, "123"));
        Assert.Equal(MatchViewKind.Goal, home.Match!.Kind);
        Assert.Equal(1, home.Match.PrevHome); Assert.Equal(1, home.Match.PrevAway);
        Assert.Contains("Penalty", home.Match.Detail);
        var away = MoreCards.Goal(M(h: 2, a: 1), new GoalInfo("Beto", "40'", false, false, false));
        Assert.Equal(2, away.Match!.PrevHome); Assert.Equal(0, away.Match.PrevAway);
        var unknown = MoreCards.Goal(M(), new GoalInfo("", "70'", true, false, false));
        Assert.Equal("Liverpool", unknown.Match!.Goal!.Scorer);        // score moved before the scorer was known
    }

    [Fact]
    public void UpdateCard_ListsScorersAtFullTime()
    {
        var m = M("post", 3, 1) with { Goals = new[] { new GoalInfo("Mohamed Salah", "12'", true, false, false), new GoalInfo("Mohamed Salah", "67'", true, false, true), new GoalInfo("Beto", "40'", false, false, false) } };
        var c = MoreCards.MatchUpdate(new MatchChange(m, "fulltime"));
        Assert.Equal("FULL-TIME", c.Match!.Headline);
        Assert.Contains("Salah 12', 67' p", c.Match.Detail);
        Assert.Contains("Beto 40'", c.Match.Detail);
        Assert.Equal("RED CARD", MoreCards.MatchUpdate(new MatchChange(m, "red", Card: new CardInfo("Rodri", "60'", false))).Match!.Headline);
    }

    [Fact]
    public void PrematchCard_ExpandsOnlyWithLineups()
    {
        var xi = new TeamLineup("4-3-3", Enumerable.Range(1, 11).Select(i => new LineupPlayer("P" + i, i.ToString(), "")).ToList());
        var with = MoreCards.Prematch(M("pre", 0, 0), xi, xi);
        Assert.True(with.Expandable);
        Assert.Equal(MatchViewKind.Prematch, with.Match!.Kind);
        Assert.True(MatchViewLayout.Size(with.Match, true).H > MatchViewLayout.Size(with.Match, false).H);
        var without = MoreCards.Prematch(M("pre", 0, 0), null, null);
        Assert.False(without.Expandable);
        Assert.Equal("Line-ups not out yet", without.Match!.Detail);
        Assert.Equal(MatchViewLayout.Size(without.Match, true), MatchViewLayout.Size(without.Match, false));
    }

    [Fact]
    public void Layout_CountdownInitialsAndContrast()
    {
        var ko = new DateTime(2026, 12, 3, 20, 0, 0, DateTimeKind.Utc);
        Assert.Equal("14:05", MatchViewLayout.Countdown(ko, ko.AddMinutes(-14).AddSeconds(-5)));
        Assert.Equal("1:02:03", MatchViewLayout.Countdown(ko, ko.AddHours(-1).AddMinutes(-2).AddSeconds(-3)));
        Assert.Equal("Now", MatchViewLayout.Countdown(ko, ko.AddSeconds(1)));
        Assert.Equal("MS", MatchViewLayout.Initials("Mohamed Salah"));
        Assert.Equal("RO", MatchViewLayout.Initials("Rodri"));
        Assert.True(MatchViewLayout.DarkText(0xFFFFFFFF));
        Assert.False(MatchViewLayout.DarkText(0xFFC8102E));
    }

    [Fact]
    public void Board_ShowsThreeRowsCollapsedAndUpToTenExpanded()
    {
        var rows = Enumerable.Range(0, 12).Select(i => M() with { Id = i.ToString() }).ToList();
        var c = MoreCards.Scoreboard(Leagues.Find("eng.1"), rows, true, "", () => { }, false);
        Assert.True(c.Expandable);
        Assert.Equal(3, MatchViewLayout.BoardRows(c.Match!, false));
        Assert.Equal(10, MatchViewLayout.BoardRows(c.Match!, true));
        Assert.Equal(MatchViewKind.Board, MoreCards.PrematchGroup(rows.Take(2).ToList()).Match!.Kind);
    }

    [Fact]
    public void Lineups_ParsedInFormationOrderAndNullBeforePublication()
    {
        const string json = """
        {"rosters":[
          {"homeAway":"home","formation":"4-2-3-1","roster":[
            {"starter":true,"jersey":"5","formationPlace":"5","athlete":{"displayName":"Michael Keane"},"position":{"abbreviation":"CD-R"}},
            {"starter":true,"jersey":"1","formationPlace":"1","athlete":{"displayName":"Jordan Pickford"},"position":{"abbreviation":"G"}},
            {"starter":false,"jersey":"12","athlete":{"displayName":"Sub"}}]},
          {"homeAway":"away","formation":"4-3-3","roster":[
            {"starter":true,"jersey":"1","formationPlace":"1","athlete":{"displayName":"Alisson Becker"}}]}]}
        """;
        var xi = Football.ParseLineups(json)!.Value;
        Assert.Equal("4-2-3-1", xi.Home.Formation);
        Assert.Equal(new[] { "Jordan Pickford", "Michael Keane" }, xi.Home.XI.Select(p => p.Name));
        Assert.Equal("Alisson Becker", xi.Away.XI.Single().Name);
        Assert.Null(Football.ParseLineups("""{"rosters":[{"homeAway":"home","roster":[]},{"homeAway":"away","roster":[]}]}"""));
        Assert.Null(Football.ParseLineups("{}"));
    }

    [Fact]
    public void Scoreboard_KeepsAthleteAndTeamIds()
    {
        const string json = """
        {"events":[{"id":"9","date":"2026-12-03T20:00Z","competitions":[{
          "status":{"displayClock":"5'","type":{"name":"STATUS_FIRST_HALF","state":"in","shortDetail":"5'"}},
          "competitors":[{"homeAway":"home","score":"1","team":{"id":"364","abbreviation":"LIV","shortDisplayName":"Liverpool","color":"c8102e"}},
                         {"homeAway":"away","score":"0","team":{"id":"368","abbreviation":"EVE","shortDisplayName":"Everton","color":"003399"}}],
          "details":[{"type":{"text":"Goal"},"clock":{"displayValue":"5'"},"team":{"id":"364"},"scoringPlay":true,"athletesInvolved":[{"id":"257206","displayName":"Dominik Szoboszlai"}]}]}]}]}
        """;
        var m = Football.ParseScoreboard(json, "eng.1").Single();
        Assert.Equal("364", m.HomeId); Assert.Equal("368", m.AwayId);
        Assert.Equal("257206", m.Goals.Single().AthleteId);
        Assert.Equal("https://a.espncdn.com/i/teamlogos/soccer/500/364.png", FootballMatch.LogoUrl(m.HomeId));
        Assert.Equal("", FootballMatch.LogoUrl("../x"));
    }

    [Fact]
    public void Photos_OnlyTheRightPlayerAndTrustedHosts()
    {
        Assert.True(PhotoLookup.TitleMatches("Vinícius Júnior", "Vinicius Junior"));
        Assert.True(PhotoLookup.TitleMatches("Dominik Szoboszlai", "Dominik Szoboszlai"));
        Assert.False(PhotoLookup.TitleMatches("Liverpool F.C.", "Mohamed Salah"));
        const string ok = """{"query":{"pages":[{"title":"Mohamed Salah","thumbnail":{"source":"https://upload.wikimedia.org/a/b.jpg"}}]}}""";
        Assert.Equal("https://upload.wikimedia.org/a/b.jpg", PhotoLookup.ParseWikiThumb(ok, "Mohamed Salah"));
        Assert.Null(PhotoLookup.ParseWikiThumb(ok.Replace("Mohamed Salah\",", "Egypt national football team\","), "Mohamed Salah"));
        Assert.Null(PhotoLookup.ParseWikiThumb(ok.Replace("https://upload.wikimedia.org", "http://evil.example"), "Mohamed Salah"));
        Assert.Null(PhotoLookup.ParseWikiThumb("not json", "x"));
        Assert.True(PhotoLookup.IsTrustedImage("https://stitcher.espn.com/x.png"));
        Assert.False(PhotoLookup.IsTrustedImage("https://wikimedia.org.evil.com/x.png"));
        Assert.StartsWith("https://stitcher.espn.com/sports/soccer/leagues/eng.1/events/401/athletes/257206/", PhotoLookup.JerseyUrl("eng.1", "401", "257206"));
        Assert.Equal("", PhotoLookup.JerseyUrl("eng.1", "demo", "1"));
        Assert.Contains("Mohamed%20Salah%20footballer", PhotoLookup.WikiSearchUrl("Mohamed Salah"));
    }

    [Fact]
    public void CompactStyle_RotatesWithoutRepeatsOrStaysFixed()
    {
        var t0 = new DateTime(2026, 12, 3, 0, 0, 0, DateTimeKind.Local);
        var seq = Enumerable.Range(0, 60).Select(i => CompactStyles.Current(-1, t0.AddMinutes(i * CompactStyles.PeriodMinutes))).ToList();
        for (int i = 1; i < seq.Count; i++) Assert.NotEqual(seq[i - 1], seq[i]);
        Assert.Equal(CompactStyles.Count, seq.Take(CompactStyles.Count).Distinct().Count());
        Assert.Equal(seq[0], CompactStyles.Current(-1, t0.AddMinutes(CompactStyles.PeriodMinutes - 1)));
        Assert.Equal(CompactStyle.Neon, CompactStyles.Current((int)CompactStyle.Neon, t0));
        Assert.Equal(CompactStyle.Minimal, CompactStyles.Current(99, t0));
    }
}

public class AppThemeTests
{
    [Fact]
    public void KnownAppsUseBrandColoursAndUnknownAppsAStableStyle()
    {
        Assert.Equal(0xFF1DB954u, AppThemes.For(@"C:\Users\x\AppData\Roaming\Spotify\Spotify.exe").Argb);
        Assert.Equal(CompactStyle.Neon, AppThemes.For("Discord").Style);
        var a = AppThemes.For("someNewApp"); var b = AppThemes.For("SOMENEWAPP.exe");
        Assert.Equal(0u, a.Argb);                           // colour comes from the app's icon
        Assert.Equal(a.Style, b.Style);
        Assert.True(AppThemes.IsIgnored("PCDynamicIsland.exe"));
        Assert.True(AppThemes.IsIgnored(""));
        Assert.False(AppThemes.IsIgnored("chrome"));
        Assert.Equal("spotify", AppThemes.Normalize(" Spotify.EXE "));
    }

    [Fact]
    public void IconColoursMustReadOnBlack()
    {
        Assert.Equal(7u, AppThemes.Usable(0xFF101010, 7));   // too dark
        Assert.Equal(7u, AppThemes.Usable(0xFF808080, 7));   // grey
        Assert.Equal(0xFF2AABEEu, AppThemes.Usable(0x802AABEE, 7));
    }
}

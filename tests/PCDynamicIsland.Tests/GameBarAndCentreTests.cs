using System;
using System.Collections.Generic;
using System.Linq;
using PCDynamicIsland.Core;
using Xunit;

namespace PCDynamicIsland.Tests;

public class GameBarTests
{
    [Fact]
    public void ShowsOverFullscreenGamesOnly()
    {
        Assert.True(GameBarLogic.ShouldShow(true, true, false, "VALORANT-Win64-Shipping"));
        Assert.True(GameBarLogic.ShouldShow(true, false, true, "VALORANT-Win64-Shipping"));   // a known game in exclusive fullscreen
        Assert.True(GameBarLogic.ShouldShow(true, true, false, "SomeNewGame"));               // any borderless app that isn't a known non-game
        Assert.False(GameBarLogic.ShouldShow(true, false, true, "SomeNewGame"));              // exclusive elsewhere doesn't make this app a game
        Assert.False(GameBarLogic.ShouldShow(true, true, false, "chrome"));
        Assert.False(GameBarLogic.ShouldShow(true, true, true, "claude"));                    // a game in the background: no bar over Claude
        Assert.False(GameBarLogic.ShouldShow(true, true, true, "Riot Client"));
        Assert.False(GameBarLogic.ShouldShow(true, true, true, "Malwarebytes"));
        Assert.False(GameBarLogic.ShouldShow(true, true, false, "vlc"));
        Assert.False(GameBarLogic.ShouldShow(true, false, false, "cs2"));                     // windowed: no bar
        Assert.False(GameBarLogic.ShouldShow(false, true, false, "cs2"));                     // setting off
        Assert.False(GameBarLogic.ShouldShow(true, true, false, ""));
        Assert.Contains("Windowed Fullscreen", GameBarLogic.ExclusiveTip("VALORANT").Subtitle);
    }

    [Fact]
    public void FpsCountsTheLastSecondBeforeTheNewestFrame()
    {
        const long f = 10_000_000;
        var stamps = Enumerable.Range(0, 300).Select(i => i * f / 144).ToList();   // ~2 s at 144 fps
        long newest = stamps[^1];
        int fps = GameBarLogic.FpsFrom(stamps, newest + f / 2, f)!.Value;
        Assert.InRange(fps, 143, 145);
        // delivered late (half a second after the newest frame): same number
        Assert.Equal(fps, GameBarLogic.FpsFrom(stamps, newest + f / 2 + f / 4, f));
        // nothing drawn for over two seconds: no number
        Assert.Null(GameBarLogic.FpsFrom(stamps, newest + 3 * f, f));
        Assert.Null(GameBarLogic.FpsFrom(new List<long>(), 0, f));
    }

    [Fact]
    public void FrontProcessWinsElseTheBusiestOne()
    {
        var by = new Dictionary<int, int> { [10] = 60, [20] = 240 };
        Assert.Equal(10, GameBarLogic.PickProcess(by, 10));
        Assert.Equal(20, GameBarLogic.PickProcess(by, 99));
        Assert.Null(GameBarLogic.PickProcess(new Dictionary<int, int>(), 1));
    }

    [Fact]
    public void ColoursFollowTheNumbers()
    {
        Assert.Equal(GameBarLogic.Value, GameBarLogic.FpsColor(144));
        Assert.Equal(GameBarLogic.Warn, GameBarLogic.FpsColor(45));
        Assert.Equal(GameBarLogic.Bad, GameBarLogic.FpsColor(20));
        Assert.Equal(GameBarLogic.Bad, GameBarLogic.TempColor(86, gpu: true));
        Assert.Equal(GameBarLogic.Warn, GameBarLogic.TempColor(86, gpu: false));
        Assert.Equal(GameBarLogic.Value, GameBarLogic.TempColor(70, gpu: false));
        Assert.Equal(GameBarLogic.Bad, GameBarLogic.PingColor(150));
    }

    [Fact]
    public void BarSitsInItsCorner()
    {
        Assert.Equal((1910 - 300, 10), GameBarLogic.Place(GameBarCorner.TopRight, 0, 0, 1920, 1080, 300, 28, 10));
        Assert.Equal((10, 10), GameBarLogic.Place(GameBarCorner.TopLeft, 0, 0, 1920, 1080, 300, 28, 10));
        Assert.Equal((810, 10), GameBarLogic.Place(GameBarCorner.TopCenter, 0, 0, 1920, 1080, 300, 28, 10));
        Assert.Equal((1930, 1080 - 10 - 28), GameBarLogic.Place(GameBarCorner.BottomLeft, 1920, 0, 3840, 1080, 300, 28, 10));
    }

    [Fact]
    public void SpeakersAreShortened()
    {
        Assert.Equal("", GameBarLogic.SpeakersText(new List<string>()));
        Assert.Equal("Omar, Ali", GameBarLogic.SpeakersText(new List<string> { "Omar", "Ali" }));
        Assert.Equal("Omar, Ali +2", GameBarLogic.SpeakersText(new List<string> { "Omar", "Ali", "Sara", "Mona" }));
        Assert.Equal("Abcdefghijk…", GameBarLogic.SpeakersText(new List<string> { "Abcdefghijklmnop" }));
    }

    [Fact]
    public void FootballMomentsBecomeFlashes()
    {
        var m = TestMatch() with { HomeScore = 2, AwayScore = 1 };
        var goal = GameBarLogic.Football(new MatchChange(m, "goal", new GoalInfo("Mohamed Salah", "67'", true, false, false)))!;
        Assert.Equal("GOAL · LIV 2–1 ARS · Salah 67'", goal.Text);
        Assert.Equal(m.HomeArgb | 0xFF000000, goal.Argb);
        Assert.StartsWith("Goal disallowed", GameBarLogic.Football(new MatchChange(m, "var"))!.Text);
        Assert.Null(GameBarLogic.Football(new MatchChange(m, "yellow")));
    }

    internal static FootballMatch TestMatch() => new("1", "eng.1", "Liverpool", "LIV", 0xFFC8102E, 0, "Arsenal", "ARS", 0xFFEF0107, 0,
        "in", "STATUS_IN_PROGRESS", "70'", "", DateTime.UtcNow.AddHours(-1), Array.Empty<GoalInfo>(), Array.Empty<CardInfo>(), "364", "359");
}

public class MatchCentreTests
{
    private const string Json = """
    {
      "header": { "competitions": [ { "competitors": [
        { "homeAway": "home", "team": { "displayName": "Liverpool", "abbreviation": "LIV" } },
        { "homeAway": "away", "team": { "displayName": "Arsenal FC", "abbreviation": "ARS" } } ] } ] },
      "commentary": [
        { "time": { "displayValue": "" }, "text": "Lineups are announced." },
        { "time": { "displayValue": "1'" }, "play": { "type": { "type": "kickoff" } }, "text": "First Half begins." },
        { "time": { "displayValue": "55'" }, "play": { "type": { "type": "foul" }, "team": { "displayName": "Arsenal FC" } }, "text": "Foul" },
        { "time": { "displayValue": "61'" }, "play": { "type": { "type": "shot-off-target" }, "team": { "displayName": "Arsenal FC" },
          "participants": [ { "athlete": { "displayName": "Bukayo Saka" } } ] }, "text": "Attempt missed." },
        { "time": { "displayValue": "64'" }, "play": { "type": { "type": "corner-awarded" }, "team": { "displayName": "Liverpool" } }, "text": "Corner, Liverpool." },
        { "time": { "displayValue": "66'" }, "play": { "type": { "type": "shot-on-target" }, "team": { "displayName": "Liverpool" },
          "participants": [ { "athlete": { "displayName": "Mohamed Salah" } } ] }, "text": "Attempt saved." },
        { "time": { "displayValue": "67'" }, "play": { "type": { "type": "goal" }, "team": { "displayName": "Liverpool" },
          "participants": [ { "athlete": { "displayName": "Mohamed Salah" } }, { "athlete": { "displayName": "Virgil van Dijk" } } ] }, "text": "Goal!" },
        { "time": { "displayValue": "69'" }, "play": { "type": { "type": "substitution" }, "team": { "displayName": "Arsenal FC" },
          "participants": [ { "athlete": { "displayName": "Gabriel Martinelli" } }, { "athlete": { "displayName": "Leandro Trossard" } } ] }, "text": "Substitution" }
      ]
    }
    """;

    private static readonly FootballMatch M = GameBarTests.TestMatch();

    [Fact]
    public void CommentaryBecomesShortLinesOnTheRightSide()
    {
        var plays = MatchCentre.ParseCommentary(Json, M);
        Assert.DoesNotContain(plays, p => p.Line.StartsWith("Foul"));            // fouls are left out
        var latest = MatchCentre.Latest(plays, 8);
        Assert.Equal("Sub · Martinelli on for Trossard", latest[0].Line);
        Assert.False(latest[0].Home);                                              // "Arsenal FC" from the header, though the scoreboard says "Arsenal"
        Assert.Equal("Goal · Salah (assist van Dijk)", latest[1].Line);
        Assert.True(latest[1].Home);
        Assert.Equal("Shot wide · Saka", latest[^1].Line);
        Assert.DoesNotContain(latest, p => p.Kind == PlayKind.Whistle);
        Assert.Empty(MatchCentre.ParseCommentary("{}", M));
        Assert.Empty(MatchCentre.ParseCommentary("not json", M));
    }

    [Fact]
    public void PressureLeansToTheSideShootingLately()
    {
        var plays = MatchCentre.ParseCommentary(Json, M);
        double p = MatchCentre.Pressure(plays, 70)!.Value;
        Assert.True(p > 0.62, $"home share {p}");
        Assert.Equal("LIV pushing", MatchCentre.PressureLabel(p, M));
        Assert.Null(MatchCentre.Pressure(plays, 120));                             // nothing in the last ten minutes
        Assert.Equal("Even", MatchCentre.PressureLabel(0.5, M));
    }

    [Fact]
    public void StarIsTheMostInvolvedPlayer()
    {
        var star = MatchCentre.Star(MatchCentre.ParseCommentary(Json, M))!;
        Assert.Equal("Mohamed Salah", star.Name);
        Assert.True(star.Home);
        Assert.StartsWith("1 goal", star.Line);
        Assert.Null(MatchCentre.Star(new List<PlayEvent>()));
    }

    [Fact]
    public void HighlightsSearchNamesBothTeams()
    {
        string u = MatchCentre.HighlightsUrl(M);
        Assert.StartsWith("https://www.youtube.com/results?search_query=", u);
        Assert.Contains("Liverpool%20vs%20Arsenal%20highlights", u);
    }

    [Fact]
    public void CentreCardGrowsWhenExpanded()
    {
        var plays = MatchCentre.ParseCommentary(Json, M);
        var card = MoreCards.MatchCentre(M, plays, null);
        Assert.Equal("centre:1", card.Key);
        Assert.True(card.Expandable);
        var (_, small) = MatchViewLayout.Size(card.Match!, false);
        var (_, big) = MatchViewLayout.Size(card.Match!, true);
        Assert.True(big > small);
        Assert.NotNull(card.Match!.Pressure);
    }

    [Fact]
    public void FullTimeCardGetsStarAndHighlights()
    {
        var ft = MoreCards.MatchUpdate(new MatchChange(M with { State = "post" }, "fulltime"));
        bool opened = false;
        var withSummary = MoreCards.WithSummary(ft, new StarPlayer("Mohamed Salah", true, "2 goals"), () => opened = true);
        Assert.Equal("Highlights", withSummary.Action1);
        withSummary.OnAction1!();
        Assert.True(opened);
        Assert.True(MatchViewLayout.Size(withSummary.Match!, false).H > MatchViewLayout.Size(ft.Match!, false).H);
        // not a full-time card: unchanged
        var goal = MoreCards.Goal(M, new GoalInfo("Salah", "1'", true, false, false));
        Assert.Same(goal, MoreCards.WithSummary(goal, null, () => { }));
    }

    [Fact]
    public void EveryCardKindHasAColourOrFallsBackToTheAccent()
    {
        Assert.NotEqual(0u, CardColors.For(IslandKind.Weather));
        Assert.NotEqual(CardColors.For(IslandKind.Weather), CardColors.For(IslandKind.Calendar));
        Assert.Equal(0u, CardColors.For(IslandKind.Track));
        Assert.Equal(0xFFFFFFFFu, CardColors.Light(0xFF000000, 1));
    }
}

public class UpdatePackTests
{
    private static string Release(string packName, string fullName) => $$"""
    { "tag_name": "v1.7.30", "html_url": "https://github.com/o/r/releases/tag/v1.7.30", "body": "notes", "assets": [
      { "name": "{{packName}}", "size": 1048576, "url": "https://api.github.com/repos/o/r/releases/assets/1",
        "browser_download_url": "https://github.com/o/r/releases/download/v1.7.30/{{packName}}", "digest": "sha256:{{new string('a', 64)}}" },
      { "name": "{{fullName}}", "size": 73910744, "url": "https://api.github.com/repos/o/r/releases/assets/2",
        "browser_download_url": "https://github.com/o/r/releases/download/v1.7.30/{{fullName}}", "digest": "sha256:{{new string('b', 64)}}" } ] }
    """;

    [Fact]
    public void SmallPackageIsUsedOnlyForTheMatchingRuntime()
    {
        string fp = UpdateLogic.RuntimeFingerprint("8.0.34", "8.0.34", "10.0.19041.55", "2.2.0.48161");
        Assert.Equal("4c2096572f", fp);                      // the same value the release workflow computes
        var r = UpdateLogic.ParseLatest(Release($"PCDynamicIsland-update-win-x64-v1.7.30-b{fp}.zip", "PCDynamicIsland-full-x64-v1.7.30.zip"), false)!;
        Assert.Equal("PCDynamicIsland-full-x64-v1.7.30.zip", r.ZipName);   // the full ZIP is never the small package
        Assert.Equal(73910744, r.ZipSize);
        var pack = UpdateLogic.PackFor(r, fp)!;
        Assert.Equal(new string('a', 64), pack.Sha256);
        Assert.Null(UpdateLogic.PackFor(r, "0000000000"));   // a different runtime: the full ZIP
        Assert.Null(UpdateLogic.PackFor(r, null));           // not a self-contained install
    }

    [Fact]
    public void ReleasesWithoutPackagesStillWork()
    {
        var r = UpdateLogic.ParseLatest(Release("notes.zip.txt", "PCDynamicIsland-win-x64-v1.7.30.zip"), false)!;
        Assert.Equal("PCDynamicIsland-win-x64-v1.7.30.zip", r.ZipName);
        Assert.Null(UpdateLogic.PackFor(r, "4c2096572f"));
    }
}

public class OccasionAndLookTests
{
    [Fact]
    public void OccasionsFollowTheCalendar()
    {
        var cal = new System.Globalization.UmAlQuraCalendar();
        DateTime Hijri(int y, int m, int d) => cal.ToDateTime(y, m, d, 20, 0, 0, 0);
        Assert.Equal(Occasion.Ramadan, Occasions.For(Hijri(1448, 9, 10), false));
        Assert.Equal(Occasion.EidFitr, Occasions.For(Hijri(1448, 10, 1), false));
        Assert.Equal(Occasion.EidAdha, Occasions.For(Hijri(1448, 12, 10), false));
        Assert.Equal(Occasion.NewYear, Occasions.For(new DateTime(2026, 12, 31, 21, 0, 0), true));
        Assert.Equal(Occasion.ChampionsNight, Occasions.For(new DateTime(2026, 12, 8, 21, 0, 0), true));
        Assert.Equal(Occasion.Winter, Occasions.For(new DateTime(2026, 12, 8, 10, 0, 0), true));   // a morning: no match night yet
        Assert.Equal(Occasion.None, Occasions.For(new DateTime(2026, 6, 15, 10, 0, 0), false));
        Assert.NotNull(Occasions.Greeting(Occasion.Ramadan));
        Assert.Null(Occasions.Greeting(Occasion.Winter));
        Assert.Equal("Winter:2026-12-05", Occasions.DayKey(Occasion.Winter, new DateTime(2026, 12, 5, 23, 0, 0)));
    }

    [Fact]
    public void CardsAreSmallerByDefault()
    {
        Assert.Equal(0, new AppSettings().CardSize);
        Assert.True(PCDynamicIsland.Views.IslandWindow.CardScaleFor(0) < 1);
        Assert.Equal(1.0, PCDynamicIsland.Views.IslandWindow.CardScaleFor(1));
        Assert.True(PCDynamicIsland.Views.IslandWindow.CardScaleFor(2) > 1);
    }

    [Fact]
    public void WallpaperColourComesAfterTheAlbumAndBeforeTheTheme()
    {
        var s = new AppSettings { DynamicThemes = true, WallpaperColors = true, ThemeName = "Mint" };
        var album = System.Windows.Media.Color.FromRgb(1, 2, 3); var wall = System.Windows.Media.Color.FromRgb(4, 5, 6);
        Assert.Equal(album, PCDynamicIsland.Modules.ThemeService.Resolve(s, album, wall));
        Assert.Equal(wall, PCDynamicIsland.Modules.ThemeService.Resolve(s, null, wall));
        s.WallpaperColors = false;
        Assert.Equal(PCDynamicIsland.Modules.ThemeService.Themes["Mint"], PCDynamicIsland.Modules.ThemeService.Resolve(s, null, wall));
    }
}

public class SkyDownloadsSpotifyTests
{
    [Fact]
    public void SkyIsClassifiedFromRainCodesAndDust()
    {
        Assert.Equal(Sky.Rain, WeatherWatch.Classify(61, 0, 20, 10));
        Assert.Equal(Sky.Rain, WeatherWatch.Classify(3, 0.4, 20, 10));
        Assert.Equal(Sky.Storm, WeatherWatch.Classify(95, 2, 20, 10));
        Assert.Equal(Sky.Dust, WeatherWatch.Classify(0, 0, 650, 20));
        Assert.Equal(Sky.Dust, WeatherWatch.Classify(0, 0, 180, 55));      // dusty and windy
        Assert.Equal(Sky.Clear, WeatherWatch.Classify(0, 0, 180, 15));     // dusty but calm
        Assert.Equal(Sky.Clear, WeatherWatch.Classify(2, 0, null, null));
    }

    [Fact]
    public void RainComingIsFoundInTheQuarterHours()
    {
        var now = new DateTime(2026, 12, 6, 14, 0, 0);
        string json = """
        { "current": { "precipitation": 0.0, "weather_code": 3, "wind_gusts_10m": 22.0 },
          "minutely_15": { "time": ["2026-12-06T14:00","2026-12-06T14:15","2026-12-06T14:30","2026-12-06T14:45"], "precipitation": [0.0, 0.1, 0.6, 1.2] } }
        """;
        var f = WeatherWatch.ParseForecast(json, now);
        Assert.Equal(30, f.RainIn);
        Assert.Equal(3, f.Code);
        var before = new SkyNow(Sky.Clear, 0, null, 20, 22, 3, "El Fayoum", DateTime.UtcNow);
        var now1 = before with { RainInMinutes = 30 };
        Assert.Equal("rainsoon", WeatherWatch.Alert(before, now1)!.Value.Key);
        Assert.Null(WeatherWatch.Alert(now1, now1 with { RainInMinutes = 15 }));                 // said once
        var raining = now1 with { State = Sky.Rain, RainInMinutes = 0 };
        Assert.Null(WeatherWatch.Alert(now1, raining));                                           // it was announced: no second card
        Assert.Equal("rainstop", WeatherWatch.Alert(raining, before)!.Value.Key);
        Assert.Equal("dust", WeatherWatch.Alert(before, before with { State = Sky.Dust, Dust = 700 })!.Value.Key);
        Assert.Equal(21.0, WeatherWatch.ParseDust("""{ "current": { "dust": 21.0 } }"""));
    }

    [Fact]
    public void BrowserDownloadsAreReadFromTheirTemporaryFiles()
    {
        Assert.True(LiveDownloads.IsTemp(@"C:\x\setup.zip.crdownload"));
        Assert.True(LiveDownloads.IsTemp(@"C:\x\movie.mkv.part"));
        Assert.False(LiveDownloads.IsTemp(@"C:\x\setup.zip"));
        Assert.Equal("setup.zip", LiveDownloads.FinalName(@"C:\x\setup.zip.crdownload"));
        Assert.Equal("", LiveDownloads.FinalName(@"C:\x\Unconfirmed 123456.crdownload"));
        Assert.Equal("45.0 MB", LiveDownloads.Size(45L << 20));
        var one = new List<DownloadItem> { new(@"C:\x\a.zip.crdownload", "a.zip", 45L << 20, 2.1 * (1 << 20), DateTime.UtcNow) };
        Assert.StartsWith("a.zip · 45.0 MB · ", LiveDownloads.Chip(one));
        Assert.StartsWith("2 downloads", LiveDownloads.Chip(new List<DownloadItem> { one[0], one[0] with { Name = "b" } }));
    }

    [Fact]
    public void SpotifyAnswersAreRead()
    {
        var next = PCDynamicIsland.Modules.SpotifyQueue.ParseNext("""{ "currently_playing": {}, "queue": [ { "name": "Blinding Lights", "artists": [ { "name": "The Weeknd" } ] } ] }""")!;
        Assert.Equal(("Blinding Lights", "The Weeknd"), next);
        Assert.Null(PCDynamicIsland.Modules.SpotifyQueue.ParseNext("""{ "queue": [] }"""));
        var (code, state, err) = PCDynamicIsland.Modules.SpotifyQueue.ParseCallback("GET /callback?code=AQB%2Bx&state=s1 HTTP/1.1");
        Assert.Equal(("AQB+x", "s1", ""), (code, state, err));
        Assert.Equal("access_denied", PCDynamicIsland.Modules.SpotifyQueue.ParseCallback("GET /callback?error=access_denied&state=s1 HTTP/1.1").Error);
        Assert.Equal(("a", "r", 3600), PCDynamicIsland.Modules.SpotifyQueue.ParseToken("""{ "access_token": "a", "refresh_token": "r", "expires_in": 3600 }"""));
        Assert.DoesNotContain('=', PCDynamicIsland.Modules.SpotifyQueue.Base64Url(new byte[] { 1, 2, 3, 4 }));
    }
}

public class LayoutCodesBigEpicTempTests
{
    [Fact]
    public void WrongLayoutTextComesBackRight()
    {
        Assert.Equal(("السلام عليكم", true), LayoutFix.Convert("hgsghl ugd;l"));
        Assert.Equal(("hello", false), LayoutFix.Convert("اثممخ"));
        Assert.Equal("about", LayoutFix.Convert("شلاخعف").Text);          // the lam-alef key is "b"
        Assert.Equal("0123456789", LayoutFix.Convert("٠١٢٣٤٥٦٧٨٩").Text);  // Arabic digits only
        Assert.Equal("call 0100", LayoutFix.Convert("ؤشمم ٠١٠٠").Text);
        Assert.Equal("123", LayoutFix.Convert("123").Text);                // nothing to change
    }

    [Fact]
    public void CodesAreFoundNextToTheirWord()
    {
        Assert.Equal("482913", OtpCodes.Find("WhatsApp", "Your WhatsApp code: 482-913. Don't share it."));
        Assert.Equal("123456", OtpCodes.Find("Google", "G-123456 is your Google verification code."));
        Assert.Equal("482913", OtpCodes.Find("Vodafone", "رمز التحقق الخاص بك هو ٤٨٢٩١٣"));
        Assert.Equal("7731", OtpCodes.Find("Bank", "Your one-time PIN is 7731. Valid for 2025 sessions"));
        Assert.Null(OtpCodes.Find("Ahmed", "Meet me at 2030 near the station"));            // no code word
        Assert.Null(OtpCodes.Find("Shop", "Your order code arrives tomorrow"));              // no number
        Assert.Null(OtpCodes.Find("Ahmed", "my number is 01012345678, code it later"));     // an 11-digit phone isn't a code
    }

    private static FootballMatch M(string home, string away, string league = "esp.1", string hid = "1", string aid = "2") =>
        new("9", league, home, "H", 0xFF000000, 0, away, "A", 0xFF000000, 0, "pre", "STATUS_SCHEDULED", "", "", DateTime.UtcNow.AddHours(3),
            Array.Empty<GoalInfo>(), Array.Empty<CardInfo>(), hid, aid);

    [Fact]
    public void BigMatchesAreRecognised()
    {
        Assert.Equal("El Clásico", BigMatches.Why(M("Barcelona", "Real Madrid")));
        Assert.Equal("Manchester derby", BigMatches.Why(M("Man United", "Man City", "eng.1")));
        Assert.Equal("Milan derby", BigMatches.Why(M("Inter Milan", "AC Milan", "ita.1")));
        Assert.Equal("Cairo derby", BigMatches.Why(M("Al Ahly", "Zamalek", "caf.champions")));
        Assert.Equal("Egypt", BigMatches.Why(M("Egypt", "Ghana", "caf.nations")));
        Assert.Equal("Big clash", BigMatches.Why(M("Liverpool", "Man City", "eng.1")));
        Assert.Null(BigMatches.Why(M("Getafe", "Alaves")));
        Assert.Equal("", BigMatches.Club("Inter Miami"));
        var table = new List<TableRow> { new(1, "A", "a", 10, 25, 9, "5"), new(2, "B", "b", 10, 24, 8, "6"), new(3, "C", "c", 10, 20, 4, "7"), new(4, "D", "d", 10, 19, 3, "8"), new(5, "E", "e", 10, 15, 1, "9") };
        Assert.Equal("Top-4 clash · 2nd v 3rd", BigMatches.Why(M("Girona", "Villarreal", "esp.1", "7", "6"), table));
    }

    [Fact]
    public void EpicFeedGivesFreeNowAndNext()
    {
        string json = """
        { "data": { "Catalog": { "searchStore": { "elements": [
          { "title": "Strange Antiquities", "offerMappings": [ { "pageSlug": "strange-antiquities-e37660" } ],
            "promotions": { "promotionalOffers": [ { "promotionalOffers": [ { "startDate": "2026-12-03T16:00:00.000Z", "endDate": "2026-12-10T16:00:00.000Z", "discountSetting": { "discountPercentage": 0 } } ] } ], "upcomingPromotionalOffers": [] } },
          { "title": "TerraScape", "promotions": { "promotionalOffers": [ { "promotionalOffers": [ { "startDate": "2026-11-21T16:00:00.000Z", "endDate": "2026-12-21T16:00:00.000Z", "discountSetting": { "discountPercentage": 70 } } ] } ] } },
          { "title": "Ghostrunner 2", "productSlug": "ghostrunner-2", "promotions": { "promotionalOffers": [], "upcomingPromotionalOffers": [ { "promotionalOffers": [ { "startDate": "2026-12-10T16:00:00.000Z", "endDate": "2026-12-17T16:00:00.000Z", "discountSetting": { "discountPercentage": 0 } } ] } ] } }
        ] } } } }
        """;
        var (now, next) = EpicFree.Parse(json, new DateTime(2026, 12, 6, 12, 0, 0, DateTimeKind.Utc));
        Assert.Equal("Strange Antiquities", Assert.Single(now).Title);
        Assert.Equal("https://store.epicgames.com/en-US/p/strange-antiquities-e37660", now[0].Url);
        Assert.Equal("Ghostrunner 2", Assert.Single(next).Title);
        var card = EpicFree.Card(now, next);
        Assert.Equal("Free on Epic: Strange Antiquities", card.Title);
        Assert.Contains("Ghostrunner 2", card.Body);
        Assert.Equal("Strange Antiquities", EpicFree.Key(now));
    }

    [Fact]
    public void HeatAndColdAlertsFollowTheHour()
    {
        var morning = new DateTime(2026, 7, 6, 9, 0, 0); var evening = new DateTime(2026, 12, 6, 19, 0, 0);
        Assert.Equal("heat-today", WeatherWatch.TempAlert(morning, 44, 43, 28, "El Fayoum")!.Value.Key);
        Assert.Equal("heat-tomorrow", WeatherWatch.TempAlert(new DateTime(2026, 7, 6, 18, 0, 0), 38, 42, 27, "x")!.Value.Key);
        Assert.Equal("cold-night", WeatherWatch.TempAlert(evening, 19, 20, 6, "x")!.Value.Key);
        Assert.Null(WeatherWatch.TempAlert(evening, 22, 23, 12, "x"));
        var d = WeatherWatch.ParseDaily("""{ "daily": { "time": ["2026-12-06","2026-12-07"], "temperature_2m_max": [21.4, 19.0], "temperature_2m_min": [9.0, 6.2] } }""");
        Assert.Equal((21.4, 9.0, 19.0, 6.2), (d.TodayMax, d.TodayMin, d.TomorrowMax, d.TomorrowMin));
    }
}

public class BuildUpShootoutRainTests
{
    private static FootballMatch Wc() => new("633850", "fifa.world", "Argentina", "ARG", 0xFF75AADB, 3, "France", "FRA", 0xFF21304D, 3,
        "post", "STATUS_FINAL_PEN", "120'", "FT-Pens", DateTime.UtcNow, Array.Empty<GoalInfo>(), Array.Empty<CardInfo>(), "202", "478", HomePens: 4, AwayPens: 2);

    [Fact]
    public void TheLineOnTopStaysVisibleForDarkTeamColours()
    {
        static double Lum(uint c) => (0.2126 * ((c >> 16) & 0xFF) + 0.7152 * ((c >> 8) & 0xFF) + 0.0722 * (c & 0xFF)) / 255;
        Assert.True(Lum(CardColors.Line(0xFF000000)) > 0.45);        // black (Juventus) becomes a clear grey
        Assert.True(Lum(CardColors.Line(0xFF21304D)) > 0.3);         // France's navy gets lighter
        Assert.Equal(0xFF75AADBu, CardColors.Line(0xFF75AADB));      // Argentina's sky blue stays as it is
        Assert.Equal(0xFF75AADBu, CardColors.Line(0x0075AADB));      // a colour given without alpha comes back opaque
    }

    [Fact]
    public void ShootoutComesKickByKickFromTheRealFinal()
    {
        string json = System.IO.File.ReadAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "wcfinal-shootout.json"));
        var kicks = MatchCentre.ParseShootout(json, Wc());
        Assert.Equal(8, kicks.Count);
        Assert.False(kicks[0].Home);                          // Mbappé took the first one, for France (away)
        Assert.True(kicks[0].Scored);
        Assert.False(kicks[2].Scored);                         // Coman's was saved
        Assert.Equal(4, kicks.Count(k => k.Home && k.Scored));
        Assert.Equal(2, kicks.Count(k => !k.Home && k.Scored));
        // the shootout is not part of the match's commentary lines
        Assert.DoesNotContain(MatchCentre.ParseCommentary(json, Wc()), p => p.Clock == "120'" && p.Kind == PlayKind.Goal);
        var card = MoreCards.Shootout(Wc(), kicks);
        Assert.Equal("pens:633850", card.Key);
        Assert.Equal("Argentina win 4–2 on penalties", card.Subtitle);
        Assert.True(Wc().Shootout);
        Assert.Equal(5, MatchViewLayout.KickSlots(kicks));
    }

    [Fact]
    public void ShootoutKicksAreNotGoals()
    {
        string sb = """
        { "events": [ { "id": "1", "date": "2026-12-06T20:00Z", "status": { "type": { "state": "in", "name": "STATUS_SHOOTOUT", "shortDetail": "Pens" }, "displayClock": "120'" },
          "competitions": [ { "competitors": [
            { "homeAway": "home", "score": "1", "shootoutScore": 2.0, "team": { "id": "86", "shortDisplayName": "Real Madrid", "abbreviation": "RMA" } },
            { "homeAway": "away", "score": "1", "shootoutScore": 1.0, "team": { "id": "83", "shortDisplayName": "Barcelona", "abbreviation": "BAR" } } ],
            "details": [ { "type": { "text": "Goal" }, "scoringPlay": true, "clock": { "displayValue": "30'" }, "team": { "id": "86" }, "athletesInvolved": [ { "displayName": "Mbappé" } ] },
                         { "type": { "text": "Goal" }, "scoringPlay": true, "clock": { "displayValue": "70'" }, "team": { "id": "83" }, "athletesInvolved": [ { "displayName": "Yamal" } ] },
                         { "type": { "text": "Penalty - Scored" }, "scoringPlay": true, "shootout": true, "penaltyKick": true, "clock": { "displayValue": "120'" }, "team": { "id": "86" } },
                         { "type": { "text": "Penalty - Scored" }, "scoringPlay": true, "shootout": true, "penaltyKick": true, "clock": { "displayValue": "120'" }, "team": { "id": "83" } } ] } ] } ] }
        """;
        var m = Assert.Single(Football.ParseScoreboard(sb, "esp.1"));
        Assert.Equal(2, m.Goals.Count);                       // the two real goals only
        Assert.Equal((2, 1), (m.HomePens, m.AwayPens));
        var before = m with { HomePens = -1, AwayPens = -1, StatusName = "STATUS_IN_PROGRESS" };
        var changes = Football.Diff(before, m);
        Assert.Contains(changes, c => c.Kind == "shootout");
        Assert.DoesNotContain(changes, c => c.Kind == "goal");
    }

    [Fact]
    public void BuildUpIsTheGoalAndTheMomentsBefore()
    {
        var m = GameBarTests.TestMatch();
        var plays = new List<PlayEvent>
        {
            new(50, "50'", PlayKind.Corner, false, "", "", "Corner · ARS"),
            new(64, "64'", PlayKind.Corner, true, "", "", "Corner · LIV"),
            new(65, "65'", PlayKind.ShotBlocked, true, "Mohamed Salah", "", "Shot blocked · Salah"),
            new(66, "66'", PlayKind.Sub, false, "A", "B", "Sub · A on for B"),
            new(67, "67'", PlayKind.Goal, true, "Cody Gakpo", "Mohamed Salah", "Goal · Gakpo (assist Salah)"),
        };
        var bu = MatchCentre.BuildUp(plays, new GoalInfo("Cody Gakpo", "67'", true, false, false));
        Assert.Equal(new[] { "Corner · LIV", "Shot blocked · Salah", "Goal · Gakpo (assist Salah)" }, bu.Select(p => p.Line));
        Assert.Empty(MatchCentre.BuildUp(plays, new GoalInfo("", "80'", false, false, false)));   // not in the commentary yet
        var card = MoreCards.Goal(m, new GoalInfo("Cody Gakpo", "67'", true, false, false));
        Assert.True(MatchViewLayout.Size(card.Match! with { Plays = bu }, false).H > MatchViewLayout.Size(card.Match!, false).H);
    }

    [Fact]
    public void RainMapGridAndVerdict()
    {
        var (lats, lons) = RainMaps.Grid(29.3, 30.84);
        Assert.Equal(RainMap.Cols * RainMap.Rows, lats.Split(',').Length);
        Assert.Equal(lats.Split(',').Length, lons.Split(',').Length);
        Assert.NotEmpty(RainMaps.TilesFor(29.3, 30.84));
        // Fayoum sits in tile (74, 53) at zoom 7; NASA's address takes the row before the column
        Assert.Contains((74, 53), RainMaps.TilesFor(29.3, 30.84));
        Assert.EndsWith("/GoogleMapsCompatible_Level8/7/53/74.jpg", RainMaps.TileUrl(74, 53));
        Assert.StartsWith("https://gibs.earthdata.nasa.gov/", RainMaps.TileUrl(74, 53));
        var demo = RainMaps.Demo(29.3, 30.84, "El Fayoum", Array.Empty<(int, int, byte[])>());
        Assert.Equal(8, demo.Frames);
        Assert.StartsWith("Rain is coming your way", RainMaps.Verdict(demo));
        var dry = demo with { Values = new float[demo.Values.Length] };
        Assert.Equal("No rain around you in the next two hours", RainMaps.Verdict(dry));
        Assert.Equal(0u, RainMaps.Color(0));
        Assert.NotEqual(RainMaps.Color(0.5), RainMaps.Color(8));
        // Open-Meteo's answer: one entry per grid point
        string one = """{ "minutely_15": { "time": ["2026-12-06T14:00","2026-12-06T14:15"], "precipitation": [0.0, 0.4] } }""";
        string json = "[" + string.Join(",", Enumerable.Repeat(one, RainMap.Cols * RainMap.Rows)) + "]";
        var map = RainMaps.Parse(json, 29.3, 30.84, "El Fayoum", Array.Empty<(int, int, byte[])>())!;
        Assert.Equal(2, map.Frames);
        Assert.Equal(0.4f, map.At(1, 4, 3), 3);
        Assert.Null(RainMaps.Parse("[]", 29.3, 30.84, "x", Array.Empty<(int, int, byte[])>()));
    }
}

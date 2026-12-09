using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using PCDynamicIsland.Core;
using Xunit;

namespace PCDynamicIsland.Tests;

public class CursorAndSleepTests
{
    [Fact]
    public void TheMouseIsHeldOnlyForAFullscreenGameWithASecondScreen()
    {
        Assert.True(CursorGuard.Wanted(true, 2, true, true, false));
        Assert.False(CursorGuard.Wanted(true, 1, true, true, false));
        Assert.False(CursorGuard.Wanted(true, 2, true, false, false));      // windowed game
        Assert.False(CursorGuard.Wanted(true, 2, false, true, false));      // a film
        Assert.False(CursorGuard.Wanted(true, 2, true, true, true));        // let go with the hotkey
    }

    [Fact]
    public void AGameHoldingTheMouseTighterIsLeftAlone()
    {
        var screen = new PixelBox(0, 0, 1920, 1080);
        Assert.True(CursorGuard.Leaks(new PixelBox(0, 0, 3360, 1080), screen));
        Assert.False(CursorGuard.Leaks(screen, screen));
        Assert.False(CursorGuard.Leaks(new PixelBox(500, 500, 600, 600), screen));
    }

    [Fact]
    public void TheScreenSleepsAfterAWhileAndWakesAtOnce()
    {
        var t = new DateTime(2026, 12, 9, 20, 0, 0);
        var s = new ScreenSleeper(t);
        var after = TimeSpan.FromMinutes(5);
        Assert.False(s.Tick(t.AddMinutes(4), false, after));
        Assert.True(s.Tick(t.AddMinutes(5), false, after));
        Assert.True(s.Asleep);
        Assert.False(s.Tick(t.AddMinutes(9), false, after));
        Assert.True(s.Tick(t.AddMinutes(10), true, after));
        Assert.False(s.Asleep);
        Assert.False(s.Tick(t.AddMinutes(14), false, after));
    }

    [Fact]
    public void AClockDigitIsNotMovementButAFilmIs()
    {
        var a = new byte[64 * 36];
        var b = (byte[])a.Clone();
        for (int i = 0; i < 4; i++) b[i] = 200;
        Assert.False(ScreenSleeper.Moved(a, b));
        for (int i = 0; i < 120; i++) b[i] = 200;
        Assert.True(ScreenSleeper.Moved(a, b));
        Assert.False(ScreenSleeper.Moved(null, b));
    }
}

public class LinkCheckTests
{
    [Theory]
    [InlineData("https://steamcomrnunity.com/gift")]
    [InlineData("https://steamcomrnunity-gift.com/login")]
    [InlineData("https://dlscord-nitro.net")]
    [InlineData("https://dlscord.com/nitro")]
    [InlineData("http://faceb00k.com/login")]
    [InlineData("https://paypa1.com")]
    [InlineData("https://paypal.com.verify-account.xyz/signin")]
    [InlineData("https://google.com@evil-site.example/")]
    [InlineData("https://discord-nitro-free.com")]
    [InlineData("https://steamgift.ru/claim")]
    [InlineData("https://freerobux.top")]
    [InlineData("https://xn--80ak6aa92e.com")]
    public void ImitationsAreCalledFake(string url) => Assert.Equal(LinkRisk.Fake, LinkCheck.Check(url)!.Risk);

    [Theory]
    [InlineData("https://www.google.com.eg/search?q=free+gift")]
    [InlineData("https://accounts.google.com/signin")]
    [InlineData("https://store.steampowered.com/app/730")]
    [InlineData("https://steamdb.info/app/730")]
    [InlineData("https://discord.gg/abc123")]
    [InlineData("https://youtu.be/dQw4w9WgXcQ")]
    [InlineData("https://github.com/bolda2/PCDynamicIsland/releases/download/v1/x.exe")]
    [InlineData("https://www.applebees.com/gift-cards")]
    [InlineData("https://cloud.com")]
    [InlineData("https://telegra.ph/some-page")]
    [InlineData("https://pineapple.com/free")]
    [InlineData("https://my.te.eg/login")]
    [InlineData("http://192.168.1.1/login")]
    public void RealSitesAreLeftAlone(string url) => Assert.Equal(LinkRisk.Fine, LinkCheck.Check(url)!.Risk);

    [Fact]
    public void ShortAndOddLinks()
    {
        Assert.Equal(LinkRisk.Short, LinkCheck.Check("https://bit.ly/3abc")!.Risk);
        Assert.Equal(LinkRisk.Odd, LinkCheck.Check("http://45.77.12.9/login")!.Risk);
        Assert.Equal(LinkRisk.Odd, LinkCheck.Check("https://files.example.org/setup.exe")!.Risk);
        Assert.Null(LinkCheck.Check("ftp://example.com"));
        Assert.Equal("verify-account.xyz", LinkCheck.Check("https://paypal.com.verify-account.xyz")!.Domain);
    }

    [Fact]
    public void TheFirstLinkIsFoundInAMessage()
    {
        Assert.Equal("https://bit.ly/x1", LinkCheck.FirstLink("شوف دا https://bit.ly/x1 يا معلم"));
        Assert.Equal("https://www.example.com/a", LinkCheck.FirstLink("go to www.example.com/a."));
        Assert.Null(LinkCheck.FirstLink("setup.exe and file.zip"));
    }
}

public class LinkAnatomyTests
{
    [Fact]
    public void TheAddressComesApartAndShowsWhatItImitates()
    {
        var v = LinkCheck.Check("https://steamcomrnunity-gift.com/login?x=1")!;
        Assert.Equal("https://", v.Scheme);
        Assert.Equal("", v.Before);
        Assert.Equal("steamcomrnunity-gift.com", v.Domain);
        Assert.Equal("/login?x=1", v.Rest);
        Assert.Equal("steamcommunity.com", v.Imitates);
        Assert.Equal(("steamcomrnunity", "steamcommunity"), (v.Copy, v.CopyOf));
        Assert.Contains("rn", v.Reasons[0]);
        var trick = LinkCheck.Check("https://paypal.com.verify-account.xyz")!;
        Assert.Equal("paypal.com.", trick.Before);
        Assert.Equal("paypal.com", trick.Imitates);
        Assert.Equal("google.com@", LinkCheck.Check("https://google.com@evil-site.example/")!.Before);
        Assert.Equal("accounts.", LinkCheck.Check("https://accounts.google.com/")!.Before);
        Assert.Equal("", LinkCheck.Check("https://accounts.google.com/")!.Imitates);
    }

    [Fact]
    public void WhereTwoSpellingsPart()
    {
        Assert.Equal((8, "rn", "m"), LinkCheck.Differ("steamcomrnunity", "steamcommunity"));
        Assert.Equal((5, "1", "l"), LinkCheck.Differ("paypa1", "paypal"));
        Assert.Equal((3, "", "c"), LinkCheck.Differ("dis" + "ord", "discord"));
        Assert.Equal((6, "l", ""), LinkCheck.Differ("paypall", "paypal"));
    }

    [Theory]
    [InlineData("example.com", "https://example.com")]
    [InlineData("steam-gift.ru/claim", "https://steam-gift.ru/claim")]
    [InlineData("  http://x.org/a  ", "http://x.org/a")]
    [InlineData("بص على www.google.com", "https://www.google.com")]
    [InlineData("مرحبا", null)]
    [InlineData("hello world", null)]
    [InlineData("12.5", null)]
    public void TheBoxTakesWhatPeoplePaste(string typed, string? url) => Assert.Equal(url, LinkCheck.Typed(typed));

    [Fact]
    public void CloudflaresAnswerIsRead()
    {
        const string blocked = """{"Status":0,"Answer":[{"name":"phishing.testcategory.com","type":1,"TTL":60,"data":"0.0.0.0"}],"Comment":["EDE(16): Censored"]}""";
        Assert.Equal(CloudSays.Blocked, CloudflareDns.Read(blocked));
        Assert.Equal(CloudSays.NotListed, CloudflareDns.Read("""{"Status":0,"Answer":[{"name":"example.com","type":1,"data":"104.20.23.154"}]}"""));
        Assert.Equal(CloudSays.NoSuchSite, CloudflareDns.Read("""{"Status":3}"""));
        Assert.Equal(CloudSays.Unknown, CloudflareDns.Read("<html>"));
    }

    [Fact]
    public void OnlyPublicNamesAreAskedAbout()
    {
        Assert.True(CloudflareDns.Askable("https://some-shop.example.org/x?token=secret", out var host));
        Assert.Equal("some-shop.example.org", host);                  // the name only, never the page
        Assert.DoesNotContain("secret", CloudflareDns.Query(host));
        foreach (var url in new[] { "http://192.168.1.1/", "http://router.local/", "http://nas/", "https://accounts.google.com/x", "ftp://x.org" })
            Assert.False(CloudflareDns.Askable(url, out _), url);
    }

    [Fact]
    public void SafeOrNot()
    {
        var fine = LinkCheck.Check("https://some-shop.example.org")!;
        Assert.Equal("شكله آمن", CloudflareDns.Answer(fine, CloudSays.NotListed).Word);
        var blocked = CloudflareDns.Apply(fine, CloudSays.Blocked);
        Assert.Equal(LinkRisk.Fake, blocked.Risk);
        Assert.Equal("مش آمن", CloudflareDns.Answer(blocked, CloudSays.Blocked).Word);
        Assert.Equal("مش موجود", CloudflareDns.Answer(fine, CloudSays.NoSuchSite).Word);
        Assert.Equal("مشكوك فيه", CloudflareDns.Answer(LinkCheck.Check("http://45.77.12.9/")!, CloudSays.Off).Word);
    }

    [Fact]
    public void TheNextSessionIsPromised()
    {
        Assert.Contains("البلح", FocusGarden.Hint(3));
        Assert.Equal(FocusGarden.Hint(4), FocusGarden.Hint(9));
    }
}

public class RamadanTests
{
    [Fact]
    public void CairoTimesInFebruaryAreRight()
    {
        var (fajr, maghrib) = PrayerTimes.For(new DateTime(2027, 2, 15), 30.0444, 31.2357);
        // Cairo is UTC+2 in February: fajr about 5:10, sunset about 5:40 pm
        Assert.InRange(fajr.AddHours(2).TimeOfDay, new TimeSpan(4, 55, 0), new TimeSpan(5, 20, 0));
        Assert.InRange(maghrib.AddHours(2).TimeOfDay, new TimeSpan(17, 30, 0), new TimeSpan(17, 50, 0));
    }

    [Fact]
    public void RamadanIsFoundAndCountedDownTo()
    {
        var today = new DateTime(2026, 12, 9);
        int until = Ramadan.DaysUntil(today, 0);
        Assert.InRange(until, 55, 65);                       // around 8 February 2027
        var first = today.AddDays(until);
        Assert.Equal(1, Ramadan.Day(first, 0));
        Assert.Equal(0, Ramadan.Day(first, 1));              // sighted a day later
        Assert.Equal(1, Ramadan.Day(first.AddDays(1), 1));
    }

    [Fact]
    public void EachMomentHasItsWindow()
    {
        DateTime d = new(2027, 2, 15), fajr = d.AddHours(5), maghrib = d.AddHours(17.75);
        Assert.Equal(Ramadan.Moment.Suhoor, Ramadan.Due(fajr.AddMinutes(-44), fajr, maghrib));
        Assert.Equal(Ramadan.Moment.Imsak, Ramadan.Due(fajr.AddMinutes(-10), fajr, maghrib));
        Assert.Equal(Ramadan.Moment.IftarSoon, Ramadan.Due(maghrib.AddMinutes(-30), fajr, maghrib));
        Assert.Equal(Ramadan.Moment.Iftar, Ramadan.Due(maghrib.AddSeconds(20), fajr, maghrib));
        Assert.Equal(Ramadan.Moment.None, Ramadan.Due(maghrib.AddMinutes(10), fajr, maghrib));
        Assert.Equal(Ramadan.Moment.None, Ramadan.Due(d.AddHours(12), fajr, maghrib));
    }
}

public class ClaudeHookTests
{
    private const string Exe = @"C:\Apps\PCDynamicIsland\PCDynamicIsland.exe";

    [Fact]
    public void ConnectKeepsWhatWasThereAndAddsTwoQuietHooks()
    {
        const string before = """{ "model": "opus", "hooks": { "Stop": [ { "hooks": [ { "type": "command", "command": "echo hi" } ] } ] }, "permissions": { "allow": ["Read"] } }""";
        var after = ClaudeHooks.Connect(before, Exe)!;
        Assert.True(ClaudeHooks.Connected(after));
        using var doc = JsonDocument.Parse(after);
        var r = doc.RootElement;
        Assert.Equal("opus", r.GetProperty("model").GetString());
        Assert.Equal("Read", r.GetProperty("permissions").GetProperty("allow")[0].GetString());
        var stop = r.GetProperty("hooks").GetProperty("Stop");
        Assert.Equal(2, stop.GetArrayLength());
        var ours = stop[1].GetProperty("hooks")[0];
        Assert.Equal("C:/Apps/PCDynamicIsland/PCDynamicIsland.exe", ours.GetProperty("command").GetString());
        Assert.Equal(ClaudeHooks.Argument, ours.GetProperty("args")[0].GetString());
        Assert.True(ours.GetProperty("async").GetBoolean());
        Assert.Contains("permission_prompt", r.GetProperty("hooks").GetProperty("Notification")[0].GetProperty("matcher").GetString());
        // no permission hooks: nothing the island adds can approve or block anything
        Assert.False(r.GetProperty("hooks").TryGetProperty("PermissionRequest", out _));
        Assert.False(r.GetProperty("hooks").TryGetProperty("PreToolUse", out _));
    }

    [Fact]
    public void ConnectingTwiceDoesNotDouble()
    {
        var once = ClaudeHooks.Connect(null, Exe)!;
        var twice = ClaudeHooks.Connect(once, Exe)!;
        Assert.Equal(once, twice);
    }

    [Fact]
    public void DisconnectLeavesTheRest()
    {
        const string before = """{ "hooks": { "Stop": [ { "hooks": [ { "type": "command", "command": "echo hi" } ] } ] } }""";
        var after = ClaudeHooks.Disconnect(ClaudeHooks.Connect(before, Exe))!;
        Assert.False(ClaudeHooks.Connected(after));
        using var doc = JsonDocument.Parse(after);
        var hooks = doc.RootElement.GetProperty("hooks");
        Assert.Equal(1, hooks.GetProperty("Stop").GetArrayLength());
        Assert.False(hooks.TryGetProperty("Notification", out _));
        Assert.Equal("{}", ClaudeHooks.Disconnect(ClaudeHooks.Connect("{}", Exe))!.Replace("\r", "").Replace("\n", "").Replace(" ", ""));
    }

    [Fact]
    public void ABrokenSettingsFileIsNotTouched()
    {
        Assert.Null(ClaudeHooks.Connect("{ not json", Exe));
        Assert.Null(ClaudeHooks.Connect("[1,2]", Exe));
        Assert.Null(ClaudeHooks.Connect("""{ "hooks": 5 }""", Exe));
        Assert.Null(ClaudeHooks.Disconnect("{ not json"));
    }

    [Fact]
    public void HookInputIsRead()
    {
        var stop = ClaudeHooks.Parse("""{"hook_event_name":"Stop","cwd":"C:\\Users\\a\\Desktop\\My App","session_id":"s1","last_assistant_message":"## Done\n\nShipped **v2**."}""")!;
        Assert.Equal("My App", stop.Project);
        Assert.Equal("Done", stop.Message);
        Assert.False(stop.Waiting);
        var ask = ClaudeHooks.Parse("""{"hook_event_name":"Notification","notification_type":"permission_prompt","message":"Claude needs your permission to use Bash","cwd":"/home/x/proj"}""")!;
        Assert.True(ask.Waiting);
        Assert.Equal("permission_prompt", ask.Kind);
        Assert.Equal("proj", ask.Project);
        Assert.Null(ClaudeHooks.Parse("""{"hook_event_name":"Stop","stop_hook_active":true}"""));
        Assert.Null(ClaudeHooks.Parse("""{"hook_event_name":"PreToolUse"}"""));
        Assert.Null(ClaudeHooks.Parse("nonsense"));
    }
}

public class DownloadAndGardenTests
{
    [Fact]
    public void FullDownloadsAndSelfUpdatesAreCountedApart()
    {
        const string json = """
        [ { "tag_name": "v1.7.46", "assets": [
              { "name": "PCDynamicIsland-win-x64-v1.7.46.zip", "download_count": 3 },
              { "name": "PCDynamicIsland-win-x64-v1.7.46.zip.sha256", "download_count": 9 },
              { "name": "PCDynamicIsland-update-x64-v1.7.46-bab.zip", "download_count": 5 } ] },
          { "tag_name": "v1.7.45", "assets": [ { "name": "PCDynamicIsland-full-x64-v1.7.45.zip", "download_count": 2 },
              { "name": "PCDynamicIsland-update-win-x64-v1.7.45-bab.zip", "download_count": 4 } ] },
          { "tag_name": "v1.0.1", "assets": [ { "name": "PCDynamicIsland-win-x64-v1.0.1.zip", "download_count": 7 } ] },
          { "tag_name": "draft", "draft": true, "assets": [ { "name": "a.zip", "download_count": 100 } ] } ]
        """;
        var t = DownloadLog.Totals(DownloadLog.Parse(json));
        Assert.Equal(5, t.Full);
        Assert.Equal(16, t.Updates);                 // the old release had no update package: its downloads were updates
        Assert.Equal("v1.7.46", t.LatestTag);
        Assert.Equal(3, t.LatestFull);
    }

    [Fact]
    public void TodayCountsFromWhereYesterdayEnded()
    {
        var log = new DownloadLog();
        var d = new DateTime(2026, 12, 9, 9, 0, 0);
        log.Record(d, 10);
        Assert.Equal(0, log.Today(d));
        log.Record(d.AddHours(6), 12);
        Assert.Equal(2, log.Today(d));
        log.Record(d.AddDays(1), 15);
        Assert.Equal(3, log.Today(d.AddDays(1)));
        Assert.Equal(15, DownloadLog.FromJson(log.ToJson()).Days.Values.Max(v => v[1]));
    }

    [Fact]
    public void PalmsAndStreaks()
    {
        var g = new FocusGarden();
        var today = new DateTime(2026, 12, 9, 22, 0, 0);
        g.Add(today.AddDays(-2), 25);
        g.Add(today.AddDays(-1), 25);
        Assert.Equal(2, g.Streak(today));            // today still open: the streak holds
        g.Add(today, 25); g.Add(today, 25);
        Assert.Equal(3, g.Streak(today));
        Assert.Equal(2, g.Sessions(today));
        var view = g.View(today);
        Assert.Equal(7, view.Week.Count);
        Assert.Equal(("النهارده", 2), view.Week[^1]);
        Assert.Equal(4, view.TotalSessions);
        Assert.Contains("جلستين", g.Line(today));
        Assert.Equal(4, FocusGarden.FromJson(g.ToJson()).Total);
    }
}

public class GameLibraryTests
{
    [Fact]
    public void SteamFilesAreRead()
    {
        const string vdf = "\"libraryfolders\"\n{\n \"0\"\n {\n  \"path\"\t\t\"C:\\\\Program Files (x86)\\\\Steam\"\n }\n \"1\"\n {\n  \"path\"\t\t\"D:\\\\SteamLibrary\"\n }\n}";
        Assert.Equal(new[] { @"C:\Program Files (x86)\Steam", @"D:\SteamLibrary" }, GameLibrary.SteamLibraries(vdf));
        const string acf = "\"AppState\"\n{\n\t\"appid\"\t\t\"730\"\n\t\"name\"\t\t\"Counter-Strike 2\"\n\t\"StateFlags\"\t\t\"4\"\n\t\"installdir\"\t\t\"Counter-Strike Global Offensive\"\n}";
        var g = GameLibrary.SteamManifest(acf)!.Value;
        Assert.Equal(("730", "Counter-Strike 2", "Counter-Strike Global Offensive"), g);
        Assert.Null(GameLibrary.SteamManifest(acf.Replace("730", "228980")));
        Assert.Null(GameLibrary.SteamManifest(acf.Replace("\"4\"", "\"1026\"")));
    }

    [Fact]
    public void EpicAndRiotFilesAreRead()
    {
        const string item = """{"AppName":"Sugar","DisplayName":"Rocket League","InstallLocation":"D:\\Epic\\rocketleague","LaunchExecutable":"Binaries/Win64/RocketLeague.exe","MainGameAppName":"Sugar","AppCategories":["public","games"],"CatalogNamespace":"ns","CatalogItemId":"id"}""";
        var g = GameLibrary.EpicManifest(item)!;
        Assert.Equal("com.epicgames.launcher://apps/ns%3Aid%3ASugar?action=launch&silent=true", g.Launch);
        Assert.Equal(@"D:\Epic\rocketleague\Binaries\Win64\RocketLeague.exe", g.Exe);
        Assert.Null(GameLibrary.EpicManifest(item.Replace("\"MainGameAppName\":\"Sugar\"", "\"MainGameAppName\":\"Other\"")));
        Assert.Equal(@"C:\Riot Games\VALORANT\live", GameLibrary.RiotFolder("auto_patching_enabled_by_player: false\nproduct_install_full_path: \"C:/Riot Games/VALORANT/live\"\n"));
        Assert.True(GameLibrary.Owns(new[] { g }, @"d:\epic\rocketleague\Binaries\Win64\RocketLeague.exe"));
        Assert.False(GameLibrary.Owns(new[] { g }, @"D:\Epic\rocketleague2\x.exe"));
    }

    [Fact]
    public void LastStartedComesFirst()
    {
        InstalledGame G(string n) => new(n, "Steam", "", "", "", "", "");
        var order = GameLibrary.Order(new[] { G("Beta"), G("Alpha"), G("Gamma"), G("alpha") }, new Dictionary<string, DateTime> { ["Gamma"] = DateTime.UtcNow });
        Assert.Equal(new[] { "Gamma", "Alpha", "Beta" }, order.Select(g => g.Name));
    }
}

public class MatchRoomTests
{
    private static FootballMatch M(string id, string state, string home = "A", string league = "eng.1", int hoursFromNow = 0) =>
        new(id, league, home, home, 0, 0, "B", "B", 0, 0, state, "", "", "", DateTime.UtcNow.AddHours(hoursFromNow), Array.Empty<GoalInfo>(), Array.Empty<CardInfo>());

    [Fact]
    public void LiveFirstMineFirstThenWhatIsComing()
    {
        var picked = MatchRoomPlan.Pick(new[] { M("1", "post"), M("2", "in", league: "esp.1"), M("3", "in", "Real Madrid", "uefa.champions"), M("4", "pre") },
            "real madrid", new[] { "eng.1", "esp.1", "uefa.champions" }, DateTime.Now);
        Assert.Equal("3", picked[0].Id);
        Assert.Equal("2", picked[1].Id);
        Assert.True(picked.Count >= 2);
        var many = Enumerable.Range(0, 20).Select(i => M(i.ToString(), "in")).ToList();
        Assert.Equal(MatchRoomPlan.Most, MatchRoomPlan.Pick(many, "", new[] { "eng.1" }, DateTime.Now).Count);
    }

    [Fact]
    public void TheGridFitsTheCount()
    {
        Assert.Equal((1, 1), MatchRoomPlan.Grid(1, true));
        Assert.Equal((2, 2), MatchRoomPlan.Grid(3, true));
        Assert.Equal((3, 2), MatchRoomPlan.Grid(5, true));
        Assert.Equal((2, 3), MatchRoomPlan.Grid(5, false));
        Assert.Equal((4, 3), MatchRoomPlan.Grid(12, true));
    }
}

public class DeviceMemoryTests
{
    private static readonly DateTime Now = new(2026, 12, 9, 21, 0, 0);      // a Wednesday

    private static List<MemoryItem> Items() => new()
    {
        new() { At = Now.AddDays(-1), Kind = MemoryKind.Message, Title = "أحمد", Text = "بص على https://example.com/match", From = "WhatsApp", Link = "https://example.com/match" },
        new() { At = Now.AddDays(-1).AddHours(-1), Kind = MemoryKind.Link, Title = "https://youtu.be/abc", From = "نسخته", Link = "https://youtu.be/abc" },
        new() { At = Now.AddHours(-2), Kind = MemoryKind.Download, Title = "invoice-we.pdf", From = "التحميلات", Path = @"C:\x\invoice-we.pdf" },
        new() { At = Now.AddDays(-3), Kind = MemoryKind.Message, Title = "Mido", Text = "الماتش الساعه 9", From = "Discord" },
    };

    private static List<MemoryItem> Find(string q) => MemorySearch.Search(Items(), MemorySearch.Parse(q, Now)).Hits;

    [Fact]
    public void QuestionsInEgyptianArabicFindThings()
    {
        Assert.True(MemorySearch.IsMemoryQuestion("فين اللينك اللي وصلني امبارح؟"));
        var links = Find("فين اللينك اللي وصلني امبارح؟");
        Assert.Equal(2, links.Count);
        Assert.All(links, x => Assert.NotEqual("", x.Link));
        Assert.Equal("أحمد", Find("رسالة احمد على الواتساب")[0].Title);
        Assert.Equal("invoice-we.pdf", Find("الملف اللي نزلته النهارده")[0].Title);
        Assert.Equal("Mido", Find("رسالة ديسكورد يوم الأحد")[0].Title);
        Assert.Equal("invoice-we.pdf", Find("where is the invoice file")[0].Title);
        Assert.Equal(2, Find("لينكات امبارح").Count);
    }

    [Fact]
    public void PcQuestionsAreNotMemoryQuestions()
    {
        Assert.False(MemorySearch.IsMemoryQuestion("ليه الجهاز بطيء؟"));
        Assert.False(MemorySearch.IsMemoryQuestion("الحرارة عاملة إيه؟"));
        Assert.False(MemorySearch.IsMemoryQuestion("ليه اللعبة قفلت؟"));
    }

    [Fact]
    public void CodesAndSecretsNeverGetIn()
    {
        var book = new MemoryBook();
        Assert.False(book.Add(new MemoryItem { At = Now, Kind = MemoryKind.Message, Title = "Bank", Text = "Your verification code is 482913" }));
        Assert.False(book.Add(new MemoryItem { At = Now, Kind = MemoryKind.Message, Title = "x", Text = "ghp_abcdefghijklmnopqrstuvwxyz123456" }));
        Assert.True(book.Add(new MemoryItem { At = Now, Kind = MemoryKind.Message, Title = "Mido", Text = "نلعب؟" }));
        Assert.False(book.Add(new MemoryItem { At = Now.AddSeconds(30), Kind = MemoryKind.Message, Title = "Mido", Text = "نلعب؟" }));
        book.Add(new MemoryItem { At = Now.AddDays(40), Kind = MemoryKind.Message, Title = "later", Text = "hi there" });
        Assert.Single(book.Items);                                     // the month-old one is gone
        Assert.Single(MemoryBook.FromJson(book.ToJson()).Items);
    }

    [Fact]
    public void NotesAreRead()
    {
        var notes = MemorySearch.Notes(new[] { "2026-12-08 14:05  رقم السباك في الدرج", "garbage", "" });
        Assert.Single(notes);
        Assert.Equal("رقم السباك في الدرج", notes[0].Title);
    }
}

public class PeekGestureTests
{
    private static readonly DateTime T = new(2026, 12, 9, 22, 0, 0, DateTimeKind.Utc);
    private static DateTime At(int ms) => T.AddMilliseconds(ms);

    [Fact]
    public void RestingOpensAndLeavingCloses()
    {
        var g = new PeekGesture();
        g.Tick(At(-100), false, 40, 40, false);                                          // somewhere else
        Assert.Equal(PeekGesture.Step.None, g.Tick(At(0), true, 100, 100, false));       // moved onto it
        Assert.Equal(PeekGesture.Step.None, g.Tick(At(500), true, 102, 101, false));
        Assert.Equal(PeekGesture.Step.Open, g.Tick(At(720), true, 103, 101, false));
        Assert.True(g.Open);
        Assert.Equal(PeekGesture.Step.None, g.Tick(At(900), true, 300, 90, true));       // clicking inside
        Assert.Equal(PeekGesture.Step.None, g.Tick(At(1000), false, 900, 500, false));
        Assert.Equal(PeekGesture.Step.None, g.Tick(At(1200), true, 300, 90, false));     // came back in time
        Assert.Equal(PeekGesture.Step.None, g.Tick(At(1300), false, 900, 500, false));
        Assert.Equal(PeekGesture.Step.Close, g.Tick(At(1800), false, 900, 500, false));
        Assert.False(g.Open);
    }

    [Fact]
    public void ACardAppearingUnderARestingMouseDoesNotCount()
    {
        var g = new PeekGesture();
        for (int i = 0; i < 5; i++) g.Tick(At(i * 120), false, 100, 100, false);
        for (int i = 5; i < 40; i++) Assert.Equal(PeekGesture.Step.None, g.Tick(At(i * 120), true, 100, 100, false));
        Assert.Equal(PeekGesture.Step.None, g.Tick(At(5000), true, 106, 100, false));    // now the mouse moves a little...
        Assert.Equal(PeekGesture.Step.Open, g.Tick(At(5800), true, 106, 100, false));    // ...and rests
    }

    [Fact]
    public void PassingOverOrDraggingNeverOpens()
    {
        var g = new PeekGesture();
        for (int i = 0; i < 20; i++) Assert.Equal(PeekGesture.Step.None, g.Tick(At(i * 120), true, i * 40, 100, false));   // moving across
        var held = new PeekGesture();
        for (int i = 0; i < 20; i++) Assert.Equal(PeekGesture.Step.None, held.Tick(At(i * 120), true, 100, 100, true));    // selecting text
        Assert.False(held.Open);
    }
}


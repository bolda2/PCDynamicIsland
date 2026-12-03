using System;
using System.Collections.Generic;
using System.Linq;
using PCDynamicIsland.Core;
using Xunit;

namespace PCDynamicIsland.Tests;

// Smart clipboard, learned habits, heat vs normal, disk and internet care, the smart network chip and the call recap.
public class SmartTests
{
    [Theory]
    [InlineData("https://us02web.zoom.us/j/8812345678?pwd=abc", ClipKind.Meeting, "Zoom")]
    [InlineData("Join: https://meet.google.com/abc-defg-hij", ClipKind.Meeting, "Google Meet")]
    [InlineData("482913", ClipKind.Otp, "")]
    [InlineData("Your verification code is 482913. Don't share it.", ClipKind.Otp, "")]
    [InlineData("رمز التحقق الخاص بك 7731", ClipKind.Otp, "")]
    [InlineData("1Z999AA10123456784", ClipKind.Tracking, "https://parcelsapp.com/en/tracking/1Z999AA10123456784")]
    [InlineData("RB123456785EG", ClipKind.Tracking, "https://parcelsapp.com/en/tracking/RB123456785EG")]
    [InlineData("$25.99", ClipKind.Money, "USD")]
    [InlineData("1,200 EUR", ClipKind.Money, "EUR")]
    [InlineData("The quick brown fox jumps over the lazy dog", ClipKind.Translate, "")]
    [InlineData("call me at 0100", ClipKind.None, "")]
    [InlineData("C:\\Users\\me\\file.txt", ClipKind.None, "")]
    [InlineData("مرحبا يا صديقي كيف حالك اليوم", ClipKind.None, "")]
    public void Clipboard_UnderstandsWhatWasCopied(string text, ClipKind kind, string extra)
    {
        var c = SmartClip.Analyze(text);
        Assert.Equal(kind, c.Kind);
        if (extra.Length > 0) Assert.Equal(extra, c.Extra);
    }

    [Fact]
    public void Clipboard_ValuesAndConversion()
    {
        Assert.Equal("482913", SmartClip.Analyze("code: 482913").Value);
        Assert.Equal("1200", SmartClip.Analyze("1,200 EUR").Value);
        Assert.Equal("≈ 1,240 EGP", SmartClip.Convert(25, 49.6));
        Assert.Equal("≈ 4.96 EGP", SmartClip.Convert(0.1, 49.6));
        Assert.Equal(ClipKind.None, SmartClip.Analyze("4829131234567").Kind);       // too long for a code
    }

    [Fact]
    public void Habits_SuggestTheUsualAppsAtTheUsualTime()
    {
        var h = new HabitLog(); var today = new DateTime(2026, 12, 3, 21, 5, 0);
        for (int d = 1; d <= 5; d++)
        {
            var t = today.AddDays(-d).Date.AddHours(21).AddMinutes(d);         // around 21:00 every evening
            h.Sample("Spotify", @"C:\Spotify\Spotify.exe", t, 15);
            h.Sample("Discord", @"C:\Discord\Discord.exe", t.AddMinutes(2), 15);
            h.Sample("VALORANT-Win64-Shipping", @"C:\Riot\VALORANT.exe", t.AddMinutes(5), 15);
        }
        h.Sample("chrome", @"C:\Chrome\chrome.exe", today.AddDays(-1).Date.AddHours(9), 15);
        var usual = h.UsualNow(today, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "discord" });
        Assert.Equal(2, usual.Count);                       // Discord already running; chrome is a morning app
        Assert.Contains("spotify", usual);
        Assert.Empty(h.UsualNow(today.Date.AddHours(14), new HashSet<string>()));
        h.Sample("Spotify", @"C:\Spotify\Spotify.exe", today, 15);        // opened today already
        Assert.DoesNotContain("spotify", h.UsualNow(today, new HashSet<string>()));
        Assert.True(h.Once("usual:21", "2026-12-03"));
        Assert.False(h.Once("usual:21", "2026-12-03"));
    }

    [Fact]
    public void Habits_FocusHourAndLateNights()
    {
        var h = new HabitLog(); var now = new DateTime(2026, 12, 3, 12, 0, 0);
        for (int d = 1; d <= 4; d++)
            for (int i = 0; i < 160; i++) h.Sample("code", "", now.AddDays(-d).Date.AddHours(15).AddSeconds(i * 15), 15);   // 40 min at 15:00
        Assert.Equal(15, h.FocusHour(now));
        Assert.Equal(-1, new HabitLog().FocusHour(now));
        for (int d = 1; d <= 4; d++)
            for (int i = 0; i < 100; i++) h.Sample("chrome", "", now.AddDays(-d + 1).Date.AddHours(2).AddSeconds(i * 15), 15);  // 25 min at 2 am
        Assert.Equal(4, h.LateNights(now.AddDays(1)));
    }

    [Fact]
    public void Heat_ComparedWithTheAppsOwnNormal()
    {
        var h = new HabitLog();
        Assert.Null(h.UsualHeat("valorant"));
        for (int i = 0; i < 60; i++) h.LearnHeat("valorant", 70);
        Assert.Equal(70, h.UsualHeat("VALORANT")!.Value, 1);
        var w = new HeatWatch(); var t = DateTime.UtcNow;
        Assert.False(w.Update(75, 70, t));                    // within the margin
        Assert.False(w.Update(80, 70, t));                    // starts counting
        Assert.False(w.Update(80, 70, t.AddSeconds(60)));
        Assert.True(w.Update(80, 70, t.AddSeconds(125)));    // two minutes hotter than usual
        Assert.False(w.Update(80, null, t.AddSeconds(200)));  // unknown normal: never guesses
    }

    [Fact]
    public void Care_DiskAndInternetDiagnosis()
    {
        const long G = 1024L * 1024 * 1024;
        Assert.True(DiskAdvice.Low(10 * G, 500 * G));
        Assert.True(DiskAdvice.Low(40 * G, 500 * G));         // under 10 %
        Assert.False(DiskAdvice.Low(120 * G, 500 * G));
        Assert.Equal(NetIssue.RouterDown, NetDoctor.Diagnose(false, false, 0));
        Assert.Equal(NetIssue.IspDown, NetDoctor.Diagnose(true, false, 0));
        Assert.Equal(NetIssue.HighPing, NetDoctor.Diagnose(true, true, 220));
        Assert.Equal(NetIssue.None, NetDoctor.Diagnose(true, true, 30));
        Assert.Contains("provider", NetDoctor.Explain(NetIssue.IspDown, 0));
    }

    [Fact]
    public void NetChip_OnlyWhileBusyWithoutFlicker()
    {
        var quiet = new NetworkSpeed(20 * 1024, 5 * 1024, true, "", "");
        var busy = new NetworkSpeed(2_000_000, 40 * 1024, true, "", "");
        var middle = new NetworkSpeed(90 * 1024, 10 * 1024, true, "", "");
        Assert.Null(CompactChips.Network(quiet, true, true, false));
        var b = CompactChips.Network(busy, true, true, false)!;
        Assert.NotEqual("", b.Down); Assert.Equal("", b.Up);             // upload is under a tenth: hidden
        Assert.Null(CompactChips.Network(middle, true, true, false));     // not busy enough to appear...
        Assert.NotNull(CompactChips.Network(middle, true, true, true));   // ...but not quiet enough to vanish
        Assert.True(CompactChips.Network(new NetworkSpeed(0, 0, false, "", ""), true, true, false)!.Offline);
        Assert.NotEqual("", CompactChips.Network(quiet, true, false, false)!.Up);   // classic chip always shows both
    }

    [Fact]
    public void CallRecap_ListsGoalsAndNotifications()
    {
        var m = new FootballMatch("1", "eng.1", "Liverpool", "LIV", 1, 2, "Everton", "EVE", 2, 1, "in", "", "67'", "", DateTime.UtcNow, Array.Empty<GoalInfo>(), Array.Empty<CardInfo>());
        Assert.Equal("⚽ LIV 2-1 EVE · Mohamed Salah 67'", MissedRecap.Line(MoreCards.Goal(m, new GoalInfo("Mohamed Salah", "67'", true, false, false))));
        Assert.Equal("🔔 New message", MissedRecap.Line(new IslandRequest(IslandKind.Notification, 2, "n", 4, "New message")));
        Assert.Equal("", MissedRecap.Line(new IslandRequest(IslandKind.Track, 1, "t", 4, "Song")));
    }
}

public class CrestTests
{
    [Fact]
    public void Table_CarriesTeamIdsAndBecomesADrawnBoard()
    {
        const string json = """
        {"children":[{"standings":{"entries":[
          {"team":{"id":"364","abbreviation":"LIV","shortDisplayName":"Liverpool"},"stats":[{"name":"rank","value":1},{"name":"points","value":34}]}]}}]}
        """;
        var rows = Football.ParseStandings(json);
        Assert.Equal("364", rows[0].TeamId);
        var many = Enumerable.Range(1, 20).Select(i => new TableRow(i, "T" + i, "Team " + i, 14, 40 - i, 0, i.ToString())).ToList();
        var card = MoreCards.Table(Leagues.Find("eng.1"), many, () => { });
        Assert.Equal(MatchViewKind.Table, card.Match!.Kind);
        Assert.True(card.Expandable);
        Assert.Equal(5, MatchViewLayout.TableRows(card.Match, false));
        Assert.Equal(20, MatchViewLayout.TableRows(card.Match, true));
        Assert.True(MatchViewLayout.Size(card.Match, true).H > MatchViewLayout.Size(card.Match, false).H);
        Assert.Null(MoreCards.Table(Leagues.Find("eng.1"), null, () => { }).Match);       // loading: plain card
    }
}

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

public class AwayTests
{
    [Fact]
    public void Tracker_LockOrIdleMeansAwayInputMeansBack()
    {
        var t = new AwayTracker(); var now = DateTime.UtcNow;
        Assert.Equal(AwayChange.None, t.Update(60, false, now, 5).Change);
        Assert.Equal(AwayChange.Left, t.Update(1, true, now, 5).Change);              // locked
        Assert.Equal(AwayChange.None, t.Update(400, true, now.AddMinutes(10), 5).Change);
        var back = t.Update(2, false, now.AddMinutes(23), 5);
        Assert.Equal(AwayChange.Back, back.Change); Assert.Equal(23, back.Duration.TotalMinutes, 3);
        Assert.Equal(AwayChange.Left, t.Update(301, false, now.AddMinutes(40), 5).Change);   // idle 5 min
        var b2 = t.Update(1, false, now.AddMinutes(50), 5);
        Assert.Equal(15.0, b2.Duration.TotalMinutes, 1);                                     // counted from the last input
        Assert.Equal(AwayChange.None, new AwayTracker().Update(9999, false, now, 0).Change);  // 0 = only when locked
    }

    [Fact]
    public void Digest_GroupsWhatHappened()
    {
        var d = new AwayDigest();
        Assert.False(d.Any);
        d.Add(new IslandRequest(IslandKind.Notification, 2, "n:WhatsApp|Omar|hi", 4, "Omar", "hi"));
        d.Add(new IslandRequest(IslandKind.Notification, 2, "n:WhatsApp|Omar|are you coming?", 4, "Omar", "are you coming?"));
        d.Add(new IslandRequest(IslandKind.Notification, 2, "n:Discord|Sara|gg", 4, "Sara", "gg"));
        d.Add(new IslandRequest(IslandKind.Notification, 2, "n:reminder|Call mum|", 4, "Call mum"));
        d.Add(new IslandRequest(IslandKind.Notification, 2, "n:reminder-set|Reminder set|", 4, "Reminder set"));
        d.Add(new IslandRequest(IslandKind.Shelf, 2, "dl:C:/x.zip", 9, "x.zip"));
        d.Add(new IslandRequest(IslandKind.Track, 1, "track:1", 4, "Song"));                 // songs are not news
        var m = new FootballMatch("1", "eng.1", "Liverpool", "LIV", 1, 2, "Everton", "EVE", 2, 1, "in", "", "67'", "", DateTime.UtcNow, Array.Empty<GoalInfo>(), Array.Empty<CardInfo>());
        d.Add(MoreCards.Goal(m, new GoalInfo("Mohamed Salah", "67'", true, false, false)));
        Assert.True(d.Any);
        Assert.Equal("3 notifications · 1 goal · 1 download · 1 reminder", d.Headline());
        var lines = d.Lines();
        Assert.Equal("WhatsApp ×2 · Omar: are you coming?", lines[0]);
        Assert.Contains("Discord · Sara: gg", lines);
        Assert.Contains(lines, l => l.StartsWith("⚽ LIV 2-1 EVE"));
        Assert.Contains("⏰ Call mum", lines);
        Assert.Contains("📥 x.zip", lines);
        d.Clear(); Assert.False(d.Any);
    }
}

public class SoundTests
{
    [Fact]
    public void Cues_StayQuietWhenTheyShould()
    {
        Assert.Equal((true, 1.0), SoundCues.Decide(Cue.Goal, true, false, false, false, 20, 23, 8));
        Assert.False(SoundCues.Decide(Cue.Goal, false, false, false, false, 20, 23, 8).Play);       // turned off
        Assert.False(SoundCues.Decide(Cue.Goal, true, true, false, false, 20, 23, 8).Play);         // on a call
        Assert.True(SoundCues.Decide(Cue.Reminder, true, true, false, false, 20, 23, 8).Play);      // ...but a reminder still speaks, softly
        Assert.False(SoundCues.Decide(Cue.Pop, true, false, true, false, 20, 23, 8).Play);          // focus session
        Assert.False(SoundCues.Decide(Cue.Goal, true, false, false, false, 1, 23, 8).Play);         // night
        Assert.Equal(0.55, SoundCues.Decide(Cue.Timer, true, false, false, false, 1, 23, 8).Gain);
        Assert.False(SoundCues.Decide(Cue.Timer, true, false, false, true, 20, 23, 8).Play);        // nobody there
        Assert.True(SoundCues.IsQuietHour(23, 23, 8)); Assert.True(SoundCues.IsQuietHour(7, 23, 8)); Assert.False(SoundCues.IsQuietHour(8, 23, 8));
        Assert.False(SoundCues.IsQuietHour(3, 8, 8));
        var last = new System.Collections.Generic.Dictionary<Cue, DateTime>(); var t = DateTime.UtcNow;
        Assert.True(SoundCues.NotRepeated(Cue.Goal, t, last));
        Assert.False(SoundCues.NotRepeated(Cue.Goal, t.AddSeconds(2), last));
        Assert.True(SoundCues.NotRepeated(Cue.Pop, t.AddSeconds(2), last));
    }

    [Fact]
    public void Cues_AreValidShortWavFiles()
    {
        foreach (Cue c in Enum.GetValues<Cue>())
        {
            var wav = SoundCues.Wav(c, 0.6);
            Assert.Equal((byte)'R', wav[0]); Assert.Equal((byte)'W', wav[8]);
            int data = BitConverter.ToInt32(wav, 40);
            Assert.Equal(wav.Length - 44, data);
            double seconds = data / 2.0 / SoundCues.Rate;
            Assert.InRange(seconds, 0.1, 1.2);
            short max = 0; for (int i = 44; i < wav.Length; i += 2) max = Math.Max(max, Math.Abs(BitConverter.ToInt16(wav, i)));
            Assert.InRange(max, 5000, 16000);                    // audible but never harsh
        }
        Assert.True(SoundCues.Wav(Cue.Goal, 0).Skip(44).All(b => b == 0));
    }
}

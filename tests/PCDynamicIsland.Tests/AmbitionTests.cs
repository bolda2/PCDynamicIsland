using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using PCDynamicIsland.Core;
using Xunit;

namespace PCDynamicIsland.Tests;

// Weather spellings, time-of-day light, opening effects, live activities, the evening recap, Discord RPC and secret-free profiles.
public class AmbitionTests
{
    [Fact]
    public void Geo_TriesEgyptianSpellings()
    {
        var v = GeoNames.Variants("fayoum");
        Assert.Equal("fayoum", v[0]);
        Assert.Contains("El Fayoum", v);
        Assert.Contains("Al Fayoum", v);
        Assert.True(v.Count <= GeoNames.MaxTries);
        Assert.Equal(v.Count, v.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Contains("Cairo", GeoNames.Variants("Cairo, Egypt"));
        Assert.Contains("Fayum", GeoNames.Variants("El Fayoum").Select(x => x.Replace("El ", "").Replace("Al ", "")));
    }

    [Fact]
    public void Ambience_ChangesSmoothlyThroughTheDay()
    {
        var d = new DateTime(2026, 12, 3);
        Assert.Equal("Night", Ambience.At(d.AddHours(2)).Name);
        Assert.Equal("Golden hour", Ambience.At(d.AddHours(18)).Name);
        uint a = Ambience.At(d.AddHours(10)).Argb, b = Ambience.At(d.AddHours(10).AddMinutes(1)).Argb;
        int diff = Math.Abs((int)((a >> 16) & 0xFF) - (int)((b >> 16) & 0xFF)) + Math.Abs((int)((a >> 8) & 0xFF) - (int)((b >> 8) & 0xFF)) + Math.Abs((int)(a & 0xFF) - (int)(b & 0xFF));
        Assert.True(diff <= 3);                                    // a minute later = imperceptibly different
        Assert.Equal(Ambience.At(d).Argb, Ambience.At(d.AddHours(23).AddMinutes(59)).Argb, new ToleranceComparer(6));
    }

    private sealed class ToleranceComparer(int tol) : System.Collections.Generic.IEqualityComparer<uint>
    {
        public bool Equals(uint x, uint y) => Math.Abs((int)((x >> 16) & 0xFF) - (int)((y >> 16) & 0xFF)) <= tol && Math.Abs((int)((x >> 8) & 0xFF) - (int)((y >> 8) & 0xFF)) <= tol && Math.Abs((int)(x & 0xFF) - (int)(y & 0xFF)) <= tol;
        public int GetHashCode(uint obj) => 0;
    }

    [Fact]
    public void OpenEffects_PerEventKind()
    {
        Assert.Equal(OpenEffect.Ripple, OpenEffects.For(new IslandRequest(IslandKind.Track, 1, "t", 4)));
        Assert.Equal(OpenEffect.Pulse, OpenEffects.For(new IslandRequest(IslandKind.Notification, 1, "n", 4)));
        Assert.Equal(OpenEffect.None, OpenEffects.For(new IslandRequest(IslandKind.Battery, 1, "b", 4)));
        var m = new FootballMatch("1", "eng.1", "A", "AAA", 0xFFFF0000, 1, "B", "BBB", 0xFF0000FF, 0, "in", "", "1'", "", DateTime.UtcNow, Array.Empty<GoalInfo>(), Array.Empty<CardInfo>());
        Assert.Equal(OpenEffect.Burst, OpenEffects.For(MoreCards.Goal(m, new GoalInfo("X", "1'", true, false, false))));
        Assert.Equal(OpenEffect.None, OpenEffects.For(MoreCards.MatchUpdate(new MatchChange(m, "kickoff"))));
    }

    [Fact]
    public void LiveActivities_BadgeFirstBubbleSecond()
    {
        var a = new LiveActivity("timer", "4:59", 0.5, 1); var b = new LiveActivity("match", "LIV 1-0 EVE", -1, 2);
        var (badge, bubble) = LiveActivities.Split(new LiveActivity?[] { null, a, b, new("x", "", -1, 3) });
        Assert.Same(a, badge); Assert.Same(b, bubble);
        Assert.Null(LiveActivities.Split(new LiveActivity?[] { a }).Bubble);
        Assert.Null(LiveActivities.Split(Array.Empty<LiveActivity?>()).Badge);
    }

    [Fact]
    public void Usage_CountsAppsRollsAtMidnightAndRecapOncePerDay()
    {
        var log = new UsageLog(); var t = new DateTime(2026, 12, 3, 10, 0, 0);
        for (int i = 0; i < 80; i++) log.Add(@"C:\x\chrome.exe", 15, t);           // 20 min
        for (int i = 0; i < 40; i++) log.Add("Spotify", 15, t);                    // 10 min
        log.Add("PCDynamicIsland", 900, t);                                         // ignored (itself)
        log.Add("code", 5000, t);                                                   // ignored (sleep / clock jump)
        log.AddFocus(25, t);
        var s = log.Summary(t);
        Assert.Equal("Chrome", s.Top[0].Name); Assert.Equal(20, s.Top[0].Minutes, 3);
        Assert.Equal(0xFF1DB954u, s.Top[1].Argb);
        Assert.Equal(30, s.ActiveMinutes, 3);
        Assert.Equal(1, s.FocusSessions);
        Assert.Contains("mostly Chrome", s.Headline);
        Assert.False(log.SummaryDue(t, 22));
        Assert.True(log.SummaryDue(t.AddHours(12.5), 22));
        log.SummaryShownDay = UsageLog.DayKey(t);
        Assert.False(log.SummaryDue(t.AddHours(13), 22));
        Assert.False(log.SummaryDue(t.AddHours(13), 0));
        log.Add("chrome", 15, t.AddDays(1));
        Assert.Equal(0.25, log.Summary(t.AddDays(1)).ActiveMinutes, 3);
        var back = JsonSerializer.Deserialize<UsageLog>(JsonSerializer.Serialize(log))!;
        Assert.Equal(log.Day, back.Day); Assert.Equal(15, back.Seconds["chrome"], 3);
        Assert.Equal("5h 07m", Formatters.Duration(TimeSpan.FromMinutes(307)));
        Assert.Equal("42m", Formatters.Duration(TimeSpan.FromMinutes(42.4)));
    }

    [Fact]
    public void Discord_FramesAndMessages()
    {
        var f = DiscordRpc.Frame(DiscordRpc.OpFrame, "{\"a\":1}");
        var (op, len) = DiscordRpc.Header(f);
        Assert.Equal(1, op); Assert.Equal(7, len); Assert.Equal(15, f.Length);
        using var auth = JsonDocument.Parse(DiscordRpc.Authorize("123456789012345678"));
        Assert.Equal("AUTHORIZE", auth.RootElement.GetProperty("cmd").GetString());
        Assert.Contains("rpc.voice.read", auth.RootElement.GetProperty("args").GetProperty("scopes").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal("SPEAKING_START", JsonDocument.Parse(DiscordRpc.Subscribe("SPEAKING_START", "9")).RootElement.GetProperty("evt").GetString());
        Assert.True(DiscordRpc.IsValidClientId("123456789012345678"));
        Assert.False(DiscordRpc.IsValidClientId("abc"));
        Assert.Equal("refresh_token", DiscordRpc.TokenForm("1", "s", null, "r")["grant_type"]);
        Assert.Equal(DiscordRpc.RedirectUri, DiscordRpc.TokenForm("1", "s", "c", null)["redirect_uri"]);
        Assert.Equal(("a", "r", 60), DiscordRpc.ParseToken("{\"access_token\":\"a\",\"refresh_token\":\"r\",\"expires_in\":60}"));
        Assert.Null(DiscordRpc.ParseToken("{\"error\":\"invalid_grant\"}"));
        Assert.Equal("https://cdn.discordapp.com/avatars/42/abc.png?size=64", DiscordRpc.AvatarUrl("42", "abc"));
        Assert.StartsWith("https://cdn.discordapp.com/embed/avatars/", DiscordRpc.AvatarUrl("80351110224678912", ""));
        Assert.Equal("", DiscordRpc.AvatarUrl("../x", "a"));
        Assert.True(PhotoLookup.IsTrustedImage(DiscordRpc.AvatarUrl("42", "abc")));
    }

    [Fact]
    public void Discord_RoomFollowsSpeakingJoinsLeavesAndOwnMute()
    {
        const string sel = """
        {"id":"9","name":"Gaming","voice_states":[
          {"nick":"Bolda","mute":false,"voice_state":{"self_mute":false,"self_deaf":false},"user":{"id":"1","username":"b","avatar":"h1"}},
          {"nick":"","mute":false,"voice_state":{"self_mute":true,"self_deaf":false},"user":{"id":"2","username":"omar","global_name":"Omar"}}]}
        """;
        var room = DiscordRpc.Room(JsonDocument.Parse(sel).RootElement, false, false)!;
        Assert.Equal("Gaming", room.Name);
        Assert.Equal(new[] { "Bolda", "Omar" }, room.Members.Select(m => m.Name));
        Assert.True(room.Members[1].Muted);
        JsonElement J(string s) => JsonDocument.Parse(s).RootElement;
        room = DiscordRpc.Apply(room, "SPEAKING_START", J("""{"user_id":"1"}"""));
        Assert.Equal("Bolda", room.Speakers.Single().Name);
        room = DiscordRpc.Apply(room, "VOICE_STATE_UPDATE", J("""{"nick":"Bolda","voice_state":{"self_mute":true},"user":{"id":"1","username":"b"}}"""));
        Assert.True(room.Members[0].Muted); Assert.True(room.Members[0].Speaking);   // speaking survives a state update
        room = DiscordRpc.Apply(room, "VOICE_STATE_CREATE", J("""{"user":{"id":"3","username":"sara"}}"""));
        Assert.Equal(3, room.Members.Count);
        room = DiscordRpc.Apply(room, "VOICE_STATE_DELETE", J("""{"user":{"id":"2"}}"""));
        Assert.DoesNotContain(room.Members, m => m.Id == "2");
        room = DiscordRpc.Apply(room, "SPEAKING_STOP", J("""{"user_id":"1"}"""));
        Assert.Empty(room.Speakers);
        room = DiscordRpc.Apply(room, "VOICE_SETTINGS_UPDATE", J("""{"mute":true,"deaf":false}"""));
        Assert.True(room.SelfMuted); Assert.False(room.SelfDeafened);
        Assert.Null(DiscordRpc.Room(J("null"), false, false));
    }

    [Fact]
    public void Profiles_NeverCarryAnyEncryptedSecret()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pcdi-prof-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        var s = new AppSettings { FilePath = Path.Combine(dir, "s.json") };
        s.UpdateToken = "ghtoken123"; s.CalendarUrl = "https://cal.example/secret.ics"; s.DiscordSecret = "dsecret"; s.DiscordClientId = "123456789012345678";
        string json = ProfileLogic.Capture(s);
        Assert.DoesNotContain("Protected", json);
        Assert.DoesNotContain("123456789012345678", json);
        Assert.DoesNotContain("DiscordTokenExpiryUtc", json);
    }
}

public class CalmerIslandTests
{
    private static AppSettings LoadJson(string json)
    {
        var dir = Path.Combine(Path.GetTempPath(), "pcdi-size-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        string f = Path.Combine(dir, "settings.json"); File.WriteAllText(f, json);
        return AppSettings.Load(f);
    }

    [Fact]
    public void OldDefaultSizeMovesToTheCalmerSizeOnce()
    {
        Assert.Equal(AppSettings.DefaultScale, LoadJson("{\"IslandScale\":1.0}").IslandScale);
        Assert.Equal(1.1, LoadJson("{\"IslandScale\":1.1}").IslandScale);                       // a size the user picked stays
        Assert.Equal(1.0, LoadJson("{\"IslandScale\":1.0,\"QuietSize\":true}").IslandScale);    // chosen again after the migration
        Assert.True(AppSettings.DefaultScale < 1);
    }

    [Fact]
    public void Timeline_MinutesAndWhenItIsDrawn()
    {
        Assert.Equal(67, MatchViewLayout.MinuteOf("67'"));
        Assert.Equal(92, MatchViewLayout.MinuteOf("90'+2'"));
        Assert.Equal(46, MatchViewLayout.MinuteOf("45+1"));
        Assert.Equal(-1, MatchViewLayout.MinuteOf(""));
        var m = new FootballMatch("1", "eng.1", "A", "AAA", 1, 1, "B", "BBB", 2, 0, "post", "STATUS_FULL_TIME", "", "", DateTime.UtcNow,
            new[] { new GoalInfo("Mo Salah", "12'", true, false, false) }, Array.Empty<CardInfo>());
        var ft = MoreCards.MatchUpdate(new MatchChange(m, "fulltime")).Match!;
        Assert.True(MatchViewLayout.HasTimeline(ft));
        Assert.True(MatchViewLayout.Size(ft, false).H > 100);
        var ko = MoreCards.MatchUpdate(new MatchChange(m, "kickoff")).Match!;
        Assert.False(MatchViewLayout.HasTimeline(ko));
        Assert.False(MatchViewLayout.HasTimeline(MoreCards.MatchUpdate(new MatchChange(m with { Goals = Array.Empty<GoalInfo>() }, "fulltime")).Match!));
    }

    [Fact]
    public void FocusGuard_OnlyDuringFocusOncePerCooldown()
    {
        var last = new System.Collections.Generic.Dictionary<string, DateTime>(); var t = DateTime.UtcNow;
        Assert.False(FocusGuard.ShouldNudge("Discord", false, t, last));             // not focusing
        Assert.False(FocusGuard.ShouldNudge("code", true, t, last));                 // not distracting
        Assert.True(FocusGuard.ShouldNudge("Discord.exe", true, t, last));
        Assert.False(FocusGuard.ShouldNudge("discord", true, t.AddMinutes(2), last)); // cooldown
        Assert.True(FocusGuard.ShouldNudge("discord", true, t.AddMinutes(6), last));
        Assert.True(FocusGuard.ShouldNudge("VALORANT-Win64-Shipping", true, t, last));
    }
}

public class AutoAssistTests
{
    [Fact]
    public void Break_AfterAnUnbrokenStretchNotDuringCallsOrFocus()
    {
        var c = new BreakCoach(); var t = new DateTime(2026, 12, 3, 9, 0, 0, DateTimeKind.Utc);
        Assert.False(c.Update(5, t, 50, false, false));                              // stretch starts
        Assert.False(c.Update(5, t.AddMinutes(49), 50, false, false));
        Assert.False(c.Update(5, t.AddMinutes(51), 50, true, false));                // on a call: wait
        Assert.False(c.Update(5, t.AddMinutes(52), 50, false, true));                // focus session: its own breaks
        Assert.True(c.Update(5, t.AddMinutes(53), 50, false, false));
        Assert.False(c.Update(5, t.AddMinutes(54), 50, false, false));               // fresh stretch after the suggestion
        Assert.False(c.Update(400, t.AddMinutes(60), 50, false, false));             // a real pause resets
        Assert.False(c.Update(5, t.AddMinutes(61), 50, false, false));
        Assert.False(c.Update(5, t.AddMinutes(100), 50, false, false));
        c.Snooze(t.AddMinutes(100), TimeSpan.FromMinutes(15));
        Assert.False(c.Update(5, t.AddMinutes(112), 50, false, false));
        Assert.True(c.Update(5, t.AddMinutes(116), 50, false, false));
        Assert.False(new BreakCoach().Update(5, t, 0, false, false));               // 0 = never
    }

    [Fact]
    public void Morning_OncePerMorningWithUsefulLines()
    {
        var d = new DateTime(2026, 12, 3, 8, 30, 0);
        Assert.True(MorningBrief.Due(d, "", true));
        Assert.False(MorningBrief.Due(d, UsageLog.DayKey(d), true));
        Assert.False(MorningBrief.Due(d.AddHours(5), "", true));
        Assert.False(MorningBrief.Due(d, "", false));
        var lines = MorningBrief.Lines(new WeatherSnapshot(21.4, "Clear", "", "El Fayoum", DateTime.UtcNow, true), new[] { (d.AddHours(2), "Stand-up") },
            Array.Empty<FootballMatch>(), 2, d);
        Assert.Equal("21° clear in El Fayoum", lines[0]);
        Assert.Contains("1 meeting · Stand-up at 10:30", lines);
        Assert.Contains("2 reminders today", lines);
        Assert.Single(MorningBrief.Lines(null, Array.Empty<(DateTime, string)>(), Array.Empty<FootballMatch>(), 0, d));
        Assert.Equal("Good morning", MorningBrief.Greeting(d));
    }

    [Fact]
    public void Downloads_IgnoreBrowserPartsAndNameTheKind()
    {
        Assert.True(Downloads.IsFinishedName(@"C:\Users\x\Downloads\setup.exe"));
        Assert.False(Downloads.IsFinishedName(@"C:\Users\x\Downloads\setup.exe.crdownload"));
        Assert.False(Downloads.IsFinishedName("Unconfirmed 123456.crdownload"));
        Assert.False(Downloads.IsFinishedName("movie.mkv.part"));
        Assert.False(Downloads.IsFinishedName("desktop.ini"));
        Assert.False(Downloads.IsFinishedName("~$report.docx"));
        Assert.Equal("Archive", Downloads.Kind("a.ZIP"));
        Assert.Equal("Installer", Downloads.Kind("b.msi"));
        Assert.Equal("File", Downloads.Kind("c.xyz"));
    }

    [Fact]
    public void CallQuiet_LetsOnlyTheImportantThroughDuringACall()
    {
        Assert.True(CallQuiet.Allows(new IslandRequest(IslandKind.Calendar, 2, "c", 5)));
        Assert.True(CallQuiet.Allows(new IslandRequest(IslandKind.Notification, 2, "n:reminder|x|y", 5)));
        Assert.False(CallQuiet.Allows(new IslandRequest(IslandKind.Notification, 2, "n:toast|x|y", 5)));
        Assert.False(CallQuiet.Allows(new IslandRequest(IslandKind.Track, 1, "t", 5)));
        Assert.False(CallQuiet.Allows(new IslandRequest(IslandKind.Football, 3, "goal", 5)));
        Assert.True(CallQuiet.Allows(new IslandRequest(IslandKind.Battery, 4, "b", 5)));
    }
}

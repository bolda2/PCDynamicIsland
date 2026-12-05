using System.Collections.Generic;
using System;
using System.Linq;
using PCDynamicIsland.Core;
using Xunit;

namespace PCDynamicIsland.Tests;

// Island IQ, Smart Awareness, notification types, appointments in messages, secret moves, screen adaptation and motion personality.
public class IslandIQTests
{
    private static IslandRequest Msg(string app, string text = "hi", int pri = 2) =>
        new(IslandKind.Notification, pri, $"n:{app}|{text}|", 6, app, text);

    private static void Teach(IslandIQ iq, IslandRequest r, bool engaged, int times, double dwell = 4, int action = 0)
    {
        for (int i = 0; i < times; i++) iq.Learn(r, engaged, dwell, action, DateTime.UtcNow);
    }

    [Fact]
    public void New_sources_show_normally_while_it_learns()
    {
        var d = new IslandIQ().Decide(Msg("WhatsApp"), ActivityMode.Normal, false, false);
        Assert.Equal(IQAction.Show, d.Action);
        Assert.Equal("learning", d.Reason);
    }

    [Fact]
    public void Apps_you_ignore_shrink_to_a_glance_then_to_a_silent_drop()
    {
        var iq = new IslandIQ(); var r = Msg("Telegram");
        Teach(iq, r, false, 6);
        Assert.Equal(IQAction.Glance, iq.Decide(r, ActivityMode.Normal, false, false).Action);
        Teach(iq, r, false, 6);
        Assert.Equal(IQAction.Drop, iq.Decide(r, ActivityMode.Normal, false, false).Action);
        // another app is untouched
        Assert.Equal(IQAction.Show, iq.Decide(Msg("WhatsApp"), ActivityMode.Normal, false, false).Action);
    }

    [Fact]
    public void Apps_you_open_stay_and_their_time_follows_how_long_you_look()
    {
        var iq = new IslandIQ(); var r = Msg("WhatsApp");
        Teach(iq, r, true, 8, dwell: 10);
        var d = iq.Decide(r, ActivityMode.Normal, false, false);
        Assert.Equal(IQAction.Show, d.Action);
        Assert.True(d.Seconds > r.Seconds, $"stays longer: {d.Seconds}");
        Assert.True(d.Seconds <= r.Seconds * 1.6);
    }

    [Fact]
    public void Urgent_things_are_never_learned_away()
    {
        var iq = new IslandIQ();
        var rem = Msg("reminder", "Stand-up");
        Teach(iq, rem, false, 20);
        Assert.Empty(iq.Stats);
        Assert.Equal(IQAction.Show, iq.Decide(rem, ActivityMode.Gaming, false, true).Action);
        Assert.Equal(IQAction.Show, iq.Decide(Msg("Anything", pri: 3), ActivityMode.Gaming, false, false).Action);
    }

    [Fact]
    public void The_situation_decides_first()
    {
        var iq = new IslandIQ(); var r = Msg("Discord");
        Assert.Equal(IQAction.Drop, iq.Decide(r, ActivityMode.Gaming, false, false).Action);
        Assert.Equal(IQAction.Glance, iq.Decide(r, ActivityMode.Watching, false, false).Action);
        Assert.Equal(IQAction.Defer, iq.Decide(r, ActivityMode.Work, typingNow: true, false).Action);
        Assert.Equal(IQAction.Show, iq.Decide(r, ActivityMode.Work, typingNow: false, false).Action);
        Assert.Equal(IQAction.Glance, iq.Decide(r, ActivityMode.Normal, false, quietHour: true).Action);
    }

    [Fact]
    public void The_button_you_always_use_comes_first()
    {
        var iq = new IslandIQ();
        var r = new IslandRequest(IslandKind.Shelf, 2, "dl:x.zip", 9, "x.zip", Action1: "Open", Action2: "Show");
        Assert.False(iq.Decide(r, ActivityMode.Normal, false, false).SwapActions);
        Teach(iq, r, true, 5, action: 2);
        Assert.True(iq.Decide(r, ActivityMode.Normal, false, false).SwapActions);
    }

    [Fact]
    public void What_it_learned_survives_a_restart_and_can_be_explained_and_reset()
    {
        var iq = new IslandIQ();
        Teach(iq, Msg("Telegram"), false, 10);
        Teach(iq, Msg("WhatsApp"), true, 6);
        var back = IslandIQ.FromJson(iq.ToJson());
        Assert.Equal(IQAction.Drop, back.Decide(Msg("Telegram"), ActivityMode.Normal, false, false).Action);
        var lines = back.Explain();
        Assert.Contains(lines, l => l.StartsWith("Telegram · icon only"));
        Assert.Contains(lines, l => l.StartsWith("WhatsApp · opens"));
        back.Reset();
        Assert.Empty(back.Stats);
        Assert.Empty(IslandIQ.FromJson("not json").Stats);
    }

    [Fact]
    public void Sources_group_by_app_and_card_type()
    {
        Assert.Equal("n:WhatsApp", IslandIQ.Source(Msg("WhatsApp", "a")));
        Assert.Equal("n:WhatsApp", IslandIQ.Source(Msg("WhatsApp", "b")));
        Assert.Equal("Shelf:dl", IslandIQ.Source(new IslandRequest(IslandKind.Shelf, 2, "dl:C:/x.zip", 9)));
    }

    [Fact]
    public void Manager_follows_the_brain_and_reports_what_you_did()
    {
        Sta.Run(() =>
        {
            var p = new FakePresenter(); var m = new SmartExpansionManager(T.Settings(), p);
            IQDecision? next = null;
            m.Brain = _ => next;
            IslandRequest? dropped = null; m.Dropped = r => dropped = r;
            (IslandRequest R, bool Engaged, int Action)? learned = null;
            m.Learned = (r, e, _, a) => learned = (r, e, a);

            next = new IQDecision(IQAction.Drop, 0, false, "x");
            m.Submit(T.Req(IslandKind.Notification, 2, "n:Telegram|a"));
            Assert.NotNull(dropped); Assert.Empty(p.Presented);

            next = new IQDecision(IQAction.Glance, 3, false, "x");
            m.Submit(T.Req(IslandKind.Notification, 2, "n:Mido|b"));
            Assert.Equal(IslandShape.Mini, p.Presented.Last().Shape);
            Assert.Equal(3, p.Presented.Last().Seconds);
            m.OnAutoTimerElapsed();
            Assert.False(learned!.Value.Engaged);              // timed out untouched

            next = new IQDecision(IQAction.Show, 8, false, "x");
            m.Submit(T.Req(IslandKind.Notification, 2, "n:WhatsApp|c"));
            m.NoteAction(1);
            m.OnAutoTimerElapsed();
            Assert.True(learned!.Value.Engaged);
            Assert.Equal(1, learned.Value.Action);
        });
    }

    [Fact]
    public void Deferred_cards_come_out_when_you_pause_typing()
    {
        Sta.Run(() =>
        {
            var p = new FakePresenter(); var m = new SmartExpansionManager(T.Settings(), p);
            bool typing = true;
            m.Brain = _ => typing ? new IQDecision(IQAction.Defer, 5, false, "typing") : null;
            m.StillBusy = () => typing;
            m.Submit(T.Req(IslandKind.Notification, 2, "n:Slack|a"));
            Assert.Empty(p.Presented);
            Assert.Equal(1, m.DeferredCount);
            m.ReleaseDeferred(false);
            Assert.Empty(p.Presented);                          // still typing
            typing = false;
            m.ReleaseDeferred(false);
            Assert.Single(p.Presented);
            Assert.Equal(0, m.DeferredCount);
        });
    }

    [Theory]
    [InlineData("VALORANT-Win64-Shipping", false, 0, ActivityMode.Gaming)]
    [InlineData("vlc", false, 0, ActivityMode.Watching)]
    [InlineData("Code", false, 3, ActivityMode.Work)]
    [InlineData("Code", false, 300, ActivityMode.Normal)]          // VS Code open but you're away from it
    [InlineData("chrome", true, 0, ActivityMode.Meeting)]
    [InlineData("explorer", false, 0, ActivityMode.Normal)]
    public void Knows_what_you_are_doing(string process, bool onCall, double idle, ActivityMode expected) =>
        Assert.Equal(expected, Awareness.Classify(process, onCall, idle));

    [Fact]
    public void Each_mode_has_its_own_pill_style_and_light()
    {
        Assert.Equal(CompactStyle.Neon, Awareness.StyleFor(ActivityMode.Gaming));
        Assert.Null(Awareness.StyleFor(ActivityMode.Normal));
        Assert.NotEqual(0u, SmartGlow.ActivityArgb(ActivityMode.Work));
        Assert.Equal(0u, SmartGlow.ActivityArgb(ActivityMode.Normal));
    }

    [Theory]
    [InlineData("WhatsApp", "Omar", "are you coming", NoticeType.Message, "drop")]
    [InlineData("Outlook", "Sara", "Report attached", NoticeType.Mail, "slide")]
    [InlineData("reminder", "Reminder", "Stand-up", NoticeType.Calendar, "swing")]
    [InlineData("Windows Security", "Threat blocked", "A file was removed", NoticeType.Warning, "shake")]
    [InlineData("Steam", "Download complete", "Elden Ring is ready", NoticeType.Success, "check")]
    [InlineData("Instagram", "sara", "liked your photo", NoticeType.Social, "pop")]
    public void Notifications_get_their_own_look_and_entrance(string app, string title, string msg, NoticeType type, string motion)
    {
        Assert.Equal(type, NoticeTypes.Classify(app, title, msg));
        Assert.Equal(motion, NoticeTypes.Look(type).Motion);
    }

    // Wednesday 3 December 2026, 14:00
    private static readonly DateTime Now = new(2026, 12, 2, 14, 0, 0);

    [Theory]
    [InlineData("see you tomorrow at 8pm", 2026, 12, 3, 20, 0)]
    [InlineData("meeting tomorrow at 10am", 2026, 12, 3, 10, 0)]
    [InlineData("Friday 18:30 at the club", 2026, 12, 4, 18, 30)]
    [InlineData("نتقابل بكرة الساعة 8 بالليل", 2026, 12, 3, 20, 0)]
    [InlineData("الخميس الساعة ٩ الصبح", 2026, 12, 3, 9, 0)]
    [InlineData("call at 5", 2026, 12, 2, 17, 0)]
    [InlineData("tonight at 9", 2026, 12, 2, 21, 0)]
    public void Finds_appointments_in_messages(string text, int y, int mo, int d, int h, int mi)
    {
        var a = AppointmentParser.Find(text, Now);
        Assert.NotNull(a);
        Assert.Equal(new DateTime(y, mo, d, h, mi, 0), a!.Start);
    }

    [Theory]
    [InlineData("see you tomorrow")]
    [InlineData("it costs 25 pounds")]
    [InlineData("I scored 3 goals")]
    [InlineData("الكتاب ب 5 مرات")]
    [InlineData("")]
    public void Ignores_messages_without_a_real_time(string text) => Assert.Null(AppointmentParser.Find(text, Now));

    [Fact]
    public void Calendar_file_has_the_event_and_a_reminder()
    {
        var a = new Appointment(new DateTime(2026, 12, 3, 20, 0, 0, DateTimeKind.Local), "x", "tomorrow 8pm");
        string ics = AppointmentParser.Ics(a, "Omar: dinner, 8pm", "line1\nline2", new DateTime(2026, 12, 2, 12, 0, 0, DateTimeKind.Utc));
        Assert.Contains("BEGIN:VEVENT", ics);
        Assert.Contains("SUMMARY:Omar: dinner\\, 8pm", ics);
        Assert.Contains("DESCRIPTION:line1\\nline2", ics);
        Assert.Contains("TRIGGER:-PT15M", ics);
        Assert.Contains("DTSTART:" + a.Start.ToUniversalTime().ToString("yyyyMMdd'T'HHmmss'Z'"), ics);
    }

    [Fact]
    public void Secret_moves()
    {
        var s = new SecretMoves(); var t = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal(SecretMove.None, s.Click(t));
        Assert.Equal(SecretMove.None, s.Click(t.AddMilliseconds(150)));
        Assert.Equal(SecretMove.Jelly, s.Click(t.AddMilliseconds(300)));
        Assert.Equal(SecretMove.None, s.Click(t.AddSeconds(5)));          // slow clicks don't count
        var w = new SecretMoves();
        for (int i = 0; i < 6; i++) Assert.Equal(SecretMove.None, w.Wheel(t.AddMilliseconds(i * 100)));
        Assert.Equal(SecretMove.Rainbow, w.Wheel(t.AddMilliseconds(650)));
        Assert.True(SecretMoves.IsMidnight(new DateTime(2026, 1, 2, 0, 0, 20), null));
        Assert.False(SecretMoves.IsMidnight(new DateTime(2026, 1, 2, 0, 0, 20), new DateTime(2026, 1, 2)));
        var (x, y) = SecretMoves.Look(100, 0, 2.6);
        Assert.Equal(2.6, x, 3); Assert.Equal(0, y, 3);
        Assert.Equal((0.0, 0.0), SecretMoves.Look(0, 0, 2.6));
    }

    [Theory]
    [InlineData(60, true, false, 60)]
    [InlineData(144, true, false, 120)]
    [InlineData(165, true, true, 60)]       // on battery
    [InlineData(144, false, false, 60)]
    [InlineData(50, true, false, 50)]
    [InlineData(0, true, false, 60)]
    public void Frame_rate_follows_the_screen(int hz, bool match, bool saving, int fps) => Assert.Equal(fps, ScreenAdapt.TargetFps(hz, match, saving));

    [Fact]
    public void Glow_is_softer_on_a_dim_screen_and_at_night_and_warmer_at_night()
    {
        Assert.Equal(1, ScreenAdapt.GlowStrength(100, false));
        Assert.True(ScreenAdapt.GlowStrength(10, false) < 0.6);
        Assert.True(ScreenAdapt.GlowStrength(100, true) < 1);
        Assert.True(ScreenAdapt.Warm(0x0A, 0x84, 0xFF, true).B < 0xFF);
        Assert.Equal(((byte)1, (byte)2, (byte)3), ScreenAdapt.Warm(1, 2, 3, false));
    }

    [Fact]
    public void Makes_way_only_when_dragging_across_or_holding_ctrl()
    {
        Assert.True(ScreenAdapt.MakeWay(true, true, pressedOutside: true, false));
        Assert.False(ScreenAdapt.MakeWay(true, true, pressedOutside: false, false));    // pressing on the island itself = click / drag it
        Assert.True(ScreenAdapt.MakeWay(true, false, false, ctrl: true));
        Assert.False(ScreenAdapt.MakeWay(false, true, true, true));
    }

    [Fact]
    public void Every_activity_moves_its_own_way()
    {
        Assert.Equal(MotionPersonality.Fluid, Personality.For(null, media: true, notice: false));
        Assert.Equal(MotionPersonality.Pop, Personality.For(null, false, notice: true));
        Assert.Equal(MotionPersonality.Calm, Personality.For(IslandKind.Battery, false, false));
        Assert.Equal(MotionPersonality.Progress, Personality.For(IslandKind.Shelf, false, false));
        var calm = Personality.Spring(MotionPersonality.Calm, true)!.Value; var pop = Personality.Spring(MotionPersonality.Pop, true)!.Value;
        Assert.True(SpringMotion.Overshoot(calm.Damping) < 0.01, "charging barely bounces");
        Assert.True(SpringMotion.Overshoot(pop.Damping) > 0.05, "notifications pop");
        Assert.Null(Personality.Spring(MotionPersonality.Default, true));
    }
}

public class LiveTickerTests
{
    private static FootballMatch M(string id, string league, string home, string tag, string clock = "67'", string state = "in", string status = "STATUS_IN_PROGRESS") =>
        new(id, league, home, tag, 0xFFFF0000, 1, "Other " + id, "O" + id, 0xFF0000FF, 0, state, status, clock, "", new DateTime(2026, 12, 6, 15, 0, 0, DateTimeKind.Utc),
            Array.Empty<GoalInfo>(), Array.Empty<CardInfo>());

    [Fact]
    public void My_match_first_then_every_other_live_match_of_my_leagues()
    {
        var all = new[] { M("1", "eng.1", "Arsenal", "ARS"), M("2", "eng.1", "Liverpool", "LIV"), M("3", "esp.1", "Barcelona", "BAR"), M("4", "eng.1", "Chelsea", "CHE", state: "post") };
        var l = LiveTicker.Lineup(all, new[] { "esp.1", "eng.1" }, "Liverpool");
        Assert.Equal(new[] { "2", "3", "1" }, l.Select(m => m.Id));
        // no team of mine live: all live matches, in the leagues' order (LaLiga's match isn't left out while the Premier League plays)
        Assert.Equal(new[] { "1", "2", "3" }, LiveTicker.Lineup(all, new[] { "eng.1", "esp.1" }, "").Select(m => m.Id));
        Assert.Empty(LiveTicker.Lineup(new[] { all[3] }, new[] { "eng.1" }, ""));
    }

    [Fact]
    public void Matches_take_turns_and_mine_gets_two()
    {
        var t = new DateTime(2026, 12, 6, 15, 0, 0, DateTimeKind.Utc);
        var seen = Enumerable.Range(0, 4).Select(i => LiveTicker.Index(3, true, t.AddSeconds(i * LiveTicker.SlotSeconds))).ToList();
        Assert.Equal(2, seen.Count(x => x == 0));
        Assert.Contains(1, seen); Assert.Contains(2, seen);
        Assert.Equal(0, LiveTicker.Index(1, false, t));
    }

    [Theory]
    [InlineData("67'", 0, "67'")]
    [InlineData("67'", 2.5, "69'")]
    [InlineData("44'", 5, "45'")]           // stoppage time comes from the feed
    [InlineData("88'", 10, "90'")]
    [InlineData("45'+2'", 3, "45'+2'")]
    public void The_minute_ticks_between_polls(string clock, double minutes, string expected) =>
        Assert.Equal(expected, LiveTicker.Clock(M("1", "eng.1", "A", "A", clock), TimeSpan.FromMinutes(minutes)));

    [Fact]
    public void Half_time_and_text()
    {
        Assert.Equal("HT", LiveTicker.Clock(M("1", "eng.1", "A", "A", "45'", status: "STATUS_HALFTIME"), TimeSpan.FromMinutes(3)));
        Assert.Equal("LIV 1-0 O9 67'", LiveTicker.Text(M("9", "eng.1", "Liverpool", "LIV"), TimeSpan.Zero));
    }
}

public class ThemeAndSkinTests
{
    [Fact]
    public void Themes_resolve_and_follow_windows()
    {
        Assert.Equal("Sand", UiThemes.Resolve(UiThemes.FollowWindows, windowsLight: true).Name);
        Assert.Equal("Ember", UiThemes.Resolve(UiThemes.FollowWindows, windowsLight: false).Name);
        Assert.Equal("Aurora Glass", UiThemes.Resolve("aurora glass", false).Name);
        Assert.Equal("Ember", UiThemes.Resolve("nonsense", false).Name);
        Assert.Equal(5, UiThemes.Names.Count);
        Assert.False(UiThemes.Sand.Dark);
        Assert.True(UiThemes.Aurora.Glass);
    }

    [Fact]
    public void Text_is_readable_on_every_theme()
    {
        static double L(uint c) { double r = (c >> 16 & 0xFF) / 255.0, g = (c >> 8 & 0xFF) / 255.0, b = (c & 0xFF) / 255.0; return 0.2126 * r + 0.7152 * g + 0.0722 * b; }
        foreach (var p in UiThemes.All.Where(p => !p.Glass))
            Assert.True(Math.Abs(L(p.Text) - L(p.Window)) > 0.6, p.Name);
    }

    [Fact]
    public void Mix_and_hex()
    {
        Assert.Equal(0xFF808080u, UiThemes.Mix(0xFF000000, 0xFFFFFFFF, 0.5));
        Assert.Equal("#FF5AC8FA", UiThemes.Hex(0xFF5AC8FA));
    }

    [Fact]
    public void Skins_resolve_from_the_setting_and_pair_with_themes()
    {
        Assert.Equal(IslandSkin.Classic, IslandSkins.Resolve(0, UiThemes.Ember));
        Assert.Equal(IslandSkin.Mocha, IslandSkins.Resolve(1, UiThemes.Ember));
        Assert.Equal(IslandSkin.NordFrost, IslandSkins.Resolve(1, UiThemes.Sand));
        Assert.Equal(IslandSkin.NeoGlass, IslandSkins.Resolve(2, UiThemes.Sand));
        Assert.Equal(IslandSkin.Mocha, IslandSkins.Resolve(5, UiThemes.Sand));
        Assert.Equal(IslandSkin.TechMinimal, IslandSkins.Resolve(6, UiThemes.Sand));
        Assert.Equal(IslandSkin.TechMinimal, IslandSkins.Resolve(99, UiThemes.Sand));
        Assert.Equal(IslandSkin.TechMinimal, IslandSkins.Resolve(1, UiThemes.Midnight));
        Assert.True(IslandSkins.Specs[IslandSkin.NordFrost].Light);
        Assert.True(IslandSkins.Specs[IslandSkin.TechMinimal].Ticks);
        Assert.Equal(7, IslandSkins.Names.Count);
        Assert.Equal("Tech Minimalist", IslandSkins.Names[6]);
    }

    [Fact]
    public void Wave_swells_in_the_middle_and_follows_the_music()
    {
        var loud = new float[] { 1, 1, 1, 1 }; var quiet = new float[] { 0, 0, 0, 0 };
        double mid = IslandSkins.Height(0.5, loud, 0.3, 0), edge = IslandSkins.Height(0.02, loud, 0.3, 0);
        Assert.True(mid > edge * 3);
        Assert.True(IslandSkins.Height(0.5, loud, 0.3, 0) > IslandSkins.Height(0.5, quiet, 0.3, 0));
        Assert.InRange(IslandSkins.Height(0.5, loud, 1.7, 2), 0, 1);
    }
}

public class ControlCenterTests
{
    [Theory]
    [InlineData(2, 40, false, true)]     // top island pulled down
    [InlineData(2, -40, true, true)]     // bottom island pulled up
    [InlineData(40, 10, false, false)]   // sideways = moving the island
    [InlineData(0, -40, false, false)]   // away from the screen
    [InlineData(0, 4, false, false)]     // too small
    public void Recognises_the_pull(double dx, double dy, bool bottom, bool pull) => Assert.Equal(pull, ControlCenter.IsPull(dx, dy, bottom));

    [Fact]
    public void Rubber_band_stretch_and_threshold()
    {
        Assert.Equal(0, ControlCenter.Stretch(-5));
        Assert.True(ControlCenter.Stretch(20) < ControlCenter.Stretch(60));
        Assert.True(ControlCenter.Stretch(1000) <= 0.55);
        Assert.True(ControlCenter.Stretch(ControlCenter.OpenAt) > 0.1, "visible stretch by the time it opens");
    }

    [Fact]
    public void Glyphs_labels_and_wheel()
    {
        Assert.Equal("", ControlCenter.VolumeGlyph(0.5, true));
        Assert.Equal("", ControlCenter.VolumeGlyph(0.9, false));
        Assert.Equal("Not available", ControlCenter.RadioLabel(null, "x", "Wi-Fi"));
        Assert.Equal("Off", ControlCenter.RadioLabel(false, "Home", "Wi-Fi"));
        Assert.Equal("Home", ControlCenter.RadioLabel(true, "Home", "Wi-Fi"));
        Assert.Equal("Wi-Fi", ControlCenter.RadioLabel(true, "", "Wi-Fi"));
        Assert.Equal(1, ControlCenter.Wheel(0.98, 120));
        Assert.Equal(0.45, ControlCenter.Wheel(0.5, -120), 3);
    }
}

public class SmoothnessTests
{
    [Fact]
    public void Older_settings_move_to_the_steady_60_fps_once()
    {
        string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pcdi-fps-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(dir);
        string f = System.IO.Path.Combine(dir, "settings.json");
        System.IO.File.WriteAllText(f, "{ \"Position\": 0, \"QuietSize\": true, \"UpdateAutoInstall\": true, \"MatchRefreshRate\": true }");
        Assert.False(AppSettings.Load(f).MatchRefreshRate);
        // once migrated, the user's own choice is kept
        System.IO.File.WriteAllText(f, "{ \"Position\": 0, \"QuietSize\": true, \"UpdateAutoInstall\": true, \"MatchRefreshRate\": true, \"Fps60Default\": true }");
        Assert.True(AppSettings.Load(f).MatchRefreshRate);
        Assert.False(new AppSettings().MatchRefreshRate);
        System.IO.Directory.Delete(dir, true);
    }
}

public class GameAndTeamTests
{
    [Fact]
    public void Game_report_only_says_what_was_measured()
    {
        var t0 = new DateTime(2026, 12, 4, 20, 0, 0, DateTimeKind.Utc);
        var s = new GameStats("VALORANT", t0);
        Assert.Empty(s.Report(t0.AddHours(1), false));
        s.AddPing(20); s.AddPing(40); s.AddPing(null);
        s.AddTemps(70, 65); s.AddTemps(78, 999);
        s.AddGpuLoad(80); s.AddGpuLoad(90);
        var r = s.Report(t0.AddMinutes(102), boosted: true);
        Assert.Contains(r, l => l.Contains("30 ms") && l.Contains("worst 40") && l.Contains("1 lost"));
        Assert.Contains(r, l => l.Contains("CPU 78°") && l.Contains("GPU 65°"));
        Assert.Contains(r, l => l.Contains("85%"));
        Assert.Contains(r, l => l.Contains("restored"));
        Assert.Equal("VALORANT · 1h 42m", s.Headline(t0.AddMinutes(102)));
    }

    [Fact]
    public void Games_heat_chip_and_power_plans()
    {
        Assert.Equal("VALORANT", GameCenter.Name("VALORANT-Win64-Shipping"));
        Assert.Equal("VALORANT-Win64-Shipping", GameCenter.RunningGame(new[] { "explorer", "VALORANT-Win64-Shipping", "Discord" }));
        Assert.Null(GameCenter.RunningGame(new[] { "explorer", "chrome" }));
        Assert.True(GameCenter.TooHot(null, 86)); Assert.False(GameCenter.TooHot(80, 80));
        Assert.Equal("🎮 1:12h · 64° · 24 ms", GameCenter.Chip(TimeSpan.FromMinutes(72), 64.2, 23.8));
        Assert.Equal("🎮 5m", GameCenter.Chip(TimeSpan.FromMinutes(5), null, null));
        Assert.Equal("381b4222-f694-41f0-9685-ff5bb260df2e", GameCenter.ParseScheme("Power Scheme GUID: 381b4222-f694-41f0-9685-ff5bb260df2e  (Balanced)"));
        Assert.Null(GameCenter.ParseScheme("nothing here"));
    }

    [Fact]
    public void Only_non_essential_heavy_apps_are_offered()
    {
        long mb = 1L << 20;
        var h = GameCenter.HeavyApps(new[] { ("brave", 900 * mb), ("brave", 700 * mb), ("Discord", 900 * mb), ("chrome", 300 * mb), ("VALORANT-Win64-Shipping", 4000 * mb), ("code", 600 * mb) });
        Assert.Equal(new[] { "brave", "code" }, h.Select(x => x.Name));
        Assert.Equal("1.6 GB", GameCenter.Size(1600 * mb));
    }

    private const string Schedule = """
    {"season":{"name":"2026-27 LALIGA"},"events":[
      {"id":"2","date":"2026-12-13T20:00Z","seasonType":{"abbreviation":"LALIGA"},"competitions":[{"status":{"type":{"state":"pre"}},"venue":{"fullName":"Santiago Bernabéu"},
        "competitors":[{"homeAway":"home","team":{"id":"86","abbreviation":"RMA","shortDisplayName":"Real Madrid"}},{"homeAway":"away","team":{"id":"97","abbreviation":"OSA","shortDisplayName":"Osasuna"}}]}]},
      {"id":"1","date":"2026-12-06T15:15Z","competitions":[{"status":{"type":{"state":"pre"}},"venue":{"fullName":"San Mamés"},
        "competitors":[{"homeAway":"home","team":{"id":"93","abbreviation":"ATH","shortDisplayName":"Athletic"}},{"homeAway":"away","team":{"id":"86","abbreviation":"RMA","shortDisplayName":"Real Madrid"}}]}]},
      {"id":"0","date":"2026-08-22T19:30Z","competitions":[{"status":{"type":{"state":"post"}},
        "competitors":[{"homeAway":"home","team":{"id":"88","abbreviation":"ESP"},"score":{"value":1.0}},{"homeAway":"away","team":{"id":"86","abbreviation":"RMA"},"score":{"value":2.0}}]}]}
    ]}
    """;

    [Fact]
    public void Parses_the_season_and_merges_it()
    {
        var f = TeamCenter.ParseSchedule(Schedule, "esp.1");
        Assert.Equal(3, f.Count);
        Assert.Equal(2, f[2].AwayScore); Assert.Equal(-1, f[0].HomeScore);
        var now = new DateTime(2026, 12, 4, 0, 0, 0, DateTimeKind.Utc);
        var merged = TeamCenter.Merge(f.Concat(f), now);
        Assert.Equal(new[] { "1", "2" }, merged.Select(x => x.Id));
        Assert.Contains("Athletic (A)", TeamCenter.Line(merged[0], "RMA"));
        Assert.Contains("Osasuna (H)", TeamCenter.Line(merged[1], "RMA"));
        string ics = TeamCenter.SeasonIcs("Real Madrid", merged, now);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(ics, "BEGIN:VEVENT").Count);
        Assert.Contains("DTSTART:20261206T151500Z", ics);
        Assert.Contains("TRIGGER:-PT30M", ics);
        Assert.Contains("LOCATION:San Mamés", ics);
    }

    [Fact]
    public void Form_news_and_standing()
    {
        const string sum = """
        {"lastFiveGames":[{"team":{"abbreviation":"ATH"},"events":[{"gameResult":"L"}]},
          {"team":{"abbreviation":"RMA"},"events":[{"gameResult":"W"},{"gameResult":"W"},{"gameResult":"D"},{"gameResult":"L"},{"gameResult":"W"}]}],
         "news":{"articles":[{"headline":"Mbappé fit"},{"headline":"Mbappé fit"},{"headline":"Bellingham back"}]}}
        """;
        Assert.Equal("W L D W W", TeamCenter.FormText(TeamCenter.ParseForm(sum, "RMA")));
        Assert.Equal(new[] { "Mbappé fit", "Bellingham back" }, TeamCenter.ParseNews(sum));
        Assert.Empty(TeamCenter.ParseForm("{}", "RMA"));
        var rows = new List<TableRow> { new(1, "BAR", "Barcelona", 15, 36, 25, "83"), new(2, "RMA", "Real Madrid", 15, 34, 20, "86"), new(3, "ATM", "Atlético", 15, 30, 12, "1068") };
        Assert.Equal("2nd in LaLiga · 34 pts · 2 behind Barcelona", TeamCenter.Standing(rows, "86", "LaLiga"));
        Assert.Equal("1st in LaLiga · 36 pts · 2 ahead of Real Madrid", TeamCenter.Standing(rows, "83", "LaLiga"));
        var found = TeamCenter.FindInTables(new[] { ("esp.1", (IReadOnlyList<TableRow>)rows) }, "real madrid");
        Assert.Equal("86", found!.Value.TeamId);
        Assert.Null(TeamCenter.FindInTables(new[] { ("esp.1", (IReadOnlyList<TableRow>)rows) }, "liverpool"));
    }

    [Fact]
    public void Live_stats_card_shows_stats_right_away()
    {
        var m = new FootballMatch("9", "esp.1", "Real Madrid", "RMA", 0xFFFFFFFF, 1, "Athletic", "ATH", 0xFFEE2523, 0, "in", "STATUS_IN_PROGRESS", "55'", "", DateTime.UtcNow, Array.Empty<GoalInfo>(), Array.Empty<CardInfo>());
        var c = MoreCards.LiveStats(m, new[] { new MatchStat("Possession", 62, 38, true) });
        Assert.True(MatchViewLayout.HasStats(c.Match!));
        Assert.True(MatchViewLayout.FlipAt(c.Match!) < 1);
    }
}

public class NetHogTests
{
    [Fact]
    public void Spike_fires_once_on_the_second_high_sample_and_never_learns_the_spike()
    {
        var d = new PingSpikeDetector();
        foreach (var p in new double?[] { 22, 25, 24, 23, null }) Assert.False(d.Add(p));
        Assert.False(d.Add(140));             // first high sample: could be a blip
        Assert.True(d.Add(150));              // second: a spike
        Assert.False(d.Add(160));             // still the same spike: no second alert
        Assert.InRange(d.Usual!.Value, 22, 25);
        Assert.False(d.Add(30));
        Assert.False(d.Add(55)); Assert.False(d.Add(58));   // under 60 ms never counts
    }

    private static readonly HashSet<int> Wu = new() { 900 };

    [Fact]
    public void Blames_the_downloading_launcher_and_offers_to_pause_it()
    {
        var rates = new[] { (100, "steam", 9_000_000.0), (101, "brave", 800_000.0), (102, "VALORANT-Win64-Shipping", 50_000_000.0), (103, "MsMpEng", 20_000_000.0) };
        var v = NetHog.Decide(rates, Wu, "VALORANT-Win64-Shipping", @"C:\Riot Games\VALORANT\live\VALORANT.exe", 8_000_000, 2, 140, 24);
        Assert.Equal(HogKind.App, v.Kind);
        Assert.Equal("Steam", v.Name);
        Assert.True(v.CanPause);
        Assert.Equal(new[] { 100 }, v.Pids);
        var (title, sub) = NetHog.Describe(v);
        Assert.Equal("Steam is downloading · 8.0 MB/s", title);
        Assert.Contains("140 ms (usually 24)", sub);
    }

    [Fact]
    public void Never_pauses_the_launcher_the_game_needs()
    {
        var v = NetHog.Decide(new[] { (100, "steam", 9_000_000.0) }, Wu, "cs2", @"D:\SteamLibrary\steamapps\common\Counter-Strike Global Offensive\game\bin\win64\cs2.exe", 8_000_000, 2, 140, 24);
        Assert.Equal("Steam", v.Name);
        Assert.False(v.CanPause);
        Assert.Contains("game needs", v.WhyNot);
        Assert.True(NetHog.NeededByGame("riotclientservices", "VALORANT-Win64-Shipping", ""));
        Assert.False(NetHog.NeededByGame("steam", "VALORANT-Win64-Shipping", @"C:\Riot Games\VALORANT\VALORANT.exe"));
    }

    [Fact]
    public void Windows_update_browsers_and_disk_work()
    {
        var wu = NetHog.Decide(new[] { (900, "svchost", 6_000_000.0), (101, "brave", 700_000.0) }, Wu, "cs2", "", 6_000_000, 2, 120, 20);
        Assert.Equal(HogKind.WindowsUpdate, wu.Kind);
        Assert.False(wu.CanPause);
        var br = NetHog.Decide(new[] { (101, "brave", 5_000_000.0) }, Wu, "cs2", "", 5_000_000, 2, 120, 20);
        Assert.Equal("Brave", br.Name);
        Assert.False(br.CanPause);                 // you may be listening / watching in it
        // the disk being busy (Defender scan) is not "using the internet"
        var disk = NetHog.Decide(new[] { (5, "MsMpEng", 40_000_000.0) }, Wu, "cs2", "", 100_000, 3, 120, 20);
        Assert.Equal(HogKind.Internet, disk.Kind);
    }

    [Fact]
    public void Without_local_traffic_it_tells_home_network_from_internet()
    {
        var home = NetHog.Decide(Array.Empty<(int, string, double)>(), Wu, "cs2", "", 50_000, 45, 150, 25);
        Assert.Equal(HogKind.HomeNetwork, home.Kind);
        Assert.Contains("router answers slowly (45 ms)", NetHog.Describe(home).Sub);
        var net = NetHog.Decide(Array.Empty<(int, string, double)>(), Wu, "cs2", "", 50_000, 2, 150, 25);
        Assert.Equal(HogKind.Internet, net.Kind);
        Assert.Contains("game server", NetHog.Describe(net).Title);
        Assert.Equal(HogKind.HomeNetwork, NetHog.Decide(Array.Empty<(int, string, double)>(), Wu, "cs2", "", 0, null, 150, 25).Kind);
    }

    [Fact]
    public void Alerts_are_not_repeated_for_the_same_cause()
    {
        var v = new HogVerdict(HogKind.App, "steam", "Steam", 1, true, "", new[] { 1 });
        var t = new DateTime(2026, 12, 4, 20, 0, 0, DateTimeKind.Utc);
        Assert.True(NetHog.ShouldAlert(v, null, DateTime.MinValue, t));
        Assert.False(NetHog.ShouldAlert(v, NetHog.Key(v), t, t.AddMinutes(1)));
        Assert.True(NetHog.ShouldAlert(v, NetHog.Key(v), t, t.AddMinutes(5)));
        Assert.True(NetHog.ShouldAlert(v with { Process = "onedrive" }, NetHog.Key(v), t, t.AddMinutes(1)));
        Assert.Equal("12.5 MB/s", NetHog.Speed(12_500_000)); Assert.Equal("800 KB/s", NetHog.Speed(800_000));
    }

    [Fact]
    public void Reads_windows_data_usage_names()
    {
        Assert.Equal("steam", NetHog.ProcessFromAttribution(@"\device\harddiskvolume5\program files (x86)\steam\steam.exe", ""));
        Assert.Equal("ChatGPT", NetHog.ProcessFromAttribution("OpenAI.ChatGPT-Desktop_2p2nqsd0c76g0", "ChatGPT"));
        Assert.Equal("ChatGPT-Desktop", NetHog.ProcessFromAttribution("OpenAI.ChatGPT-Desktop_2p2nqsd0c76g0", ""));
        Assert.True(NetHog.KnownNetworkApp("steam")); Assert.False(NetHog.KnownNetworkApp("Gemini"));
        // Windows' own data usage has no process ids: its service host counts as Windows Update
        var v = NetHog.Decide(new[] { (0, "svchost", 5_000_000.0) }, new HashSet<int>(), "cs2", "", 5_000_000, 2, 120, 20);
        Assert.Equal(HogKind.WindowsUpdate, v.Kind);
    }
}

public class UsageRateTrackerTests
{
    [Fact]
    public void A_fresh_download_beats_a_long_video_stream()
    {
        var t = new UsageRateTracker(); var t0 = new DateTime(2026, 12, 4, 20, 0, 0, DateTimeKind.Utc);
        t.Add(new[] { ("brave", 900_000_000.0), ("curl", 0.0) }, t0);                    // baseline: Brave streamed a lot earlier
        Assert.Empty(t.Rates(t0));
        t.Add(new[] { ("brave", 905_000_000.0), ("curl", 0.0) }, t0.AddSeconds(10));
        t.Add(new[] { ("brave", 910_000_000.0), ("curl", 60_000_000.0) }, t0.AddSeconds(20));   // Windows wrote a batch for curl
        var r = t.Rates(t0.AddSeconds(20));
        Assert.Equal("curl", r[0].App);
        Assert.Equal(60_000_000 / 45.0, r[0].Rate, 1);
        // after the window, old growth no longer counts
        t.Add(new[] { ("brave", 910_000_000.0), ("curl", 60_000_000.0) }, t0.AddSeconds(80));
        Assert.Empty(t.Rates(t0.AddSeconds(80)));
    }
}

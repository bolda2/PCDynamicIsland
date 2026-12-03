using System;using System.Collections.Generic;using System.IO;using System.Linq;using System.Threading;using System.Windows.Media;using PCDynamicIsland.Core;using PCDynamicIsland.Modules;using PCDynamicIsland.Views;using Xunit;
namespace PCDynamicIsland.Tests;

public class SettingsTests
{
    private static string Tmp() => Path.Combine(Path.GetTempPath(), "pcdi-test-" + Guid.NewGuid().ToString("N"), "settings.json");

    [Fact]
    public void RoundTripsValues()
    {
        var path = Tmp();
        var s = AppSettings.Load(path);
        s.IslandScale = 1.25; s.SrcChrome = false; s.CustomAccentHex = "#ABCDEF"; s.FavoriteColors.Add("#112233"); s.FocusWorkMinutes = 50; s.VlcSecret = "pw";
        s.Save();
        var r = AppSettings.Load(path);
        Assert.Equal(1.25, r.IslandScale); Assert.False(r.SrcChrome); Assert.Equal("#ABCDEF", r.CustomAccentHex);
        Assert.Equal(new[] { "#112233" }, r.FavoriteColors.ToArray()); Assert.Equal(50, r.FocusWorkMinutes); Assert.Equal("pw", r.VlcSecret);
    }

    [Fact]
    public void MissingFileGivesDefaults()
    {
        var s = AppSettings.Load(Tmp());
        Assert.True(s.SrcSpotify); Assert.False(s.WeatherWidget); Assert.False(s.ClipboardPreview); Assert.Equal(25, s.FocusWorkMinutes);
    }

    [Fact]
    public void CorruptFileGivesDefaultsInsteadOfCrashing()
    {
        var path = Tmp(); Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, "{ not json");
        Assert.True(AppSettings.Load(path).SrcSpotify);
    }

    [Fact]
    public void OldFileWithoutNewFieldsKeepsDefaultsAndIgnoresUnknownFields()
    {
        var path = Tmp(); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{\"IslandScale\":1.1,\"SpotifyOnly\":true}");   // legacy setting no longer exists
        var s = AppSettings.Load(path);
        Assert.Equal(1.1, s.IslandScale); Assert.True(s.SrcBrave);
    }

    [Fact]
    public void CommitSavesAndNotifies()
    {
        var path = Tmp(); var s = AppSettings.Load(path); int n = 0; s.Changed += () => n++;
        s.AlwaysOnTop = false; s.Commit();
        Assert.Equal(1, n); Assert.False(AppSettings.Load(path).AlwaysOnTop);
    }
}


public class GamingModeTests
{
    private static NativeMethods.RECT R(int l, int t, int r, int b) => new() { Left = l, Top = t, Right = r, Bottom = b };

    [Fact] public void BorderlessFullscreenWindowIsDetected() =>
        Assert.True(FullscreenLogic.IsFullscreenWindow(R(0, 0, 1920, 1080), R(0, 0, 1920, 1080), 0x90000000L));

    [Fact] public void MaximizedWindowWithTitleBarIsNotFullscreen() =>      // e.g. taskbar auto-hide
        Assert.False(FullscreenLogic.IsFullscreenWindow(R(-8, -8, 1928, 1088), R(0, 0, 1920, 1080), NativeMethods.WS_CAPTION | 0x01000000L));

    [Fact] public void SmallerWindowIsNotFullscreen() =>
        Assert.False(FullscreenLogic.IsFullscreenWindow(R(100, 100, 900, 700), R(0, 0, 1920, 1080), 0));

    [Theory] [InlineData(2, true)] [InlineData(3, true)] [InlineData(4, true)] [InlineData(5, false)] [InlineData(1, false)] [InlineData(7, false)]
    public void NotificationStates(int state, bool busy) => Assert.Equal(busy, FullscreenLogic.IsBusyNotificationState(state));
}


public class NetworkTests
{
    [Fact]
    public void ComputesBytesPerSecond()
    {
        var c = new NetworkSpeedCalculator(); var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        Assert.Equal((0.0, 0.0), c.Update(1000, 500, t0));                         // first sample only primes the counters
        var (d, u) = c.Update(1000 + 2048, 500 + 1024, t0.AddSeconds(2));
        Assert.Equal(1024, d, 3); Assert.Equal(512, u, 3);
    }

    [Fact]
    public void CounterResetNeverGoesNegative()
    {
        var c = new NetworkSpeedCalculator(); var t0 = DateTime.UtcNow;
        c.Update(10_000, 10_000, t0);
        var (d, u) = c.Update(50, 50, t0.AddSeconds(1));    // adapter removed / counters reset
        Assert.Equal(0, d); Assert.Equal(0, u);
    }

    [Fact]
    public void VeryShortIntervalKeepsPreviousRate()
    {
        var c = new NetworkSpeedCalculator(); var t0 = DateTime.UtcNow;
        c.Update(0, 0, t0); var first = c.Update(1000, 1000, t0.AddSeconds(1));
        Assert.Equal(first, c.Update(999999, 999999, t0.AddSeconds(1).AddMilliseconds(10)));
    }

    [Theory]
    [InlineData(0.0, "0 B/s")] [InlineData(512.0, "512 B/s")] [InlineData(1536.0, "1.5 KB/s")] [InlineData(348160.0, "340 KB/s")]
    [InlineData(1258291.2, "1.2 MB/s")] [InlineData(-5.0, "0 B/s")] [InlineData(double.NaN, "0 B/s")]
    public void FormatsSpeeds(double bps, string expected) => Assert.Equal(expected, Formatters.Speed(bps));
}


public class FocusTimerTests
{
    private sealed class Clk { public DateTime Now = new(2026, 1, 1, 9, 0, 0, DateTimeKind.Utc); public Func<DateTime> F => () => Now; }

    private static (FocusTimerEngine e, Clk c) Make(bool auto = false, int sessions = 2)
    {
        var c = new Clk(); var e = new FocusTimerEngine { Clock = c.F };
        e.Configure(TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), sessions, auto);
        return (e, c);
    }

    [Fact]
    public void StartCountsDownAndCompletesIntoBreak()
    {
        var (e, c) = Make();
        e.Start();
        c.Now += TimeSpan.FromMinutes(10);
        Assert.Equal(TimeSpan.FromMinutes(15), e.Snapshot.Remaining);
        Assert.False(e.Tick(out _));
        c.Now += TimeSpan.FromMinutes(15);
        Assert.True(e.Tick(out var finished));
        Assert.Equal(FocusPhase.Work, finished);
        var s = e.Snapshot;
        Assert.Equal(FocusPhase.ShortBreak, s.Phase); Assert.Equal(FocusRun.Idle, s.Run); Assert.Equal(1, s.CompletedWork);
        Assert.False(e.Tick(out _));          // completes exactly once
    }

    [Fact]
    public void PauseFreezesAndResumeContinues()
    {
        var (e, c) = Make();
        e.Start(); c.Now += TimeSpan.FromMinutes(5);
        e.Pause(); c.Now += TimeSpan.FromHours(1);
        Assert.Equal(TimeSpan.FromMinutes(20), e.Snapshot.Remaining); Assert.Equal(FocusRun.Paused, e.Snapshot.Run);
        e.Resume(); c.Now += TimeSpan.FromMinutes(20);
        Assert.True(e.Tick(out _));
    }

    [Fact]
    public void StartWhilePausedResumes()
    {
        var (e, c) = Make();
        e.Start(); c.Now += TimeSpan.FromMinutes(1); e.Pause(); e.Start();
        Assert.Equal(FocusRun.Running, e.Snapshot.Run); Assert.Equal(TimeSpan.FromMinutes(24), e.Snapshot.Remaining);
    }

    [Fact]
    public void ResetReturnsToIdleFirstSession()
    {
        var (e, c) = Make();
        e.Start(); c.Now += TimeSpan.FromMinutes(26); e.Tick(out _);
        e.Reset();
        var s = e.Snapshot;
        Assert.Equal(FocusPhase.Work, s.Phase); Assert.Equal(FocusRun.Idle, s.Run); Assert.Equal(0, s.CompletedWork); Assert.Equal(TimeSpan.FromMinutes(25), s.Remaining);
    }

    [Fact]
    public void LongBreakAfterConfiguredNumberOfSessions()
    {
        var (e, c) = Make(sessions: 2);
        e.Start(); c.Now += TimeSpan.FromMinutes(25); e.Tick(out _);          // work 1 -> short break
        e.Start(); c.Now += TimeSpan.FromMinutes(5); e.Tick(out _);           // break -> work
        e.Start(); c.Now += TimeSpan.FromMinutes(25); e.Tick(out _);          // work 2 -> long break
        Assert.Equal(FocusPhase.LongBreak, e.Snapshot.Phase); Assert.Equal(TimeSpan.FromMinutes(15), e.Snapshot.Remaining);
    }

    [Fact]
    public void AutoStartKeepsRunningIntoNextPhase()
    {
        var (e, c) = Make(auto: true);
        e.Start(); c.Now += TimeSpan.FromMinutes(25); e.Tick(out _);
        Assert.Equal(FocusRun.Running, e.Snapshot.Run); Assert.Equal(FocusPhase.ShortBreak, e.Snapshot.Phase);
    }

    [Fact]
    public void ProgressFraction()
    {
        var (e, c) = Make();
        e.Start(); c.Now += TimeSpan.FromMinutes(5);
        Assert.Equal(0.2, e.Snapshot.Elapsed, 3);
    }

    [Fact]
    public void ClockFormatting()
    {
        Assert.Equal("24:13", Formatters.Clock(TimeSpan.FromSeconds(24 * 60 + 13)));
        Assert.Equal("1:05:00", Formatters.Clock(TimeSpan.FromMinutes(65)));
        Assert.Equal("00:00", Formatters.Clock(TimeSpan.FromSeconds(-3)));
    }
}


public class WidgetLogicTests
{
    private static BatterySnapshot B(int pct, bool plugged, bool charging = false) => new(true, pct, plugged, charging, null);

    [Fact]
    public void BatteryLowAndCriticalFireOncePerDischarge()
    {
        var t = new BatteryTracker();
        Assert.Equal("update", t.Update(B(50, false), 20));
        Assert.Equal("update", t.Update(B(21, false), 20));
        Assert.Equal("low", t.Update(B(20, false), 20));
        Assert.Equal("update", t.Update(B(19, false), 20));         // no repeat
        Assert.Equal("critical", t.Update(B(10, false), 20));
        Assert.Equal("update", t.Update(B(9, false), 20));
        Assert.Equal("plugged", t.Update(B(9, true, true), 20));    // plugging in resets
        Assert.Equal("unplugged", t.Update(B(40, false), 20));
        Assert.Equal("low", t.Update(B(18, false), 20));            // fires again in the next discharge
    }

    [Fact]
    public void BatteryStartingLowDoesNotPopUpImmediately()
    {
        var t = new BatteryTracker();
        Assert.Equal("update", t.Update(B(15, false), 20));
        Assert.Equal("update", t.Update(B(14, false), 20));
    }

    [Fact]
    public void NoBatteryNeverNotifies() =>
        Assert.Equal("update", new BatteryTracker().Update(new BatterySnapshot(false, 100, true, false, null), 20));

    [Theory]
    [InlineData(0, false, "\uEBA0")] [InlineData(4, false, "\uEBA0")] [InlineData(5, false, "\uEBA1")] [InlineData(55, false, "\uEBA6")]
    [InlineData(100, false, "\uEBAA")] [InlineData(100, true, "\uEBB5")] [InlineData(0, true, "\uEBAB")] [InlineData(250, false, "\uEBAA")]
    public void BatteryGlyphFollowsLevelAndChargingState(int pct, bool charging, string glyph) =>
        Assert.Equal(glyph, WidgetCards.BatteryGlyph(pct, charging));

    [Fact]
    public void BatteryCardUsesLevelGlyphAndNoBatteryUsesPowerGlyph()
    {
        var onBattery = WidgetCards.Battery(new BatterySnapshot(true, 42, false, false, null), "update");
        Assert.Equal("\uEBA4", onBattery.Glyph);
        var charging = WidgetCards.Battery(new BatterySnapshot(true, 42, true, true, null), "update");
        Assert.Equal("\uEBAF", charging.Glyph);
        Assert.Equal(WidgetCards.PowerGlyph, WidgetCards.Battery(new BatterySnapshot(false, 100, true, false, null), "update").Glyph);
    }

    [Theory]
    [InlineData("hunter2", false)]                      // short, 2 classes
    [InlineData("Tr0ub4dor&3xyz", true)]                // password-like
    [InlineData("ghp_abcdefghijklmnopqrstuvwxyz0123456789", true)]
    [InlineData("eyJhbGciOiJIUzI1NiJ9.e30.abc", true)]
    [InlineData("4111 1111 1111 1111", true)]           // Luhn-valid card number
    [InlineData("4111 1111 1111 1112", false)]
    [InlineData("-----BEGIN RSA PRIVATE KEY-----\nabc", true)]
    [InlineData("Meeting notes for Monday: bring the slides", false)]
    [InlineData("https://example.com/path?x=1", false)]
    [InlineData("", false)]
    public void ClipboardSensitivity(string text, bool sensitive) => Assert.Equal(sensitive, ClipboardClassifier.LooksSensitive(text));

    [Theory]
    [InlineData(0, true, "Clear sky")] [InlineData(0, false, "Clear night")] [InlineData(3, true, "Overcast")]
    [InlineData(63, true, "Rain")] [InlineData(75, true, "Snow")] [InlineData(95, true, "Thunderstorm")] [InlineData(999, true, "Unknown")]
    public void WeatherCodeText(int code, bool day, string text) => Assert.Equal(text, WeatherCodes.Describe(code, day).Text);

    [Fact]
    public void WeatherCardConvertsUnitsAndNeverFakesData()
    {
        Sta.Run(() =>
        {
            var w = new WeatherSnapshot(20, "Clear sky", "\u2600", "Paris", DateTime.UtcNow, true);
            Assert.Contains("68\u00B0F", WidgetCards.Weather(w, "", true).Title);
            Assert.Contains("20\u00B0C", WidgetCards.Weather(w, "", false).Title);
            var none = WidgetCards.Weather(null, "Can't reach the weather service", false);
            Assert.Equal("Weather unavailable", none.Title); Assert.Contains("reach", none.Subtitle);
        });
    }

    [Fact]
    public void ClipboardCardTruncatesAndOffersCopyAgain()
    {
        var card = WidgetCards.Clipboard(new string('x', 900), () => { });
        Assert.True(card.Body.Length <= 600); Assert.True(card.Expandable); Assert.Equal("Copy again", card.Action1); Assert.NotNull(card.OnAction1);
    }
}

public class MediaSelectionTests
{
    private static SessionCandidate C(string id, bool playing) => new(id, MediaSourceCatalog.Classify(id), playing);
    private static AppSettings S() => new();

    [Theory]
    [InlineData("Spotify.exe", MediaSource.Spotify)]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", MediaSource.Spotify)]
    [InlineData("Chrome", MediaSource.Chrome)]
    [InlineData("Chrome._crx_cinhimbnkkaeohfgghhklpknlkffjgod", MediaSource.YouTubeMusic)]   // YouTube Music PWA beats "chrome"
    [InlineData("com.github.th-ch.youtube-music", MediaSource.YouTubeMusic)]
    [InlineData("BraveSoftware.Brave-Browser", MediaSource.Brave)]
    [InlineData("VLC.exe", MediaSource.Vlc)]
    [InlineData("msedge", MediaSource.Other)]
    [InlineData("", MediaSource.Other)]
    public void ClassifiesSources(string aumid, MediaSource expected) => Assert.Equal(expected, MediaSourceCatalog.Classify(aumid));

    [Fact]
    public void DisabledSourcesAreIgnored()
    {
        var s = S(); s.SrcChrome = false;
        Assert.Null(MediaSessionSelector.Pick(new[] { C("Chrome", true) }, s, null, null));
        Assert.Equal("Spotify.exe", MediaSessionSelector.Pick(new[] { C("Chrome", true), C("Spotify.exe", false) }, s, null, null));
    }

    [Fact]
    public void OtherAppsAreOffByDefault()
    {
        Assert.Null(MediaSessionSelector.Pick(new[] { C("msedge", true) }, S(), null, null));
        var s = S(); s.SrcOther = true;
        Assert.Equal("msedge", MediaSessionSelector.Pick(new[] { C("msedge", true) }, s, null, null));
    }

    [Fact]
    public void DuplicateSessionsWithTheSameIdAreMerged()
    {
        var pick = MediaSessionSelector.Pick(new[] { C("Chrome", false), C("Chrome", true), C("Spotify.exe", false) }, S(), null, null);
        Assert.Equal("Chrome", pick);   // the merged Chrome entry is playing; paused Spotify does not win
    }

    [Fact]
    public void NewlyStartedSourceTakesOver()
    {
        var before = new HashSet<string> { "Spotify.exe" };
        var pick = MediaSessionSelector.Pick(new[] { C("Spotify.exe", true), C("Chrome", true) }, S(), "Spotify.exe", before);
        Assert.Equal("Chrome", pick);
    }

    [Fact]
    public void CurrentSourceIsKeptWhileItPlaysAndNothingNewStarts()
    {
        var before = new HashSet<string> { "Spotify.exe", "Chrome" };
        var pick = MediaSessionSelector.Pick(new[] { C("Spotify.exe", true), C("Chrome", true) }, S(), "Chrome", before);
        Assert.Equal("Chrome", pick);   // no flapping towards the higher-priority Spotify
    }

    [Fact]
    public void FallsBackToAPlayingSourceWhenCurrentPauses()
    {
        var before = new HashSet<string> { "Spotify.exe", "Chrome" };
        var pick = MediaSessionSelector.Pick(new[] { C("Spotify.exe", false), C("Chrome", true) }, S(), "Spotify.exe", before);
        Assert.Equal("Chrome", pick);
    }

    [Fact]
    public void PausedCurrentSessionIsKeptWhenNothingPlays()
    {
        var pick = MediaSessionSelector.Pick(new[] { C("Spotify.exe", false), C("Chrome", false) }, S(), "Chrome", new HashSet<string>());
        Assert.Equal("Chrome", pick);
    }

    [Fact]
    public void SimultaneousStartPrefersHigherPriority()
    {
        var pick = MediaSessionSelector.Pick(new[] { C("Chrome", true), C("VLC.exe", true), C("Spotify.exe", true) }, S(), null, new HashSet<string>());
        Assert.Equal("Spotify.exe", pick);
    }

    [Fact]
    public void NoSessionsGivesNull() => Assert.Null(MediaSessionSelector.Pick(Enumerable.Empty<SessionCandidate>(), S(), "x", null));
}


public class MediaArbiterTests
{
    private sealed class Ctl : IMediaControl
    {
        public int PlayPause, Next, Prev, Seek;
        public System.Threading.Tasks.Task PlayPauseAsync() { PlayPause++; return System.Threading.Tasks.Task.CompletedTask; }
        public System.Threading.Tasks.Task NextAsync() { Next++; return System.Threading.Tasks.Task.CompletedTask; }
        public System.Threading.Tasks.Task PreviousAsync() { Prev++; return System.Threading.Tasks.Task.CompletedTask; }
        public System.Threading.Tasks.Task SeekAsync(System.TimeSpan p) { Seek++; return System.Threading.Tasks.Task.CompletedTask; }
    }

    private static MediaInfo Info(string title, bool playing, MediaSource src = MediaSource.Other) =>
        new() { HasSession = true, Title = title, IsPlaying = playing, Status = playing ? "Playing" : "Paused", Source = src, Key = title };

    private static (EventBus bus, MediaArbiter arb, Ctl gsmtc, Ctl vlc, List<MediaInfo> shown, List<TrackStarted> started) Setup()
    {
        var bus = new EventBus(); var arb = new MediaArbiter(bus);
        var g = new Ctl(); var v = new Ctl();
        arb.Register("gsmtc", g); arb.Register("vlc", v);
        var shown = new List<MediaInfo>(); var started = new List<TrackStarted>();
        bus.Subscribe<MediaUpdated>(m => shown.Add(m.Info)); bus.Subscribe<TrackStarted>(t => started.Add(t));
        return (bus, arb, g, v, shown, started);
    }

    [Fact]
    public async System.Threading.Tasks.Task ControlsGoOnlyToTheActiveProvider()
    {
        var (bus, arb, g, v, _, _) = Setup();
        bus.Publish(new MediaSourceUpdate("gsmtc", Info("a", false, MediaSource.Spotify), true));
        bus.Publish(new MediaSourceUpdate("vlc", Info("b", true, MediaSource.Vlc), true));   // VLC just started playing -> active
        await arb.PlayPauseAsync(); await arb.NextAsync();
        Assert.Equal(0, g.PlayPause); Assert.Equal(1, v.PlayPause); Assert.Equal(1, v.Next);
        Assert.Equal("vlc", arb.ActiveProvider);
    }

    [Fact]
    public void VlcWebProviderIsIgnoredWhenGsmtcAlreadyReportsVlc()
    {
        var (bus, arb, _, _, shown, _) = Setup();
        bus.Publish(new MediaSourceUpdate("vlc", Info("web", true, MediaSource.Vlc), true));
        bus.Publish(new MediaSourceUpdate("gsmtc", Info("native", true, MediaSource.Vlc), true));
        Assert.Equal("gsmtc", arb.ActiveProvider);
        Assert.Equal("native", shown.Last().Title);
    }

    [Fact]
    public void ActiveSourceIsStickyWhileBothPlay()
    {
        var (bus, arb, _, _, _, _) = Setup();
        bus.Publish(new MediaSourceUpdate("gsmtc", Info("a", true, MediaSource.Spotify), true));
        bus.Publish(new MediaSourceUpdate("vlc", Info("b", true, MediaSource.Vlc), true));   // new -> takes over
        bus.Publish(new MediaSourceUpdate("gsmtc", Info("a2", true, MediaSource.Spotify), false)); // not new -> stays on vlc
        Assert.Equal("vlc", arb.ActiveProvider);
    }

    [Fact]
    public void DisconnectedSourceFallsBackToIdleOrOtherSource()
    {
        var (bus, arb, _, _, shown, _) = Setup();
        bus.Publish(new MediaSourceUpdate("gsmtc", Info("a", true, MediaSource.Spotify), true));
        bus.Publish(new MediaSourceUpdate("gsmtc", MediaInfo.Idle, false));
        Assert.Null(arb.ActiveProvider);
        Assert.False(shown.Last().HasSession);
    }

    [Fact]
    public void TrackStartedFiresOnTrackChangeOrSourceSwitchWhilePlaying()
    {
        var (bus, _, _, _, _, started) = Setup();
        bus.Publish(new MediaSourceUpdate("gsmtc", Info("a", true, MediaSource.Spotify), true));
        bus.Publish(new MediaSourceUpdate("gsmtc", Info("a", true, MediaSource.Spotify), false));
        Assert.Single(started);
        bus.Publish(new MediaSourceUpdate("gsmtc", Info("b", true, MediaSource.Spotify), true));
        Assert.Equal(2, started.Count);
    }
}

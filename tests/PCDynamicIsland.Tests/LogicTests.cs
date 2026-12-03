using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PCDynamicIsland.Core;
using PCDynamicIsland.Modules;
using Xunit;

namespace PCDynamicIsland.Tests;

public class DynamicThemeTests
{
    private static BitmapSource Solid(byte r, byte g, byte b, int size = 32)
    {
        var px = new byte[size * size * 4];
        for (int i = 0; i < px.Length; i += 4) { px[i] = b; px[i + 1] = g; px[i + 2] = r; px[i + 3] = 255; }
        var bmp = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, px, size * 4);
        bmp.Freeze();
        return bmp;
    }

    [Fact]
    public void SaturatedRedStaysRedAndReadable() => Sta.Run(() =>
    {
        var c = ColorExtractor.Extract(Solid(200, 20, 20), "red-test");
        Assert.True(c.R > c.G + 60 && c.R > c.B + 60, $"expected a red accent, got {c}");
        Assert.True(Math.Max(c.R, Math.Max(c.G, c.B)) >= 150, "accent must be bright enough on a black pill");
    });

    [Fact]
    public void BlueStaysBlue() => Sta.Run(() =>
    {
        var c = ColorExtractor.Extract(Solid(20, 40, 210), "blue-test");
        Assert.True(c.B > c.R + 60 && c.B > c.G + 40, $"expected a blue accent, got {c}");
    });

    [Fact]
    public void BlackArtworkGivesVisibleFallback() => Sta.Run(() =>
    {
        var c = ColorExtractor.Extract(Solid(0, 0, 0), "black-test");
        Assert.True(Math.Max(c.R, Math.Max(c.G, c.B)) >= 120, $"fallback accent must stay visible, got {c}");
    });

    [Fact]
    public void ResultIsCachedByKey() => Sta.Run(() =>
    {
        var a = ColorExtractor.Extract(Solid(200, 20, 20), "same-key");
        var b = ColorExtractor.Extract(Solid(20, 40, 210), "same-key");   // different pixels, same key -> cached colour
        Assert.Equal(a, b);
    });

    [Theory]
    [InlineData("#FF7A00", true)] [InlineData("ff7a00", true)] [InlineData("#80FF7A00", true)]
    [InlineData("#GGGGGG", false)] [InlineData("", false)] [InlineData("#12345", false)]
    public void HexParsing(string hex, bool ok) => Sta.Run(() => Assert.Equal(ok, ThemeService.TryParseHex(hex, out _)));

    [Fact]
    public void CustomThemeResolvesAndDynamicOverrides() => Sta.Run(() =>
    {
        var s = new AppSettings { ThemeName = ThemeService.CustomName, CustomAccentHex = "#112233", DynamicThemes = false };
        Assert.Equal(Color.FromRgb(0x11, 0x22, 0x33), ThemeService.Resolve(s, Color.FromRgb(1, 2, 3)));
        s.DynamicThemes = true;
        Assert.Equal(Color.FromRgb(1, 2, 3), ThemeService.Resolve(s, Color.FromRgb(1, 2, 3)));
        Assert.Equal(Color.FromRgb(0x11, 0x22, 0x33), ThemeService.Resolve(s, null));
    });
}

public class VolumeTests
{
    [Fact]
    public void PublishesOnlyRealChanges()
    {
        var bus = new EventBus(); var seen = new System.Collections.Generic.List<VolumeChanged>();
        bus.Subscribe<VolumeChanged>(v => seen.Add(v));
        var m = new VolumeModule();
        m.InitForTest(new IslandContext(bus, new AppSettings(), null!), "Speakers", 0.50, false);
        m.ProcessVolume(0.50, false);       // identical -> ignored
        m.ProcessVolume(0.5002, false);     // below threshold -> ignored
        m.ProcessVolume(0.60, false);
        m.ProcessVolume(0.60, true);        // mute toggle is a change
        Assert.Equal(2, seen.Count);
        Assert.Equal("Speakers", seen[0].Device);
        Assert.True(seen[1].Muted);
    }

    [Fact]
    public void DisposedModuleIsSilent()
    {
        var bus = new EventBus(); int n = 0; bus.Subscribe<VolumeChanged>(_ => n++);
        var m = new VolumeModule(); m.InitForTest(new IslandContext(bus, new AppSettings(), null!), "d", 0, false);
        m.Dispose(); m.ProcessVolume(0.9, false);
        Assert.Equal(0, n);
    }
}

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

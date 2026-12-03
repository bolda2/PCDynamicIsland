using System;
using System.Linq;
using PCDynamicIsland.Core;
using Xunit;

namespace PCDynamicIsland.Tests;

// Spring morph, rolling digits, the music spectrum, goal confetti, full-time stats and the headphones connect card.
public class MotionTests
{
    private static (double Peak, double End, double Time) RunSpring(double from, double to, double response, double damping)
    {
        double x = from, v = 0, peak = from, t = 0;
        while (t < 3 && !(t > 0.05 && SpringMotion.Settled(x, v, to)))
        {
            (x, v) = SpringMotion.Step(x, v, to, response, damping, 1 / 60.0);
            peak = Math.Max(peak, x); t += 1 / 60.0;
        }
        return (peak, x, t);
    }

    [Fact]
    public void Growing_spring_stretches_past_the_size_then_settles()
    {
        var p = SpringMotion.For(EntranceStyle.Spring, grow: true, reduced: false);
        var (peak, end, time) = RunSpring(84, 404, p.Response, p.Damping);
        Assert.True(peak > 404 + 5, $"expected a visible stretch, peak {peak}");
        Assert.True(peak < 404 * 1.1, $"stretch too big: {peak}");
        Assert.InRange(end, 403.5, 404.5);
        Assert.True(time < 1.2, $"took {time}s");
    }

    [Fact]
    public void Shrinking_and_reduced_springs_barely_overshoot()
    {
        var s = SpringMotion.For(EntranceStyle.Elastic, grow: false, reduced: false);
        Assert.True(SpringMotion.Overshoot(s.Damping) < 0.01);
        var r = SpringMotion.For(EntranceStyle.Elastic, grow: true, reduced: true);
        var (peak, end, _) = RunSpring(84, 300, r.Response, r.Damping);
        Assert.True(peak <= 300.5);
        Assert.InRange(end, 299.5, 300.5);
    }

    [Fact]
    public void Playful_looks_spring_more_than_calm_ones()
    {
        double Ov(EntranceStyle st) => SpringMotion.Overshoot(SpringMotion.For(st, true, false).Damping);
        Assert.True(Ov(EntranceStyle.Elastic) > Ov(EntranceStyle.Spring));
        Assert.True(Ov(EntranceStyle.Spring) > Ov(EntranceStyle.Rise));
    }

    [Fact]
    public void Spring_keeps_its_speed_when_the_target_changes()
    {
        double x = 84, v = 0;
        for (int i = 0; i < 8; i++) (x, v) = SpringMotion.Step(x, v, 400, 0.44, 0.7, 1 / 60.0);
        Assert.True(v > 100);
        var (x2, v2) = SpringMotion.Step(x, v, 120, 0.44, 0.7, 1 / 60.0);
        Assert.True(x2 > x, "momentum carries it on for a moment before it turns");
        Assert.True(v2 < v);
    }

    [Fact]
    public void Spring_is_stable_with_a_long_frame()
    {
        var (x, _) = SpringMotion.Step(84, 0, 404, 0.44, 0.7, 0.2);
        Assert.InRange(x, 84, 480);
    }

    [Theory]
    [InlineData("4:32", "4:31", new[] { 0, 0, 0, -1 })]      // countdown rolls down
    [InlineData("2-1", "3-1", new[] { 1, 0, 0 })]           // score goes up
    [InlineData("9", "10", new[] { 1, 1 })]
    [InlineData("82%", "81%", new[] { 0, -1, 0 })]
    [InlineData("1.2", "1.2", new[] { 0, 0, 0 })]
    public void Odometer_rolls_only_changed_characters_the_right_way(string before, string now, int[] expected) =>
        Assert.Equal(expected, RollLogic.Directions(before, now));

    [Fact]
    public void Odometer_compares_the_whole_number()
    {
        Assert.Equal(1, RollLogic.Compare("19", "20"));
        Assert.Equal(-1, RollLogic.Compare("10:00", "9:59"));
        Assert.Equal(1, RollLogic.Compare("abc", "x"));
    }

    private static float[] Tone(double hz, int rate, int n, double amp = 0.5) =>
        Enumerable.Range(0, n).Select(i => (float)(amp * Math.Sin(2 * Math.PI * hz * i / rate))).ToArray();

    [Theory]
    [InlineData(90, 0)]
    [InlineData(9000, 3)]
    public void Spectrum_puts_a_tone_in_its_band(double hz, int band)
    {
        var a = new SpectrumAnalyzer { SampleRate = 48000 };
        a.Push(Tone(hz, 48000, SpectrumAnalyzer.Size));
        var b = a.Bands(4);
        Assert.Equal(band, Array.IndexOf(b, b.Max()));
        Assert.True(b.Max() > 0.5f);
    }

    [Fact]
    public void Spectrum_is_silent_until_enough_sound_and_after_clear()
    {
        var a = new SpectrumAnalyzer();
        a.Push(Tone(440, 48000, 100));
        Assert.All(a.Bands(4), x => Assert.Equal(0f, x));
        a.Push(Tone(440, 48000, SpectrumAnalyzer.Size));
        Assert.Contains(a.Bands(4), x => x > 0);
        a.Clear();
        Assert.All(a.Bands(4), x => Assert.Equal(0f, x));
    }

    [Fact]
    public void Fft_finds_the_frequency_bin()
    {
        int n = 64; var re = Enumerable.Range(0, n).Select(i => Math.Cos(2 * Math.PI * 5 * i / n)).ToArray(); var im = new double[n];
        SpectrumAnalyzer.Fft(re, im);
        var mag = re.Select((r, i) => Math.Sqrt(r * r + im[i] * im[i])).Take(n / 2).ToArray();
        Assert.Equal(5, Array.IndexOf(mag, mag.Max()));
    }

    [Fact]
    public void Confetti_flies_up_then_falls_back_down()
    {
        var pieces = Confetti.Burst(40, 404, 128, 7);
        Assert.Equal(40, pieces.Count);
        Assert.All(pieces, p => Assert.True(p.Vy < 0));
        var p0 = pieces[0];
        var early = Confetti.At(p0, 0.25); var late = Confetti.At(p0, 3);
        Assert.True(early.Y < p0.Y0);
        Assert.True(late.Y > early.Y);
        Assert.True(pieces.Count(p => p.X0 < 202) == 20, "both cannons fire");
        Assert.Equal(Confetti.At(p0, 1.1), Confetti.At(p0, 1.1));   // same at any frame rate
    }

    private const string Summary = """
    {"boxscore":{"teams":[
      {"homeAway":"home","team":{"abbreviation":"MAN"},"statistics":[{"name":"possessionPct","displayValue":"59.2"},{"name":"totalShots","displayValue":"25"},{"name":"shotsOnTarget","displayValue":"8"},{"name":"wonCorners","displayValue":"5"},{"name":"foulsCommitted","displayValue":"9"},{"name":"saves","displayValue":"0"}]},
      {"homeAway":"away","team":{"abbreviation":"BRE"},"statistics":[{"name":"possessionPct","displayValue":"40.8"},{"name":"totalShots","displayValue":"12"},{"name":"shotsOnTarget","displayValue":"4"},{"name":"wonCorners","displayValue":"5"},{"name":"foulsCommitted","displayValue":"17"}]}
    ]}}
    """;

    [Fact]
    public void Parses_full_time_stats_in_order()
    {
        var st = Football.ParseStats(Summary);
        Assert.Equal(new[] { "Possession", "Shots", "On target", "Corners", "Fouls" }, st.Select(x => x.Label));
        Assert.Equal(59.2, st[0].Home); Assert.Equal(40.8, st[0].Away); Assert.True(st[0].Percent);
        Assert.Equal(17, st[4].Away);
        Assert.Empty(Football.ParseStats("{}"));
        Assert.Empty(Football.ParseStats("""{"boxscore":{"teams":[]}}"""));
    }

    private static FootballMatch Ft() => new("1", "eng.1", "Man United", "MAN", 0xFFDA291C, 2, "Brentford", "BRE", 0xFFE30613, 0, "post", "STATUS_FULL_TIME",
        "90'", "FT", DateTime.UtcNow, new[] { new GoalInfo("A", "12'", true, false, false) }, Array.Empty<CardInfo>());

    [Fact]
    public void Full_time_card_with_stats_is_taller_flips_after_the_timeline_and_stays_longer()
    {
        var card = MoreCards.MatchUpdate(new MatchChange(Ft(), "fulltime"));
        var plain = MatchViewLayout.Size(card.Match!, false).H;
        var withStats = MoreCards.WithStats(card, Football.ParseStats(Summary));
        Assert.True(MatchViewLayout.HasStats(withStats.Match!));
        Assert.True(MatchViewLayout.Size(withStats.Match!, false).H > plain);
        Assert.True(MatchViewLayout.FlipAt(withStats.Match!) > 3, "the timeline gets its moment first");
        Assert.True(withStats.Seconds >= 13);
        Assert.Equal(card.Key, withStats.Key);
        // only the full-time card turns over
        var ht = MoreCards.MatchUpdate(new MatchChange(Ft(), "halftime"));
        Assert.Same(ht, MoreCards.WithStats(ht, Football.ParseStats(Summary)));
    }

    [Theory]
    [InlineData(59.2, true, "59%")]
    [InlineData(25, false, "25")]
    [InlineData(6.5, false, "6.5")]
    public void Stat_numbers(double x, bool pct, string text) => Assert.Equal(text, MatchViewLayout.StatText(x, pct));

    [Fact]
    public void Stat_bar_split()
    {
        Assert.Equal(0.5, MatchViewLayout.HomeShare(new MatchStat("Corners", 0, 0, false)));
        Assert.Equal(0.75, MatchViewLayout.HomeShare(new MatchStat("Shots", 15, 5, false)));
    }

    [Theory]
    [InlineData("Headphones (WH-1000XM5 Stereo)", -1, true)]
    [InlineData("Headset (Galaxy Buds2 Hands-Free AG Audio)", -1, true)]
    [InlineData("AirPods Pro", -1, true)]
    [InlineData("Speakers (Realtek(R) Audio)", -1, false)]
    [InlineData("LG TV (NVIDIA High Definition Audio)", 9, false)]
    [InlineData("Some device", 3, true)]
    public void Recognises_headphones(string name, int formFactor, bool expected) =>
        Assert.Equal(expected, DeviceCards.LooksLikeHeadphones(name, formFactor));

    [Theory]
    [InlineData("Headphones (WH-1000XM5 Stereo)", "WH-1000XM5")]
    [InlineData("Headset (Galaxy Buds2 Hands-Free AG Audio)", "Galaxy Buds2")]
    [InlineData("AirPods Pro", "AirPods Pro")]
    public void Friendly_headphone_names(string endpoint, string name) => Assert.Equal(name, DeviceCards.FriendlyName(endpoint));

    [Fact]
    public void Headphones_card_connects_then_fills_with_the_battery()
    {
        var connecting = DeviceCards.Connected("Headphones (WH-1000XM5 Stereo)", null, null);
        Assert.Equal(IslandKind.HeadsetBattery, connecting.Kind);
        Assert.Equal(FxKind.Earbuds, connecting.Fx!.Kind);
        Assert.True(connecting.Fx.A < 0);
        Assert.Equal("WH-1000XM5", connecting.Title);
        var known = DeviceCards.Connected("Headphones (WH-1000XM5 Stereo)", 82, true);
        Assert.Equal(connecting.Key, known.Key);               // the same card is refreshed in place
        Assert.Equal(0.82, known.Fx!.A, 3);
        Assert.Contains("82%", known.Subtitle);
        Assert.Contains("charging", known.Subtitle);
        Assert.Equal(0.82, known.Progress, 3);
    }

    [Fact]
    public void Connect_sound_is_a_soft_two_note_chime_held_back_during_calls()
    {
        Assert.Equal(2, SoundCues.Notes(Cue.Connect).Length);
        Assert.False(SoundCues.Decide(Cue.Connect, true, onCall: true, false, false, 14, 23, 8).Play);
        Assert.True(SoundCues.Decide(Cue.Connect, true, false, false, false, 14, 23, 8).Play);
    }
}

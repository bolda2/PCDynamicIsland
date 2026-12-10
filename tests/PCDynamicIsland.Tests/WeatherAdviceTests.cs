using System;
using PCDynamicIsland.Core;
using Xunit;

namespace PCDynamicIsland.Tests;

/// <summary>How the weather feels and what to wear: the bands, the lines, and what is added to them.</summary>
public class WeatherAdviceTests
{
    private static WeatherSnapshot Snap(double t, double? feels = null, int? hum = null, double? wind = null, double? tonight = null, double? max = null) =>
        new(t, "Clear", "☀", "Cairo", DateTime.UtcNow, true, 0, feels, hum, wind, tonight, max);

    [Theory]
    [InlineData(45, FeelBand.Scorching)]
    [InlineData(42, FeelBand.Scorching)]
    [InlineData(38, FeelBand.Hot)]
    [InlineData(30, FeelBand.Warm)]
    [InlineData(24, FeelBand.Pleasant)]
    [InlineData(16, FeelBand.Cool)]
    [InlineData(9, FeelBand.Cold)]
    [InlineData(2, FeelBand.Freezing)]
    public void TheFeltTemperatureFallsInTheRightBand(double feels, FeelBand band) => Assert.Equal(band, WeatherAdvice.BandOf(feels));

    [Fact]
    public void EveryBandHasALineInBothLanguagesAndItsOwnColour()
    {
        var colours = new System.Collections.Generic.HashSet<uint>();
        foreach (FeelBand b in Enum.GetValues<FeelBand>())
        {
            double feels = b switch { FeelBand.Scorching => 44, FeelBand.Hot => 38, FeelBand.Warm => 31, FeelBand.Pleasant => 24, FeelBand.Cool => 17, FeelBand.Cold => 10, _ => 0 };
            string ar = WeatherAdvice.Tip(feels, feels, null, null, null, null, false, null, null, true), en = WeatherAdvice.Tip(feels, feels, null, null, null, null, false, null, null, false);
            Assert.False(string.IsNullOrWhiteSpace(ar)); Assert.False(string.IsNullOrWhiteSpace(en));
            Assert.Contains(ar, c => c >= '؀' && c <= 'ۿ');
            Assert.DoesNotContain(en, c => c >= '؀' && c <= 'ۿ');
            Assert.True(colours.Add(WeatherAdvice.ColourOf(b)), b + " shares its colour");
        }
    }

    [Fact]
    public void RainOnTheWayIsAddedAndAnUmbrellaIsAdvised()
    {
        string tip = WeatherAdvice.Tip(17, 17, null, null, null, 25, false, null, null, true);
        Assert.Contains("25", tip); Assert.Contains("شمسية", tip);
        Assert.Contains("umbrella", WeatherAdvice.Tip(17, 17, null, null, null, 25, false, null, null, false));
        Assert.Contains("بتمطر دلوقتي", WeatherAdvice.Tip(17, 17, null, null, null, null, true, null, null, true));
    }

    [Fact]
    public void AtMostTwoThingsAreAddedAndTheMostPressingComeFirst()
    {
        // raining now, dust, wind and a cold night: only the first two make it
        string tip = WeatherAdvice.Tip(26, 26, 80, 50, 60, null, true, 400, 10, true);
        Assert.Contains("بتمطر دلوقتي", tip); Assert.Contains("تراب", tip);
        Assert.DoesNotContain("الريح", tip); Assert.DoesNotContain("هيبرد", tip);
    }

    [Fact]
    public void AColdNightAheadIsMentionedOnAWarmDayOnly()
    {
        Assert.Contains("هيبرد بالليل (12°)", WeatherAdvice.Tip(28, 28, null, null, null, null, false, null, 12, true));
        Assert.DoesNotContain("هيبرد", WeatherAdvice.Tip(10, 10, null, null, null, null, false, null, 8, true));
    }

    [Fact]
    public void TheCardLineShowsFeelsLikeAndHumidityAndHonoursFahrenheit()
    {
        Assert.Equal("Cairo · Feels like 41° · Humidity 58%", WeatherAdvice.Line("Cairo", 41, 58, false));
        Assert.Equal("Cairo · Feels like 106° · Humidity 58%", WeatherAdvice.Line("Cairo", 41, 58, true));
        Assert.Equal("Cairo · Feels like 41°", WeatherAdvice.Line("Cairo", 41, null, false));
    }

    [Fact]
    public void WithoutAFeltReadingTheTemperatureIsUsedAndTheLineStaysThePlace()
    {
        var r = WeatherAdvice.For(Snap(24), null, false, true)!;
        Assert.Equal(FeelBand.Pleasant, r.Band);
        Assert.Equal("Cairo", r.Subtitle);
        Assert.StartsWith("\U0001F455 ", r.Tip);
        Assert.Null(WeatherAdvice.For(null, null, false, true));
    }

    [Fact]
    public void TheBarSitsWhereTheHeatIsAndIsNeverEmpty()
    {
        Assert.True(WeatherAdvice.BarOf(-20) >= 0.05);
        Assert.Equal(1, WeatherAdvice.BarOf(80));
        Assert.True(WeatherAdvice.BarOf(41) > WeatherAdvice.BarOf(24));
    }

    [Fact]
    public void TheMorningLineNeedsTheDaysHighAndCountsWhatHumidityAdds()
    {
        Assert.Null(WeatherAdvice.Morning(Snap(30, 33), null, false, true));
        var m = WeatherAdvice.Morning(Snap(30, 34, 70, null, null, 36), null, false, true)!.Value;     // humidity adds 4 degrees: a high of 36 feels like 40
        Assert.Contains("40°", m.Title);
        Assert.Contains("حر", m.Subtitle);
    }

    [Fact]
    public void TheLineStartsWithAPictureOfWhatTheWeatherAsksFor()
    {
        Assert.Equal("\u2614", WeatherAdvice.Emoji(FeelBand.Hot, rain: true, dust: true));       // rain first
        Assert.Equal("\U0001F637", WeatherAdvice.Emoji(FeelBand.Hot, rain: false, dust: true));
        Assert.Equal("\U0001F975", WeatherAdvice.Emoji(FeelBand.Scorching, false, false));
        Assert.Equal("\U0001F9E5", WeatherAdvice.Emoji(FeelBand.Cold, false, false));
    }
}

using System.Linq;
using PCDynamicIsland.Core;
using PCDynamicIsland.Views;
using Xunit;

namespace PCDynamicIsland.Tests;

public class TextRunsTests
{
    // N = part of a number, u = part of its unit, . = a word (or a space between words)
    private static string Show(string s)
    {
        var k = TextRuns.Classify(s);
        return new string(k.Select(x => x switch { RunKind.Number => 'N', RunKind.Unit => 'u', _ => '.' }).ToArray());
    }

    [Theory]
    [InlineData("ATH–RMA 5:15 PM", "........NNNNuuu")]      // kick-off time: the clock is a number, AM/PM its unit
    [InlineData("LIV 2-1 EVE 67'", "....NNN.....NNN")]            // the score and the minute are numbers, the team codes stay words
    [InlineData("CPU 11%", "....NNu")]
    [InlineData("19°C Overcast", "NNuu.........")]
    [InlineData("12 GB of 32 GB memory in use", "NNuuu....NNuuu..............")]
    [InlineData("↓ 1.2 MB/s", "..NNNuuuuu")]
    [InlineData("29m", "NNu")]
    [InlineData("↓72K ↑8.6K", ".NNu..NNNu")]            // the resting pill's compact speeds
    [InlineData("1.2M", "NNNu")]
    [InlineData("512B", "NNNu")]
    [InlineData("1h 05m", "Nu.NNu")]                              // "Your day": durations
    [InlineData("<1m", ".Nu")]
    [InlineData("2:15:30", "NNNNNNN")]                           // the kick-off countdown stays one number
    [InlineData("05:12", "NNNNN")]
    [InlineData("54%", "NNu")]                                    // match stats
    [InlineData("30 pts", "NNuuuu")]                              // the league table's header
    [InlineData("-3°C", "NNuu")]
    [InlineData("45'+2'", "NNNNNN")]                              // stoppage time stays in one piece
    [InlineData("Wi-Fi 6", "......N")]                            // a dash inside a word is not part of a number
    public void NumbersAndTheirUnitsAreToldApart(string text, string expected) => Assert.Equal(expected, Show(text));

    [Theory]
    [InlineData("5 PMS", "N....")]        // a unit must end the word
    [InlineData("3 d", "N..")]            // a lone letter counts as a unit only when it touches the number
    [InlineData("3d", "Nu")]
    [InlineData("MCI 0-0 TOT", "....NNN....")]  // team codes after a score are never units
    [InlineData("no digits here", "..............")]
    [InlineData("WH-1000XM4", "..........")]     // digits glued to letters are part of a name, not a figure
    [InlineData("RTX4090", ".......")]
    [InlineData("3D", "..")]
    [InlineData("1st place", ".........")]
    [InlineData("Room 101", ".....NNN")]
    public void WordsAreLeftAlone(string text, string expected) => Assert.Equal(expected, Show(text));

    [Fact]
    public void EmptyAndNullGiveNothing()
    {
        Assert.Empty(TextRuns.Classify(null));
        Assert.Empty(TextRuns.Classify(""));
        Assert.Empty(TextRuns.Segments(""));
        Assert.False(TextRuns.HasNumber(null));
        Assert.False(TextRuns.HasNumber("Overcast"));
        Assert.True(TextRuns.HasNumber("67'"));
    }

    [Fact]
    public void SegmentsCoverTheWholeTextWithoutGaps()
    {
        const string s = "LIV 2-1 EVE 67'";
        var seg = TextRuns.Segments(s);
        Assert.Equal(new[] { RunKind.Word, RunKind.Number, RunKind.Word, RunKind.Number }, seg.Select(x => x.Kind).ToArray());
        Assert.Equal(s.Length, seg.Sum(x => x.Length));
        Assert.Equal(0, seg[0].Start);
        for (int i = 1; i < seg.Count; i++) Assert.Equal(seg[i - 1].Start + seg[i - 1].Length, seg[i].Start);
    }

    [Fact]
    public void NumbersGetBrighterAndUnitsQuieter()
    {
        Assert.Equal(0xFFFFFFFFu, StatLook.Number(0xFFFFFFFF));                                          // white stays white
        uint champagne = 0xFFE6D5B0, num = StatLook.Number(champagne);
        Assert.True(StatLook.Luma(num) > StatLook.Luma(champagne));                                      // cream text: its number is whiter
        uint dark = 0xFF2E3440;
        Assert.True(StatLook.Luma(StatLook.Number(dark)) < StatLook.Luma(dark));                          // dark text on a light body: darker
        uint green = StatLook.Number(0xFF34D399);
        Assert.True(((green >> 8) & 0xFF) > ((green >> 16) & 0xFF) && ((green >> 8) & 0xFF) > (green & 0xFF)); // a green battery stays green
        Assert.Equal(0xFFu << 24, StatLook.Number(0xFF123456) & 0xFF000000);                             // never loses its opacity
        Assert.Equal(0xA8FFFFFFu, StatLook.Unit(0xFFFFFFFF));                                            // the unit keeps 66% of it
        Assert.True(StatLook.NumberScale > 1 && StatLook.UnitScale < 1);
    }

    [Fact]
    public void DimmedTextKeepsItsNumbersReadableAndItsUnitsFromVanishing()
    {
        Assert.True((StatLook.Number(0x80FFFFFF) >> 24) >= 0xE0);          // a faint line: its number is nearly opaque
        Assert.Equal(0xFFFFFFFFu, StatLook.Number(0xFFFFFFFF));
        Assert.Equal(0x70u, StatLook.Unit(0x80FFFFFF) >> 24);              // the unit of faint text stays above the floor
        Assert.Equal(0x76u, StatLook.Unit(0xB3FFFFFF) >> 24);
        Assert.Equal(0x20u, StatLook.Unit(0x20FFFFFF) >> 24);              // never brighter than the text itself
        Assert.Equal(0xA8u, StatLook.Unit(0xFFFFFFFF) >> 24);
    }

    [Fact]
    public void NumbersGetAHeavierWeightAndUnitsALighterOne()
    {
        Assert.Equal(700, StatFormat.NumberWeight(600));
        Assert.Equal(900, StatFormat.NumberWeight(800));
        Assert.Equal(700, StatFormat.NumberWeight(400));
        Assert.Equal(400, StatFormat.UnitWeight(600));
        Assert.Equal(600, StatFormat.UnitWeight(800));
        Assert.Equal(400, StatFormat.UnitWeight(500));
    }

    [Fact]
    public void DrawnTextWithANumberChangesAndTextWithoutOneDoesNot()
    {
        static System.Windows.Media.FormattedText Plain(string s) => new(s, System.Globalization.CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight,
            new System.Windows.Media.Typeface("Segoe UI"), 12, System.Windows.Media.Brushes.White, 1.0);
        static System.Windows.Media.FormattedText Styled(string s)
        {
            var ft = Plain(s);
            StatFormat.Apply(ft, s, 12, 600, System.Windows.Media.Brushes.White, System.Windows.Media.Brushes.Gray);
            return ft;
        }
        Assert.True(Styled("5:15").Width > Plain("5:15").Width);           // the number is bigger and bolder
        Assert.Equal(Plain("Overcast").Width, Styled("Overcast").Width);   // nothing to highlight
        Assert.True(Styled("5:15 PM").Height >= Plain("5:15 PM").Height);  // a bigger number never makes the line shorter
    }

    [Fact]
    public void OnlyTheIslandsOwnFiguresAreHighlighted()
    {
        Assert.True(StatBlock.IsStatTitle(IslandKind.Weather));
        Assert.True(StatBlock.IsStatTitle(IslandKind.SystemStats));
        Assert.True(StatBlock.IsStatTitle(IslandKind.Football));
        Assert.False(StatBlock.IsStatTitle(IslandKind.Notification));  // a message: a number is just part of a sentence
        Assert.False(StatBlock.IsStatTitle(IslandKind.Clipboard));
        Assert.False(StatBlock.IsStatTitle(IslandKind.Device));        // a device's name ("Buds 2 Pro")
        Assert.True(StatBlock.IsStatSub(IslandKind.Device));           // but its battery line is a figure
        Assert.True(StatBlock.IsStatSub(IslandKind.Calendar));
        Assert.False(StatBlock.IsStatSub(IslandKind.Network));         // "Ethernet 2" is an adapter, not a measurement
        Assert.False(StatBlock.IsStatTitle(IslandKind.Network));
        Assert.True(new AppSettings().HighlightText);                  // on by default
    }
}

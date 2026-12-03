using System;
using System.Collections.Generic;
using System.Linq;
using PCDynamicIsland.Core;
using Xunit;

namespace PCDynamicIsland.Tests;

// Calendar (iCal), synced lyrics, file shelf, quick timer and rotating looks.
public class DelightFeatureTests
{
    private const string Ics = "BEGIN:VCALENDAR\r\n" +
        "BEGIN:VEVENT\r\nUID:a\r\nSUMMARY:Stand-up\r\nDTSTART:20261203T090000\r\nDTEND:20261203T091500\r\n" +
        "RRULE:FREQ=WEEKLY;BYDAY=MO,WE,TH\r\nLOCATION:https://teams.microsoft.com/l/meetup-join/abc\r\nEND:VEVENT\r\n" +
        "BEGIN:VEVENT\r\nUID:b\r\nSUMMARY:Design review\\, round 2\r\nDTSTART:20261203T140000\r\nDURATION:PT1H\r\n" +
        "DESCRIPTION:Join: https://zoom.us/j/123456 \r\n thanks\r\nBEGIN:VALARM\r\nDTSTART:19700101T000000\r\nEND:VALARM\r\nEND:VEVENT\r\n" +
        "BEGIN:VEVENT\r\nUID:c\r\nSUMMARY:Holiday\r\nDTSTART;VALUE=DATE:20261204\r\nEND:VEVENT\r\n" +
        "BEGIN:VEVENT\r\nUID:d\r\nSUMMARY:Cancelled thing\r\nSTATUS:CANCELLED\r\nDTSTART:20261203T150000\r\nEND:VEVENT\r\n" +
        "END:VCALENDAR\r\n";

    [Fact]
    public void Ics_ParsesEventsUnfoldsAndUnescapes()
    {
        var evs = IcsCalendar.Parse(Ics);
        Assert.Equal(4, evs.Count);
        var b = evs.Single(e => e.Uid == "b");
        Assert.Equal("Design review, round 2", b.Summary);
        Assert.Equal(TimeSpan.FromHours(1), b.Length);
        Assert.Contains("thanks", b.Description);
        Assert.True(evs.Single(e => e.Uid == "c").AllDay);
        Assert.Equal(new DateTime(2026, 12, 3, 14, 0, 0), b.Start);      // VALARM's DTSTART must not override the event's
    }

    [Fact]
    public void Ics_UpcomingExpandsWeeklyRuleSkipsAllDayAndCancelled()
    {
        var evs = IcsCalendar.Parse(Ics);
        var now = new DateTime(2026, 12, 3, 10, 0, 0);                    // Thursday
        var up = IcsCalendar.Upcoming(evs, now, TimeSpan.FromDays(7), 10);
        Assert.Equal("Design review, round 2", up[0].Summary);
        Assert.Equal("https://zoom.us/j/123456", up[0].JoinUrl);
        Assert.DoesNotContain(up, o => o.Summary == "Holiday" || o.Summary == "Cancelled thing");
        var standups = up.Where(o => o.Summary == "Stand-up").Select(o => o.Start.DayOfWeek).ToList();
        Assert.Equal(new[] { DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Thursday }, standups);
        Assert.StartsWith("https://teams.microsoft.com", up.First(o => o.Summary == "Stand-up").JoinUrl);
    }

    [Fact]
    public void Ics_OngoingMeetingStaysAndRelativeText()
    {
        var evs = IcsCalendar.Parse(Ics);
        var now = new DateTime(2026, 12, 3, 14, 20, 0);
        var up = IcsCalendar.Upcoming(evs, now, TimeSpan.FromDays(1), 3);
        Assert.Equal("Design review, round 2", up[0].Summary);
        Assert.StartsWith("now", IcsCalendar.Relative(up[0], now));
        Assert.Equal("in 12 min", IcsCalendar.Relative(up[0], up[0].Start.AddMinutes(-11.5)));
    }

    [Fact]
    public void Ics_CountAndUntilLimitRecurrence()
    {
        var e = new CalEvent("x", "X", "", "", new DateTime(2026, 1, 1, 9, 0, 0), TimeSpan.FromMinutes(30), false,
            "FREQ=DAILY;COUNT=3", Array.Empty<DateTime>(), null, false);
        Assert.Equal(3, IcsCalendar.Expand(e, DateTime.MinValue, new DateTime(2027, 1, 1)).Count());
        var u = e with { Rrule = "FREQ=DAILY;INTERVAL=2;UNTIL=20260105T235959Z" };
        Assert.Equal(3, IcsCalendar.Expand(u, DateTime.MinValue, new DateTime(2027, 1, 1)).Count());   // 1st, 3rd, 5th
    }

    [Fact]
    public void Lyrics_ParseAndCurrentLine()
    {
        var l = Lyrics.Parse("[ar:Someone]\n[00:01.50]First\n[00:05.00][00:20.00]Chorus\n[00:10.25]Third\n");
        Assert.Equal(4, l.Count);
        Assert.Equal(-1, Lyrics.IndexAt(l, TimeSpan.FromSeconds(1)));
        Assert.Equal("First", l[Lyrics.IndexAt(l, TimeSpan.FromSeconds(2))].Text);
        Assert.Equal("Third", l[Lyrics.IndexAt(l, TimeSpan.FromSeconds(12))].Text);
        Assert.Equal("Chorus", l[Lyrics.IndexAt(l, TimeSpan.FromSeconds(25))].Text);
    }

    [Fact]
    public void Lyrics_SearchTermsCleanBrowserTitles()
    {
        Assert.Equal(("Amr Diab", "Tamally Maak"), Lyrics.SearchTerms("Amr Diab - Tamally Maak (Official Music Video)", "Amr Diab VEVO"));
        Assert.Equal(("Adele", "Hello"), Lyrics.SearchTerms("Hello", "Adele - Topic"));
        Assert.Equal(("Artist", "Song"), Lyrics.SearchTerms("Song (feat. Other)", "Artist"));
    }

    [Fact]
    public void Timer_ParseFormats()
    {
        Assert.True(QuickTimerState.TryParse("10m", out var a)); Assert.Equal(TimeSpan.FromMinutes(10), a);
        Assert.True(QuickTimerState.TryParse("1h30m", out var b)); Assert.Equal(TimeSpan.FromMinutes(90), b);
        Assert.True(QuickTimerState.TryParse("90s", out var c)); Assert.Equal(TimeSpan.FromSeconds(90), c);
        Assert.True(QuickTimerState.TryParse("2:30", out var d)); Assert.Equal(TimeSpan.FromSeconds(150), d);
        Assert.True(QuickTimerState.TryParse("5", out var e)); Assert.Equal(TimeSpan.FromMinutes(5), e);
        Assert.False(QuickTimerState.TryParse("soon", out _));
        Assert.False(QuickTimerState.TryParse("0", out _));
        Assert.False(QuickTimerState.TryParse("48h", out _));
    }

    [Fact]
    public void Timer_RunsAddsAndFinishesOnce()
    {
        var t = new QuickTimerState(); var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        t.Start(TimeSpan.FromMinutes(1), now);
        t.Add(TimeSpan.FromMinutes(1), now.AddSeconds(30));
        Assert.Equal(TimeSpan.FromSeconds(90), t.Remaining(now.AddSeconds(30)));
        Assert.Equal(0.25, t.Fraction(now.AddSeconds(30)), 3);
        Assert.False(t.TakeFinished(now.AddSeconds(100)));
        Assert.True(t.TakeFinished(now.AddSeconds(120)));
        Assert.False(t.Running);
        Assert.False(t.TakeFinished(now.AddSeconds(121)));
    }

    [Fact]
    public void Shelf_DedupesSkipsMissingAndCaps()
    {
        var exists = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"C:\a.txt", @"C:\b.png" };
        for (int i = 0; i < 40; i++) exists.Add($@"C:\f{i}");
        var s = new FileShelf(exists.Contains);
        Assert.Equal(2, s.Add(new[] { @"C:\a.txt", @"c:\A.TXT", @"C:\missing", @"C:\b.png" }));
        exists.Remove(@"C:\a.txt");
        Assert.Equal(1, s.Count);
        s.Add(Enumerable.Range(0, 40).Select(i => $@"C:\f{i}"));
        Assert.Equal(FileShelf.Max, s.Count);
        Assert.Equal(@"C:\f39", s.Items[^1]);
    }

    [Fact]
    public void Looks_RotateWithoutRepeatingAndStayInRange()
    {
        for (long p = 0; p < 500; p++)
        {
            int a = Looks.ForPeriod(p), b = Looks.ForPeriod(p + 1);
            Assert.InRange(a, 0, Looks.All.Length - 1);
            Assert.NotEqual(a, b);
        }
        Assert.Equal(3, Looks.Current(LookRotationMode.Fixed, 3, DateTime.Now, 0));
        var day = new DateTime(2026, 12, 3, 9, 0, 0);
        Assert.Equal(Looks.Current(LookRotationMode.Daily, 0, day, 0), Looks.Current(LookRotationMode.Daily, 0, day.AddHours(10), 99));
        Assert.True(Enumerable.Range(0, 200).Select(i => Looks.ForPeriod(i)).Distinct().Count() == Looks.All.Length);   // every look shows up
    }
}

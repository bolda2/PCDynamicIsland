using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace PCDynamicIsland.Core;

/// <summary>One day in the garden: how many focus sessions were finished and how long they took.</summary>
public sealed class GardenDay
{
    public string Date { get; set; } = "";      // yyyy-MM-dd
    public int Sessions { get; set; }
    public int Minutes { get; set; }
}

/// <summary>What the card draws: the last seven days (oldest first, today last) and the totals. <paramref name="Growing"/> is how far the
/// session running now has got (0 when none).</summary>
public sealed record GardenData(IReadOnlyList<(string Label, int Sessions)> Week, double Growing, int TotalSessions, int Streak, bool Celebrate, int Minutes = 0);

/// <summary>The focus garden: a palm per day that grows with each finished focus session. Kept on this PC. Pure.</summary>
public sealed class FocusGarden
{
    public List<GardenDay> Days { get; set; } = new();

    public static FocusGarden FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new FocusGarden();
        try { var g = JsonSerializer.Deserialize<FocusGarden>(json) ?? new FocusGarden(); g.Days ??= new(); return g; }
        catch (JsonException) { return new FocusGarden(); }
    }

    public string ToJson() => JsonSerializer.Serialize(this);

    private static string Key(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public int Sessions(DateTime day) => Days.FirstOrDefault(d => d.Date == Key(day))?.Sessions ?? 0;
    public int Minutes(DateTime day) => Days.FirstOrDefault(d => d.Date == Key(day))?.Minutes ?? 0;
    public int Total => Days.Sum(d => d.Sessions);

    public void Add(DateTime when, int minutes)
    {
        var day = Days.FirstOrDefault(d => d.Date == Key(when));
        if (day == null) Days.Add(day = new GardenDay { Date = Key(when) });
        day.Sessions++;
        day.Minutes += Math.Max(0, minutes);
        if (Days.Count > 400) Days.RemoveRange(0, Days.Count - 400);
    }

    /// <summary>Days in a row with at least one session, counting back from today (a day not finished yet doesn't break it).</summary>
    public int Streak(DateTime today)
    {
        int n = 0;
        var d = Sessions(today) > 0 ? today : today.AddDays(-1);
        while (Sessions(d) > 0) { n++; d = d.AddDays(-1); }
        return n;
    }

    public GardenData View(DateTime today, double growing = 0, bool celebrate = false)
    {
        var week = Enumerable.Range(0, 7).Select(i => today.Date.AddDays(i - 6))
            .Select(d => (d == today.Date ? "النهارده" : Weekday(d.DayOfWeek), Sessions(d))).ToList();
        return new GardenData(week, Math.Clamp(growing, 0, 1), Total, Streak(today), celebrate, Minutes(today));
    }

    private static string Weekday(DayOfWeek d) => d switch
    {
        DayOfWeek.Saturday => "السبت", DayOfWeek.Sunday => "الأحد", DayOfWeek.Monday => "الاتنين", DayOfWeek.Tuesday => "التلات",
        DayOfWeek.Wednesday => "الأربع", DayOfWeek.Thursday => "الخميس", _ => "الجمعة",
    };

    /// <summary>What the next session would bring today's palm.</summary>
    public static string Hint(int sessions) => sessions switch
    {
        0 => "ابدأ جلسة وازرع نخلة النهارده",
        1 => "جلسة كمان والنخلة تطول",
        2 => "جلسة كمان والجريد يكتر",
        3 => "جلسة كمان ويطلع البلح",
        _ => "نخلتك طرحت بلح، برافو",
    };

    /// <summary>The headline under the card's title.</summary>
    public string Line(DateTime today)
    {
        int s = Sessions(today), streak = Streak(today);
        string first = s == 0 ? "لسه مفيش جلسة النهارده" : $"{Count(s)} · {Minutes(today)} دقيقة النهارده";
        return streak >= 2 ? $"{first} · {streak} أيام ورا بعض" : first;
    }

    private static string Count(int s) => s switch { 1 => "جلسة واحدة", 2 => "جلستين", <= 10 => $"{s} جلسات", _ => $"{s} جلسة" };
}

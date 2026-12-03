using System;
using System.Text.RegularExpressions;

namespace PCDynamicIsland.Core;

public sealed record ReminderItem(DateTime Due, string Text);

/// <summary>
/// Parses quick reminders typed by the user: "10m stretch", "1h30m call mum", "45s tea", "in 5m check oven",
/// "14:30 stand-up", "at 9:05 train" (next occurrence of that clock time). A bare number means minutes.
/// Maximum 7 days ahead. Pure logic - no clock access (callers pass "now").
/// </summary>
public static class ReminderParser
{
    private static readonly Regex Duration = new(@"^(?:(\d+)h)?(?:(\d+)m)?(?:(\d+)s)?$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex ClockTime = new(@"^([01]?\d|2[0-3]):([0-5]\d)$", RegexOptions.Compiled);
    public static readonly TimeSpan MaxAhead = TimeSpan.FromDays(7);

    public static bool TryParse(string? input, DateTime now, out ReminderItem? result)
    {
        result = null;
        if (string.IsNullOrWhiteSpace(input)) return false;
        var rest = input.Trim();

        // optional leading "in " / "at "
        foreach (var lead in new[] { "in ", "at " })
            if (rest.StartsWith(lead, StringComparison.OrdinalIgnoreCase)) { rest = rest.Substring(lead.Length).TrimStart(); break; }

        int sp = rest.IndexOfAny(new[] { ' ', '\t' });
        string whenTok = sp < 0 ? rest : rest.Substring(0, sp);
        string text = sp < 0 ? "" : rest.Substring(sp + 1).Trim();
        if (text.Length == 0) text = "Reminder";
        if (text.Length > 200) text = text.Substring(0, 200);

        DateTime due;
        var clock = ClockTime.Match(whenTok);
        if (clock.Success)
        {
            due = now.Date.AddHours(int.Parse(clock.Groups[1].Value)).AddMinutes(int.Parse(clock.Groups[2].Value));
            if (due <= now) due = due.AddDays(1);
        }
        else
        {
            TimeSpan span;
            if (int.TryParse(whenTok, out int minutes) && minutes > 0) span = TimeSpan.FromMinutes(minutes);
            else
            {
                var m = Duration.Match(whenTok);
                if (!m.Success || whenTok.Length == 0) return false;
                long h = m.Groups[1].Success ? long.Parse(m.Groups[1].Value) : 0;
                long mi = m.Groups[2].Success ? long.Parse(m.Groups[2].Value) : 0;
                long s = m.Groups[3].Success ? long.Parse(m.Groups[3].Value) : 0;
                if (h > 1000 || mi > 100000 || s > 1000000) return false;
                span = TimeSpan.FromSeconds(h * 3600 + mi * 60 + s);
            }
            if (span < TimeSpan.FromSeconds(1)) return false;
            due = now + span;
        }
        if (due - now > MaxAhead) return false;
        result = new ReminderItem(due, text);
        return true;
    }
}

using System;
using System.Collections.Generic;
using System.Linq;

namespace PCDynamicIsland.Core;

public sealed record AppUsage(string App, string Name, double Minutes, uint Argb);

/// <summary>The evening recap: screen time, the apps it went to, focus sessions. Built from the local usage log only.</summary>
public sealed record DaySummary(DateTime Date, IReadOnlyList<AppUsage> Top, double ActiveMinutes, int FocusSessions, double FocusMinutes, string Headline);

/// <summary>
/// One day of foreground-app time (seconds per process name) plus completed focus sessions. Time is only counted while the user is
/// active (the module skips idle periods), and the log rolls over at midnight. Stored only on this PC (%APPDATA%). Pure logic.
/// </summary>
public sealed class UsageLog
{
    public string Day { get; set; } = "";
    public Dictionary<string, double> Seconds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public int FocusSessions { get; set; }
    public double FocusMinutes { get; set; }
    public string SummaryShownDay { get; set; } = "";

    public static string DayKey(DateTime local) => local.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Starts a fresh day when the date changed (the summary-shown marker is kept: it names its own day).</summary>
    public void Roll(DateTime local)
    {
        string d = DayKey(local);
        if (Day == d) return;
        Day = d; Seconds.Clear(); FocusSessions = 0; FocusMinutes = 0;
    }

    public void Add(string app, double seconds, DateTime local)
    {
        Roll(local);
        if (seconds <= 0 || seconds > 600 || AppThemes.IsIgnored(app)) return;   // > 10 min in one step = sleep / clock jump
        string k = AppThemes.Normalize(app);
        Seconds[k] = (Seconds.TryGetValue(k, out var s) ? s : 0) + seconds;
    }

    public void AddFocus(double minutes, DateTime local) { Roll(local); FocusSessions++; FocusMinutes += Math.Max(0, minutes); }

    /// <summary>True once per day, at or after <paramref name="hour"/> (0 = never), when there is something to tell.</summary>
    public bool SummaryDue(DateTime local, int hour) =>
        hour is > 0 and < 24 && local.Hour >= hour && SummaryShownDay != DayKey(local) && Seconds.Values.Sum() >= 15 * 60;

    public DaySummary Summary(DateTime local, int top = 5)
    {
        Roll(local);
        double total = Seconds.Values.Sum() / 60;
        var apps = Seconds.OrderByDescending(kv => kv.Value).Take(top).Select(kv =>
        {
            var t = AppThemes.For(kv.Key);
            string name = t.Argb != 0 || t.Name != kv.Key ? t.Name : char.ToUpperInvariant(kv.Key[0]) + kv.Key[1..];
            return new AppUsage(kv.Key, name, kv.Value / 60, t.Argb != 0 ? t.Argb : 0xFF5AC8FA);
        }).ToList();
        string head = total < 1 ? "A quiet day" : $"{Formatters.Duration(TimeSpan.FromMinutes(total))} on screen" + (apps.Count > 0 ? $" · mostly {apps[0].Name}" : "");
        return new DaySummary(local.Date, apps, total, FocusSessions, FocusMinutes, head);
    }
}

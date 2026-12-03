using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace PCDynamicIsland.Core;

/// <summary>What the desktop widget shows about football: the match that matters most right now. Pure logic.</summary>
public static class DesktopWidgetLogic
{
    /// <summary>My team live > any live match of the followed leagues > my next match (within a week) > my result from today.</summary>
    public static FootballMatch? PickMatch(IReadOnlyList<FootballMatch> all, IReadOnlyList<string> leagues, string myTeams, DateTime nowUtc)
    {
        var lineup = LiveTicker.Lineup(all, leagues, myTeams);
        if (lineup.Count > 0) return lineup[0];
        var mine = all.Where(m => Football.IsFollowed(m, myTeams)).ToList();
        var next = mine.Where(m => m.State == "pre" && m.StartUtc > nowUtc && m.StartUtc - nowUtc < TimeSpan.FromDays(7)).OrderBy(m => m.StartUtc).FirstOrDefault();
        if (next != null) return next;
        var today = mine.Where(m => m.Finished && m.StartUtc.ToLocalTime().Date == nowUtc.ToLocalTime().Date).OrderByDescending(m => m.StartUtc).FirstOrDefault();
        if (today != null) return today;
        // nothing of mine: the next kick-off in the followed leagues today
        return all.Where(m => m.State == "pre" && m.StartUtc > nowUtc && m.StartUtc.ToLocalTime().Date == nowUtc.ToLocalTime().Date).OrderBy(m => m.StartUtc).FirstOrDefault();
    }

    /// <summary>The line under the score: "67'", "HT", "FT", "Today 20:00 · in 2h 10m", "Sat 18:30".</summary>
    public static string Status(FootballMatch m, DateTime nowUtc, TimeSpan sincePoll)
    {
        if (m.Live) return LiveTicker.Clock(m, sincePoll);
        if (m.Finished) return "Full-time";
        var local = m.StartUtc.ToLocalTime();
        var d = m.StartUtc - nowUtc;
        string when = local.Date == nowUtc.ToLocalTime().Date ? "Today " + local.ToString("HH:mm", CultureInfo.InvariantCulture)
            : local.Date == nowUtc.ToLocalTime().Date.AddDays(1) ? "Tomorrow " + local.ToString("HH:mm", CultureInfo.InvariantCulture)
            : local.ToString("ddd HH:mm", CultureInfo.InvariantCulture);
        if (d > TimeSpan.Zero && d < TimeSpan.FromHours(12)) when += " · in " + (d.TotalHours >= 1 ? $"{(int)d.TotalHours}h {d.Minutes:00}m" : $"{Math.Max(1, (int)Math.Ceiling(d.TotalMinutes))}m");
        return when;
    }

    /// <summary>"Friday 4 December" and "01:12" for the clock header.</summary>
    public static (string Time, string Date) Clock(DateTime local) =>
        (local.ToString("HH:mm", CultureInfo.InvariantCulture), local.ToString("dddd d MMMM", CultureInfo.InvariantCulture));

    /// <summary>A short greeting for the header by time of day.</summary>
    public static string Greeting(DateTime local) => local.Hour switch
    {
        < 5 => "Late night",
        < 12 => "Good morning",
        < 17 => "Good afternoon",
        < 22 => "Good evening",
        _ => "Good night",
    };
}

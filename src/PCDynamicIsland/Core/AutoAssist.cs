using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PCDynamicIsland.Core;

/// <summary>
/// "Time for a break": counts an unbroken stretch of activity (no 5-minute pause) and suggests a short break after
/// <c>minutes</c>. Never during a call or a focus session (those have their own rhythm). A real pause resets the stretch. Pure logic.
/// </summary>
public sealed class BreakCoach
{
    public const double ActiveIdleLimit = 120, BreakIdle = 300;
    private DateTime? _streakStart;
    private DateTime _snoozeUntil;

    public TimeSpan Streak(DateTime nowUtc) => _streakStart is { } s ? nowUtc - s : TimeSpan.Zero;

    /// <summary>Feed every sample; true = suggest a break now.</summary>
    public bool Update(double idleSeconds, DateTime nowUtc, int minutes, bool onCall, bool focusRunning)
    {
        if (idleSeconds >= BreakIdle) { _streakStart = null; return false; }      // they took a break
        if (idleSeconds < ActiveIdleLimit && _streakStart == null) _streakStart = nowUtc;
        if (minutes <= 0 || _streakStart == null || onCall || focusRunning || nowUtc < _snoozeUntil) return false;
        if (nowUtc - _streakStart.Value < TimeSpan.FromMinutes(minutes)) return false;
        _streakStart = nowUtc;                                                       // next suggestion after another full stretch
        return true;
    }

    public void Snooze(DateTime nowUtc, TimeSpan d) => _snoozeUntil = nowUtc + d;
}

/// <summary>Morning brief: once per day, the first time the PC is in use between 5:00 and 12:00.</summary>
public static class MorningBrief
{
    public static bool Due(DateTime local, string shownDay, bool active) =>
        active && local.Hour is >= 5 and < 12 && shownDay != UsageLog.DayKey(local);

    /// <summary>The brief's lines, shortest first so the collapsed card already says the most.</summary>
    public static List<string> Lines(WeatherSnapshot? w, IReadOnlyList<(DateTime Start, string Title)> meetings, IReadOnlyList<FootballMatch> myMatches,
        int reminders, DateTime local)
    {
        var l = new List<string>();
        if (w != null) l.Add($"{Math.Round(w.TempC)}° {w.Condition.ToLowerInvariant()} in {w.Place}");
        if (meetings.Count > 0) l.Add(meetings.Count == 1 ? $"1 meeting · {meetings[0].Title} at {Formatters.Time(meetings[0].Start)}" : $"{meetings.Count} meetings · first at {Formatters.Time(meetings[0].Start)}");
        foreach (var m in myMatches.Take(2)) l.Add($"⚽ {m.Home} v {m.Away} · {Formatters.Time(m.StartUtc.ToLocalTime())}");
        if (reminders > 0) l.Add($"{reminders} reminder{(reminders == 1 ? "" : "s")} today");
        if (l.Count == 0) l.Add("A clear day - nothing on the calendar");
        return l;
    }

    public static string Greeting(DateTime local) => local.Hour < 12 ? "Good morning" : local.Hour < 17 ? "Good afternoon" : "Good evening";
}

/// <summary>Which files in Downloads are real, finished downloads (not the browser's temporary parts).</summary>
public static class Downloads
{
    private static readonly HashSet<string> Partial = new(StringComparer.OrdinalIgnoreCase)
    { ".crdownload", ".part", ".partial", ".tmp", ".download", ".opdownload", ".!ut", ".aria2", ".temp" };

    public static bool IsFinishedName(string path)
    {
        string name = Path.GetFileName(path);
        if (name.Length == 0 || name.StartsWith('.') || name.StartsWith("~$", StringComparison.Ordinal)) return false;
        if (name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) return false;
        if (name.StartsWith("Unconfirmed ", StringComparison.OrdinalIgnoreCase)) return false;   // Edge / Chrome in-progress
        return !Partial.Contains(Path.GetExtension(name));
    }

    /// <summary>"Installer", "Archive", "Video"... for the card's subtitle.</summary>
    public static string Kind(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".exe" or ".msi" or ".msix" => "Installer",
        ".zip" or ".rar" or ".7z" or ".tar" or ".gz" => "Archive",
        ".mp4" or ".mkv" or ".mov" or ".avi" or ".webm" => "Video",
        ".mp3" or ".wav" or ".flac" or ".m4a" => "Audio",
        ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".heic" => "Image",
        ".pdf" => "PDF",
        ".doc" or ".docx" or ".xls" or ".xlsx" or ".ppt" or ".pptx" or ".txt" => "Document",
        _ => "File"
    };
}

/// <summary>While a call is going (microphone in use), only what can't wait gets through: meetings, timers, reminders,
/// battery / heat warnings, the call itself. Songs, goals, volume and device pop-ups wait.</summary>
public static class CallQuiet
{
    public static bool Allows(IslandRequest r) =>
        r.Kind is IslandKind.Calendar or IslandKind.Timer or IslandKind.Battery or IslandKind.Thermal or IslandKind.Discord or IslandKind.Focus
        || r.Priority >= 4
        || (r.Kind == IslandKind.Notification && (r.Key.StartsWith("n:reminder", StringComparison.Ordinal) || r.Key.StartsWith("n:timer", StringComparison.Ordinal)));
}

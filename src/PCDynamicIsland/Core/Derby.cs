using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace PCDynamicIsland.Core;

/// <summary>An earlier meeting of the two sides.</summary>
public sealed record Meeting(DateTime Date, string HomeId, string AwayId, int HomeScore, int AwayScore)
{
    /// <summary>The winner's team id, "" for a draw.</summary>
    public string WinnerId => HomeScore > AwayScore ? HomeId : AwayScore > HomeScore ? AwayId : "";
}

/// <summary>Derby day: which matches are one of the great rivalries, and how the last meetings went (from ESPN's match summary). Pure.</summary>
public static class Derby
{
    /// <summary>The rivalry's name ("El Clásico", "Cairo derby"...), or null: only the named derbies, not just any big match.</summary>
    public static string? Name(FootballMatch m) =>
        BigMatches.Why(m) is { } why && why is not ("Egypt" or "Big clash") && !why.StartsWith("Top-4", StringComparison.Ordinal) ? why : null;

    /// <summary>The summary's head-to-head series, newest first (five at most).</summary>
    public static List<Meeting> ParseHeadToHead(string summaryJson)
    {
        var res = new List<Meeting>();
        try
        {
            using var doc = JsonDocument.Parse(summaryJson);
            if (!doc.RootElement.TryGetProperty("seasonseries", out var series) || series.ValueKind != JsonValueKind.Array) return res;
            foreach (var s in series.EnumerateArray())
            {
                if (!s.TryGetProperty("events", out var events) || events.ValueKind != JsonValueKind.Array) continue;
                foreach (var e in events.EnumerateArray())
                {
                    if (!(e.TryGetProperty("status", out var st) && st.ValueKind == JsonValueKind.String && st.GetString() == "post")) continue;
                    if (!e.TryGetProperty("competitors", out var cs) || cs.ValueKind != JsonValueKind.Array) continue;
                    string hid = "", aid = ""; int hs = -1, asc = -1;
                    foreach (var c in cs.EnumerateArray())
                    {
                        string id = c.TryGetProperty("team", out var t) && t.TryGetProperty("id", out var i) ? i.GetString() ?? "" : "";
                        int score = c.TryGetProperty("score", out var sc) && int.TryParse(sc.ValueKind == JsonValueKind.String ? sc.GetString() : sc.ToString(), out int n) ? n : -1;
                        if (c.TryGetProperty("homeAway", out var ha) && ha.GetString() == "home") { hid = id; hs = score; } else { aid = id; asc = score; }
                    }
                    if (hid.Length == 0 || aid.Length == 0 || hs < 0 || asc < 0) continue;
                    DateTime.TryParse(e.TryGetProperty("date", out var d) ? d.GetString() : "", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var date);
                    res.Add(new Meeting(date, hid, aid, hs, asc));
                }
                if (res.Count > 0) break;
            }
        }
        catch (JsonException) { }
        return res.OrderByDescending(m => m.Date).Take(5).ToList();
    }

    /// <summary>How the last meetings went for one side: wins, draws, defeats.</summary>
    public static (int Wins, int Draws, int Losses) Record(IReadOnlyList<Meeting> meetings, string teamId) =>
        (meetings.Count(m => m.WinnerId == teamId), meetings.Count(m => m.WinnerId.Length == 0), meetings.Count(m => m.WinnerId.Length > 0 && m.WinnerId != teamId));

    /// <summary>"Kicks off in 3h 12m", "in 45m", "in 40s".</summary>
    public static string Countdown(TimeSpan left) =>
        left <= TimeSpan.Zero ? "now" : left.TotalHours >= 1 ? $"{(int)left.TotalHours}h {left.Minutes:00}m" : left.TotalMinutes >= 1 ? $"{left.Minutes}m {left.Seconds:00}s" : $"{left.Seconds}s";
}

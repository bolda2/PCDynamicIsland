using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace PCDynamicIsland.Core;

/// <summary>One fixture of my team's season (any competition). Scores are -1 before the match.</summary>
public sealed record TeamFixture(string Id, string LeagueId, string Competition, string Home, string HomeTag, string Away, string AwayTag,
    DateTime StartUtc, string Venue, string State, int HomeScore = -1, int AwayScore = -1, string HomeId = "", string AwayId = "");

/// <summary>My team's centre: next matches, form, position and headlines.</summary>
public sealed record TeamInfo(string TeamId, string Name, string Tag, string LeagueId, string Standing, IReadOnlyList<TeamFixture> Fixtures,
    IReadOnlyList<char> Form, IReadOnlyList<string> News);

/// <summary>Parses ESPN's team schedule and match summary feeds for the team centre, and writes the season calendar. Pure logic.</summary>
public static class TeamCenter
{
    private static string Str(JsonElement e, string p) => e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    /// <summary>Fixtures from ".../teams/{id}/schedule" (with ?fixture=true: the coming ones; without: the played ones).</summary>
    public static List<TeamFixture> ParseSchedule(string json, string leagueId)
    {
        var res = new List<TeamFixture>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("events", out var evs) || evs.ValueKind != JsonValueKind.Array) return res;
        string comp = doc.RootElement.TryGetProperty("season", out var se) ? Str(se, "name") : "";
        foreach (var e in evs.EnumerateArray())
        {
            if (!e.TryGetProperty("competitions", out var cs) || cs.GetArrayLength() == 0) continue;
            var c = cs[0];
            if (!DateTime.TryParse(Str(e, "date"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var start)) continue;
            string state = c.TryGetProperty("status", out var st) && st.TryGetProperty("type", out var ty) ? Str(ty, "state") : "pre";
            string venue = c.TryGetProperty("venue", out var v) ? Str(v, "fullName") : "";
            string hName = "", hTag = "", aName = "", aTag = "", hId = "", aId = ""; int hs = -1, @as = -1;
            if (c.TryGetProperty("competitors", out var comps))
                foreach (var t in comps.EnumerateArray())
                {
                    var team = t.GetProperty("team");
                    string name = Str(team, "shortDisplayName"); if (name.Length == 0) name = Str(team, "displayName");
                    int score = -1;
                    if (t.TryGetProperty("score", out var sc))
                    {
                        if (sc.ValueKind == JsonValueKind.Object && sc.TryGetProperty("value", out var sv) && sv.ValueKind == JsonValueKind.Number) score = (int)sv.GetDouble();
                        else if (sc.ValueKind == JsonValueKind.String && int.TryParse(sc.GetString(), out var si)) score = si;
                    }
                    if (Str(t, "homeAway") == "away") { aName = name; aTag = Str(team, "abbreviation"); aId = Str(team, "id"); @as = score; }
                    else { hName = name; hTag = Str(team, "abbreviation"); hId = Str(team, "id"); hs = score; }
                }
            if (state == "pre") { hs = -1; @as = -1; }
            string compName = e.TryGetProperty("seasonType", out var stp) ? Str(stp, "abbreviation") : comp;
            res.Add(new TeamFixture(Str(e, "id"), leagueId, Leagues.Find(leagueId).Name, hName, hTag, aName, aTag, start, venue, state, hs, @as, hId, aId));
        }
        return res;
    }

    /// <summary>Last five results of a team from a match summary ("lastFiveGames"), oldest first: 'W', 'D', 'L'.</summary>
    public static List<char> ParseForm(string summaryJson, string teamTag)
    {
        var res = new List<char>();
        using var doc = JsonDocument.Parse(summaryJson);
        if (!doc.RootElement.TryGetProperty("lastFiveGames", out var l5) || l5.ValueKind != JsonValueKind.Array) return res;
        foreach (var t in l5.EnumerateArray())
        {
            if (!t.TryGetProperty("team", out var team) || !string.Equals(Str(team, "abbreviation"), teamTag, StringComparison.OrdinalIgnoreCase)) continue;
            if (t.TryGetProperty("events", out var evs))
                foreach (var e in evs.EnumerateArray())
                {
                    string r = Str(e, "gameResult");
                    if (r.Length == 1 && "WDL".Contains(r[0])) res.Add(r[0]);
                }
        }
        res.Reverse();      // the feed lists the newest first
        return res;
    }

    /// <summary>Headlines from a match summary ("news.articles"), newest first, at most <paramref name="max"/>.</summary>
    public static List<string> ParseNews(string summaryJson, int max = 3)
    {
        var res = new List<string>();
        using var doc = JsonDocument.Parse(summaryJson);
        if (doc.RootElement.TryGetProperty("news", out var n) && n.ValueKind == JsonValueKind.Object && n.TryGetProperty("articles", out var arts))
            foreach (var a in arts.EnumerateArray())
            {
                string h = Str(a, "headline");
                if (h.Length > 0 && !res.Contains(h)) res.Add(h);
                if (res.Count >= max) break;
            }
        return res;
    }

    /// <summary>The coming fixtures of all competitions, merged, de-duplicated, in order.</summary>
    public static List<TeamFixture> Merge(IEnumerable<TeamFixture> all, DateTime nowUtc) =>
        all.GroupBy(f => f.Id).Select(g => g.First()).Where(f => f.StartUtc > nowUtc.AddHours(-3)).OrderBy(f => f.StartUtc).ToList();

    /// <summary>"Sat 6 Dec 17:15 · Athletic (A) · LaLiga".</summary>
    public static string Line(TeamFixture f, string myTag)
    {
        bool home = string.Equals(f.HomeTag, myTag, StringComparison.OrdinalIgnoreCase);
        string opp = home ? f.Away : f.Home;
        return $"{f.StartUtc.ToLocalTime().ToString("ddd d MMM ", CultureInfo.InvariantCulture) + Formatters.Time(f.StartUtc.ToLocalTime())} · {opp} ({(home ? "H" : "A")}) · {f.Competition}";
    }

    /// <summary>"W W D L W" with the newest on the right.</summary>
    public static string FormText(IReadOnlyList<char> form) => string.Join(" ", form);

    /// <summary>One calendar file with every coming match (each with a reminder 30 minutes before), for your calendar app.</summary>
    public static string SeasonIcs(string team, IEnumerable<TeamFixture> fixtures, DateTime nowUtc)
    {
        string Esc(string s) => s.Replace("\\", "\\\\").Replace(";", "\\;").Replace(",", "\\,").Replace("\n", "\\n");
        var sb = new StringBuilder();
        sb.Append("BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//PC Dynamic Island//EN\r\nX-WR-CALNAME:").Append(Esc(team)).Append("\r\n");
        foreach (var f in fixtures)
        {
            sb.Append("BEGIN:VEVENT\r\n");
            sb.Append("UID:").Append(f.Id).Append("@pcdynamicisland-football\r\n");
            sb.Append("DTSTAMP:").Append(nowUtc.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture)).Append("\r\n");
            sb.Append("DTSTART:").Append(f.StartUtc.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture)).Append("\r\n");
            sb.Append("DTEND:").Append(f.StartUtc.AddMinutes(115).ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture)).Append("\r\n");
            sb.Append("SUMMARY:").Append(Esc($"⚽ {f.Home} v {f.Away}")).Append("\r\n");
            sb.Append("LOCATION:").Append(Esc(f.Venue)).Append("\r\n");
            sb.Append("DESCRIPTION:").Append(Esc(f.Competition)).Append("\r\n");
            sb.Append("BEGIN:VALARM\r\nTRIGGER:-PT30M\r\nACTION:DISPLAY\r\nDESCRIPTION:").Append(Esc($"{f.Home} v {f.Away}")).Append("\r\nEND:VALARM\r\n");
            sb.Append("END:VEVENT\r\n");
        }
        sb.Append("END:VCALENDAR\r\n");
        return sb.ToString();
    }

    /// <summary>The team in the followed leagues' tables whose name matches my team setting (first followed name wins).</summary>
    public static (string TeamId, string Name, string Tag, int Rank, int Points, string LeagueId)? FindInTables(
        IEnumerable<(string LeagueId, IReadOnlyList<TableRow> Rows)> tables, string myTeams)
    {
        foreach (var raw in myTeams.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            foreach (var (lg, rows) in tables)
                foreach (var r in rows)
                    if (r.TeamId.Length > 0 && (r.Team.Contains(raw, StringComparison.OrdinalIgnoreCase) || r.Tag.Equals(raw, StringComparison.OrdinalIgnoreCase)))
                        return (r.TeamId, r.Team, r.Tag, r.Rank, r.Points, lg);
        return null;
    }

    /// <summary>"2nd in LaLiga · 31 pts · 2 behind Barcelona" (or "· 4 ahead of Atlético" for the leader).</summary>
    public static string Standing(IReadOnlyList<TableRow> rows, string teamId, string leagueName)
    {
        int i = rows.ToList().FindIndex(r => r.TeamId == teamId);
        if (i < 0) return "";
        var me = rows[i];
        string ord = me.Rank switch { 1 => "1st", 2 => "2nd", 3 => "3rd", var n => n + "th" };
        string gap = i > 0 ? $" · {rows[i - 1].Points - me.Points} behind {rows[i - 1].Team}"
            : rows.Count > 1 ? $" · {me.Points - rows[1].Points} ahead of {rows[1].Team}" : "";
        return $"{ord} in {leagueName} · {me.Points} pts{gap}";
    }
}

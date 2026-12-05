using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace PCDynamicIsland.Core;

/// <summary>A followable competition. GoalStyle: 0 confetti, 1 stars (European nights), 2 fireworks (international tournaments).</summary>
public sealed record League(string Id, string Name, string Short, uint Argb, int GoalStyle);

public static class Leagues
{
    /// <summary>Competitions available from the free ESPN feed (the Egyptian league is not in it; Al Ahly / Zamalek appear in CAF competitions).</summary>
    public static readonly League[] All =
    {
        new("eng.1", "Premier League", "PL", 0xFFE9_0052, 0),
        new("esp.1", "LaLiga", "LL", 0xFFFF_4B44, 0),
        new("ita.1", "Serie A", "SA", 0xFF00_8FD7, 0),
        new("ger.1", "Bundesliga", "BL", 0xFFD2_0515, 0),
        new("fra.1", "Ligue 1", "L1", 0xFFDA_E025, 0),
        new("uefa.champions", "Champions League", "UCL", 0xFF3B_6FF5, 1),
        new("uefa.europa", "Europa League", "UEL", 0xFFF6_8E00, 1),
        new("uefa.europa.conf", "Conference League", "UECL", 0xFF00_BE14, 1),
        new("caf.champions", "CAF Champions League", "CAF", 0xFF0B_A84A, 1),
        new("caf.confed", "CAF Confederation Cup", "CAFCC", 0xFFC8_9B3C, 1),
        new("ksa.1", "Saudi Pro League", "SPL", 0xFF00_A86B, 0),
        new("ned.1", "Eredivisie", "ERE", 0xFFFF_6200, 0),
        new("por.1", "Liga Portugal", "LP", 0xFF00_3F9F, 0),
        new("eng.fa", "FA Cup", "FAC", 0xFFC8_102E, 0),
        new("fifa.world", "World Cup", "WC", 0xFF8A_1538, 2),
        new("caf.nations", "Africa Cup of Nations", "AFCON", 0xFF00_9A44, 2),
        new("fifa.cwc", "Club World Cup", "CWC", 0xFFC9_A227, 2),
    };

    public static League Find(string id) => All.FirstOrDefault(l => l.Id == id) ?? new League(id, id, id, 0xFF5A_C8FA, 0);
}

/// <summary>A goal. <paramref name="AthleteId"/> = ESPN athlete id (for the shirt picture when no photo is found).</summary>
public sealed record GoalInfo(string Scorer, string Minute, bool ForHome, bool OwnGoal, bool Penalty, string AthleteId = "");
public sealed record CardInfo(string Player, string Minute, bool ForHome);

public sealed record FootballMatch(string Id, string LeagueId, string Home, string HomeTag, uint HomeArgb, int HomeScore,
    string Away, string AwayTag, uint AwayArgb, int AwayScore, string State, string StatusName, string Clock, string Detail,
    DateTime StartUtc, IReadOnlyList<GoalInfo> Goals, IReadOnlyList<CardInfo> RedCards, string HomeId = "", string AwayId = "",
    IReadOnlyList<CardInfo>? YellowCards = null, IReadOnlyList<CardInfo>? MissedPenalties = null, int HomePens = -1, int AwayPens = -1)
{
    /// <summary>A penalty shootout has started (or decided the match): ESPN's shootout score is there, or the status says so.</summary>
    public bool Shootout => HomePens >= 0 || AwayPens >= 0 || StatusName.Contains("SHOOTOUT", StringComparison.OrdinalIgnoreCase);
    public IReadOnlyList<CardInfo> Yellows => YellowCards ?? Array.Empty<CardInfo>();
    public IReadOnlyList<CardInfo> PenaltyMisses => MissedPenalties ?? Array.Empty<CardInfo>();
    /// <summary>Team crest (ESPN CDN, 500 px); empty without a team id.</summary>
    public static string LogoUrl(string teamId) => teamId.Length > 0 && teamId.All(char.IsDigit) ? $"https://a.espncdn.com/i/teamlogos/soccer/500/{teamId}.png" : "";
    public bool Live => State == "in";
    public bool Finished => State == "post";
    public bool HalfTime => StatusName == "STATUS_HALFTIME";
    /// <summary>"LIV 2 – 1 MCI" (or "LIV – MCI 20:00" before kick-off, local time).</summary>
    public string ScoreLine => State == "pre" ? $"{HomeTag} – {AwayTag}  {Formatters.Time(StartUtc.ToLocalTime())}" : $"{HomeTag} {HomeScore} – {AwayScore} {AwayTag}";
    public string Status => Live ? (HalfTime ? "HT" : Clock) : Finished ? "FT" : Formatters.DayTime(StartUtc.ToLocalTime());
}

/// <summary>Kind: kickoff | goal | yellow | red | penmiss | halftime | fulltime.</summary>
public sealed record MatchChange(FootballMatch Match, string Kind, GoalInfo? Goal = null, CardInfo? Card = null);

/// <summary>One line of the full-time stats: "Possession 59 | 41". <paramref name="Percent"/> = the values are percentages.</summary>
public sealed record MatchStat(string Label, double Home, double Away, bool Percent);

/// <summary>A row of a league table. <paramref name="Move"/>: places gained (+) or lost (-) as it stands while matches are live;
/// <paramref name="Live"/>: the team is playing right now.</summary>
public sealed record TableRow(int Rank, string Tag, string Team, int Played, int Points, int GoalDiff, string TeamId = "", int Move = 0, bool Live = false);

/// <summary>Parses the ESPN soccer scoreboard / standings JSON and works out what changed between two polls. Pure logic.</summary>
public static class Football
{
    public static List<FootballMatch> ParseScoreboard(string json, string leagueId)
    {
        var res = new List<FootballMatch>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("events", out var events) || events.ValueKind != JsonValueKind.Array) return res;
        foreach (var e in events.EnumerateArray())
        {
            try
            {
                var c = e.GetProperty("competitions")[0];
                JsonElement? home = null, away = null;
                foreach (var t in c.GetProperty("competitors").EnumerateArray())
                    if (Str(t, "homeAway") == "home") home = t; else away = t;
                if (home == null || away == null) continue;
                var st = c.TryGetProperty("status", out var s1) ? s1 : e.GetProperty("status");
                var type = st.GetProperty("type");
                string homeId = Str(home.Value.GetProperty("team"), "id");
                var goals = new List<GoalInfo>(); var reds = new List<CardInfo>(); var yellows = new List<CardInfo>(); var misses = new List<CardInfo>();
                if (c.TryGetProperty("details", out var det) && det.ValueKind == JsonValueKind.Array)
                    foreach (var d in det.EnumerateArray())
                    {
                        // shootout kicks are listed as "scoring plays" too: they are not goals (the shootout card shows them)
                        if (Bool(d, "shootout")) continue;
                        bool hasAth = d.TryGetProperty("athletesInvolved", out var ath) && ath.ValueKind == JsonValueKind.Array && ath.GetArrayLength() > 0;
                        string who = hasAth ? Str(ath[0], "displayName") : "";
                        string athId = hasAth ? Str(ath[0], "id") : "";
                        string minute = d.TryGetProperty("clock", out var cl) ? Str(cl, "displayValue") : "";
                        bool forHome = d.TryGetProperty("team", out var tm) && Str(tm, "id") == homeId;
                        string text = d.TryGetProperty("type", out var ty) ? Str(ty, "text") : "";
                        if (Bool(d, "scoringPlay"))
                        {
                            // ESPN credits an own goal to the team that benefits
                            goals.Add(new GoalInfo(who, minute, forHome, Bool(d, "ownGoal"), Bool(d, "penaltyKick"), athId));
                        }
                        else if (text.Contains("Red Card", StringComparison.OrdinalIgnoreCase) || Bool(d, "redCard"))
                            reds.Add(new CardInfo(who, minute, forHome));
                        else if (text.Contains("Yellow Card", StringComparison.OrdinalIgnoreCase) || Bool(d, "yellowCard"))
                            yellows.Add(new CardInfo(who, minute, forHome));
                        else if (text.Contains("Penalty", StringComparison.OrdinalIgnoreCase)
                                 && (text.Contains("Miss", StringComparison.OrdinalIgnoreCase) || text.Contains("Saved", StringComparison.OrdinalIgnoreCase)))
                            misses.Add(new CardInfo(who, minute, forHome));
                    }
                DateTime.TryParse(Str(e, "date"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var start);
                res.Add(new FootballMatch(Str(e, "id"), leagueId,
                    TeamName(home.Value), Tag(home.Value), Color(home.Value), Score(home.Value),
                    TeamName(away.Value), Tag(away.Value), Color(away.Value), Score(away.Value),
                    Str(type, "state"), Str(type, "name"), Str(st, "displayClock"), Str(type, "shortDetail"),
                    start, goals, reds, homeId, Str(away.Value.GetProperty("team"), "id"), yellows, misses, Pens(home.Value), Pens(away.Value)));
            }
            catch (Exception) { /* one malformed event must not hide the others */ }
        }
        return res;
    }

    public static List<TableRow> ParseStandings(string json)
    {
        var res = new List<TableRow>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("children", out var ch) || ch.GetArrayLength() == 0) return res;
        var entries = ch[0].GetProperty("standings").GetProperty("entries");
        foreach (var en in entries.EnumerateArray())
        {
            var team = en.GetProperty("team");
            int Stat(string name)
            {
                foreach (var s in en.GetProperty("stats").EnumerateArray())
                    if (Str(s, "name") == name && s.TryGetProperty("value", out var v) && v.TryGetDouble(out var d)) return (int)Math.Round(d);
                return 0;
            }
            res.Add(new TableRow(Stat("rank"), Str(team, "abbreviation"), Str(team, "shortDisplayName") is { Length: > 0 } sn ? sn : Str(team, "displayName"),
                Stat("gamesPlayed"), Stat("points"), Stat("pointDifferential"), Str(team, "id")));
        }
        res.Sort((a, b) => a.Rank.CompareTo(b.Rank));
        return res;
    }

    /// <summary>What happened between two snapshots of the same match. null old = first sight: nothing is reported, so starting the app
    /// mid-match does not replay every goal.</summary>
    public static List<MatchChange> Diff(FootballMatch? old, FootballMatch now)
    {
        var res = new List<MatchChange>();
        if (old == null) return res;
        if (old.State == "pre" && now.State == "in") res.Add(new MatchChange(now, "kickoff"));
        // every goal is announced once: as soon as the score moves (the scorer may not be known yet), or when its details arrive,
        // whichever comes first; details that arrive for a goal already announced only fill in the scorer ("scorer")
        int announced = Math.Max(old.Goals.Count, old.HomeScore + old.AwayScore);
        for (int i = old.Goals.Count; i < now.Goals.Count; i++)
            res.Add(new MatchChange(now, i < announced ? "scorer" : "goal", now.Goals[i]));
        int extra = now.HomeScore + now.AwayScore - Math.Max(announced, now.Goals.Count);
        for (int i = 0; i < extra; i++)
            res.Add(new MatchChange(now, "goal", new GoalInfo("", now.Clock, now.HomeScore > old.HomeScore, false, false)));   // score moved before the details did
        for (int i = old.Yellows.Count; i < now.Yellows.Count; i++) res.Add(new MatchChange(now, "yellow", Card: now.Yellows[i]));
        for (int i = old.RedCards.Count; i < now.RedCards.Count; i++) res.Add(new MatchChange(now, "red", Card: now.RedCards[i]));
        for (int i = old.PenaltyMisses.Count; i < now.PenaltyMisses.Count; i++) res.Add(new MatchChange(now, "penmiss", Card: now.PenaltyMisses[i]));
        // the score went back: VAR took a goal away (the side whose score dropped; the goal's details if they were known)
        if (old.State == "in" && now.State == "in")
        {
            bool homeDown = now.HomeScore < old.HomeScore, awayDown = now.AwayScore < old.AwayScore;
            if (homeDown || awayDown)
            {
                var gone = old.Goals.LastOrDefault(g => g.ForHome == homeDown && !now.Goals.Contains(g));
                res.Add(new MatchChange(now, "var", gone ?? new GoalInfo("", now.Clock, homeDown, false, false)));
            }
        }
        if (!old.HalfTime && now.HalfTime) res.Add(new MatchChange(now, "halftime"));
        // penalties: once when the shootout starts (the shootout card then follows every kick)
        if (!old.Shootout && now.Shootout && now.State == "in") res.Add(new MatchChange(now, "shootout"));
        if (old.State == "in" && now.State == "post") res.Add(new MatchChange(now, "fulltime"));
        return res;
    }

    /// <summary>Starting XIs from the ESPN match summary ("rosters"). null = not published yet (no starters).</summary>
    public static (TeamLineup Home, TeamLineup Away)? ParseLineups(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("rosters", out var rs) || rs.ValueKind != JsonValueKind.Array) return null;
        TeamLineup? home = null, away = null;
        foreach (var r in rs.EnumerateArray())
        {
            var xi = new List<(int Place, LineupPlayer P)>();
            if (r.TryGetProperty("roster", out var list) && list.ValueKind == JsonValueKind.Array)
                foreach (var p in list.EnumerateArray())
                {
                    if (!(p.TryGetProperty("starter", out var st) && st.ValueKind == JsonValueKind.True)) continue;
                    string name = p.TryGetProperty("athlete", out var a) ? Str(a, "displayName") : "";
                    string pos = p.TryGetProperty("position", out var po) ? Str(po, "abbreviation") : "";
                    int.TryParse(Str(p, "formationPlace"), out int place);
                    xi.Add((place == 0 ? 99 : place, new LineupPlayer(name, Str(p, "jersey"), pos)));
                }
            var team = new TeamLineup(Str(r, "formation"), xi.OrderBy(x => x.Place).Select(x => x.P).ToList());
            if (Str(r, "homeAway") == "away") away = team; else home ??= team;
        }
        if (home is not { XI.Count: > 0 } && away is not { XI.Count: > 0 }) return null;
        return (home ?? new TeamLineup("", Array.Empty<LineupPlayer>()), away ?? new TeamLineup("", Array.Empty<LineupPlayer>()));
    }

    private static readonly (string Key, string Label, bool Pct)[] StatKeys =
    {
        ("possessionPct", "Possession", true), ("totalShots", "Shots", false), ("shotsOnTarget", "On target", false),
        ("wonCorners", "Corners", false), ("foulsCommitted", "Fouls", false),
    };

    /// <summary>Full-time stats from the ESPN match summary ("boxscore.teams[].statistics"); empty when not published.</summary>
    public static List<MatchStat> ParseStats(string json)
    {
        var res = new List<MatchStat>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("boxscore", out var bx) || !bx.TryGetProperty("teams", out var teams) || teams.ValueKind != JsonValueKind.Array) return res;
        Dictionary<string, double>? home = null, away = null;
        foreach (var t in teams.EnumerateArray())
        {
            var map = new Dictionary<string, double>();
            if (t.TryGetProperty("statistics", out var st) && st.ValueKind == JsonValueKind.Array)
                foreach (var x in st.EnumerateArray())
                    if (double.TryParse(Str(x, "displayValue"), NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) map[Str(x, "name")] = v;
            if (Str(t, "homeAway") == "away") away = map; else home ??= map;
        }
        if (home == null || away == null) return res;
        foreach (var (key, label, pct) in StatKeys)
            if (home.TryGetValue(key, out var h) && away.TryGetValue(key, out var a)) res.Add(new MatchStat(label, h, a, pct));
        return res;
    }

    /// <summary>True if the team name / short tag matches one of the user's teams (comma separated, case-insensitive, partial names allowed).</summary>
    public static bool IsFollowed(FootballMatch m, string teams)
    {
        if (string.IsNullOrWhiteSpace(teams)) return false;
        foreach (var raw in teams.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (m.Home.Contains(raw, StringComparison.OrdinalIgnoreCase) || m.Away.Contains(raw, StringComparison.OrdinalIgnoreCase)
                || m.HomeTag.Equals(raw, StringComparison.OrdinalIgnoreCase) || m.AwayTag.Equals(raw, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static string Str(JsonElement e, string p) => e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    private static bool Bool(JsonElement e, string p) => e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.True;
    private static int Score(JsonElement t) => int.TryParse(Str(t, "score"), out var s) ? s : 0;
    /// <summary>ESPN's "shootoutScore" (a number), or -1 when there is no shootout.</summary>
    private static int Pens(JsonElement t) => t.TryGetProperty("shootoutScore", out var v) && v.ValueKind == JsonValueKind.Number ? (int)Math.Round(v.GetDouble()) : -1;
    private static string TeamName(JsonElement t) { var tm = t.GetProperty("team"); var n = Str(tm, "shortDisplayName"); return n.Length > 0 ? n : Str(tm, "displayName"); }
    private static string Tag(JsonElement t) { var a = Str(t.GetProperty("team"), "abbreviation"); return a.Length > 0 ? a : TeamName(t)[..Math.Min(3, TeamName(t).Length)].ToUpperInvariant(); }

    /// <summary>Team colour; a near-white or near-black primary colour falls back to the alternate one so it shows on the black island.</summary>
    private static uint Color(JsonElement t)
    {
        var tm = t.GetProperty("team");
        uint? Parse(string hex) => uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v) && hex.Length == 6 ? 0xFF000000 | v : null;
        var main = Parse(Str(tm, "color")); var alt = Parse(Str(tm, "alternateColor"));
        static bool Dark(uint c) => ((c >> 16 & 0xFF) + (c >> 8 & 0xFF) + (c & 0xFF)) < 90;
        if (main is { } m && !Dark(m)) return m;
        if (alt is { } a && !Dark(a)) return a;
        return main ?? 0xFFFFFFFF;
    }
}

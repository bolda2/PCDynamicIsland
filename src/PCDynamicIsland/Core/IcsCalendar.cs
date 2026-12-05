using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace PCDynamicIsland.Core;

/// <summary>One VEVENT from an iCalendar (.ics) feed. Times are already converted to the PC's local time.</summary>
public sealed record CalEvent(string Uid, string Summary, string Location, string Description, DateTime Start, TimeSpan Length,
    bool AllDay, string Rrule, IReadOnlyList<DateTime> ExDates, DateTime? RecurrenceId, bool Cancelled);

/// <summary>A concrete meeting (one occurrence of an event), local time.</summary>
public sealed record CalOccurrence(string Summary, string Location, DateTime Start, DateTime End, string JoinUrl)
{
    public string Key => $"{Summary}|{Start:yyyyMMddHHmm}";
}

/// <summary>
/// Minimal iCalendar reader for "next meeting": line unfolding, DTSTART/DTEND/DURATION (UTC, TZID or floating), all-day events,
/// RRULE (DAILY / WEEKLY with BYDAY / MONTHLY / YEARLY with INTERVAL, COUNT, UNTIL), EXDATE, RECURRENCE-ID overrides and
/// cancelled events. Works with the secret iCal address of Google Calendar and Outlook's published calendar link. Pure logic.
/// </summary>
public static class IcsCalendar
{
    public static List<CalEvent> Parse(string ics)
    {
        var list = new List<CalEvent>();
        if (string.IsNullOrEmpty(ics)) return list;
        var lines = Unfold(ics);
        Dictionary<string, (string Params, string Value)>? cur = null;
        var exdates = new List<DateTime>();
        foreach (var line in lines)
        {
            if (line.Equals("BEGIN:VEVENT", StringComparison.OrdinalIgnoreCase)) { cur = new(StringComparer.OrdinalIgnoreCase); exdates = new(); continue; }
            if (cur == null) continue;
            if (line.Equals("END:VEVENT", StringComparison.OrdinalIgnoreCase))
            {
                var ev = Build(cur, exdates);
                if (ev != null) list.Add(ev);
                cur = null; continue;
            }
            if (!SplitProp(line, out var name, out var pars, out var value)) continue;
            if (name.Equals("EXDATE", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var v in value.Split(',')) if (TryParseDate(pars, v, out var d, out _)) exdates.Add(d);
                continue;
            }
            if (name.Equals("BEGIN", StringComparison.OrdinalIgnoreCase)) { cur["__nested"] = ("", value); continue; }   // VALARM etc.
            if (cur.ContainsKey("__nested")) { if (name.Equals("END", StringComparison.OrdinalIgnoreCase)) cur.Remove("__nested"); continue; }
            cur.TryAdd(name, (pars, value));
        }
        return list;
    }

    private static CalEvent? Build(Dictionary<string, (string Params, string Value)> p, List<DateTime> exdates)
    {
        if (!p.TryGetValue("DTSTART", out var ds) || !TryParseDate(ds.Params, ds.Value, out var start, out bool allDay)) return null;
        TimeSpan len = allDay ? TimeSpan.FromDays(1) : TimeSpan.Zero;
        if (p.TryGetValue("DTEND", out var de) && TryParseDate(de.Params, de.Value, out var end, out _) && end >= start) len = end - start;
        else if (p.TryGetValue("DURATION", out var du)) { try { len = System.Xml.XmlConvert.ToTimeSpan(du.Value.Trim()); } catch { } }
        DateTime? recId = null;
        if (p.TryGetValue("RECURRENCE-ID", out var ri) && TryParseDate(ri.Params, ri.Value, out var rid, out _)) recId = rid;
        string Get(string k) => p.TryGetValue(k, out var v) ? Unescape(v.Value) : "";
        return new CalEvent(Get("UID"), Get("SUMMARY").Length > 0 ? Get("SUMMARY") : "(no title)", Get("LOCATION"), Get("DESCRIPTION"),
            start, len, allDay, p.TryGetValue("RRULE", out var rr) ? rr.Value : "", exdates.ToArray(), recId,
            Get("STATUS").Equals("CANCELLED", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Meetings (not all-day) that have not ended yet, starting within <paramref name="horizon"/>, earliest first.</summary>
    public static List<CalOccurrence> Upcoming(IEnumerable<CalEvent> events, DateTime now, TimeSpan horizon, int max = 10)
    {
        var all = events.ToList();
        var overridden = new HashSet<(string, DateTime)>(all.Where(e => e.RecurrenceId != null).Select(e => (e.Uid, Trunc(e.RecurrenceId!.Value))));
        var res = new List<CalOccurrence>();
        DateTime until = now + horizon;
        foreach (var e in all)
        {
            if (e.AllDay) continue;
            IEnumerable<DateTime> starts = e.Rrule.Length > 0 && e.RecurrenceId == null ? Expand(e, now - e.Length - TimeSpan.FromMinutes(1), until) : new[] { e.Start };
            foreach (var s in starts)
            {
                var end = s + e.Length;
                bool live = e.Length > TimeSpan.Zero ? end > now : s > now - TimeSpan.FromMinutes(1);
                if (!live || s > until) continue;
                if (e.Cancelled) continue;
                if (e.RecurrenceId == null && overridden.Contains((e.Uid, Trunc(s)))) continue;
                if (e.ExDates.Any(x => Math.Abs((x - s).TotalMinutes) < 1)) continue;
                res.Add(new CalOccurrence(e.Summary, e.Location, s, end, FindJoinUrl(e.Location + "\n" + e.Description)));
            }
        }
        return res.OrderBy(o => o.Start).ThenBy(o => o.Summary, StringComparer.Ordinal)
                  .GroupBy(o => o.Key).Select(g => g.First()).Take(max).ToList();
    }

    private static DateTime Trunc(DateTime d) => new(d.Year, d.Month, d.Day, d.Hour, d.Minute, 0);

    /// <summary>Occurrence start times of a recurring event between from..to (capped; never loops forever).</summary>
    public static IEnumerable<DateTime> Expand(CalEvent e, DateTime from, DateTime to)
    {
        var r = e.Rrule.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Split('=', 2)).Where(x => x.Length == 2)
            .ToDictionary(x => x[0].Trim().ToUpperInvariant(), x => x[1].Trim(), StringComparer.OrdinalIgnoreCase);
        string freq = r.TryGetValue("FREQ", out var f) ? f.ToUpperInvariant() : "";
        int interval = r.TryGetValue("INTERVAL", out var iv) && int.TryParse(iv, out var ivn) && ivn > 0 ? ivn : 1;
        int count = r.TryGetValue("COUNT", out var c) && int.TryParse(c, out var cn) && cn > 0 ? cn : int.MaxValue;
        DateTime until = DateTime.MaxValue;
        if (r.TryGetValue("UNTIL", out var u) && TryParseDate("", u, out var ud, out bool udAll)) until = udAll ? ud.AddDays(1).AddTicks(-1) : ud;
        var byDay = r.TryGetValue("BYDAY", out var bd)
            ? bd.Split(',').Select(x => DayOf(x.Trim().TrimStart('+', '-', '0', '1', '2', '3', '4', '5', '6', '7', '8', '9'))).Where(x => x != null).Select(x => x!.Value).Distinct().OrderBy(x => ((int)x + 6) % 7).ToList()
            : new List<DayOfWeek>();

        int n = 0, guard = 0;
        IEnumerable<DateTime> Raw()
        {
            switch (freq)
            {
                case "DAILY":
                    for (var d = e.Start; ; d = d.AddDays(interval)) yield return d;
                case "WEEKLY":
                    if (byDay.Count == 0) { for (var d = e.Start; ; d = d.AddDays(7 * interval)) yield return d; }
                    var weekStart = e.Start.Date.AddDays(-(((int)e.Start.DayOfWeek + 6) % 7));
                    for (var w = weekStart; ; w = w.AddDays(7 * interval))
                        foreach (var day in byDay)
                        {
                            var d = w.AddDays(((int)day + 6) % 7) + e.Start.TimeOfDay;
                            if (d >= e.Start) yield return d;
                        }
                case "MONTHLY":
                    for (int k = 0; ; k += interval) { var d = e.Start.AddMonths(k); if (d.Day == e.Start.Day) yield return d; }
                case "YEARLY":
                    for (int k = 0; ; k += interval) yield return e.Start.AddYears(k);
                default:
                    yield return e.Start; yield break;
            }
        }
        foreach (var d in Raw())
        {
            if (++guard > 20000 || d > until || d > to || n >= count) yield break;
            n++;
            if (d >= from) yield return d;
        }
    }

    private static DayOfWeek? DayOf(string s) => s.ToUpperInvariant() switch
    {
        "MO" => DayOfWeek.Monday, "TU" => DayOfWeek.Tuesday, "WE" => DayOfWeek.Wednesday, "TH" => DayOfWeek.Thursday,
        "FR" => DayOfWeek.Friday, "SA" => DayOfWeek.Saturday, "SU" => DayOfWeek.Sunday, _ => null
    };

    private static readonly Regex JoinRx = new(@"https://[^\s""<>]*(teams\.microsoft\.com|teams\.live\.com|zoom\.us|meet\.google\.com|webex\.com|whereby\.com|gotomeeting\.com|meet\.jit\.si)[^\s""<>]*",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>The first online-meeting link (Teams, Zoom, Meet, Webex, ...) in the text, or "".</summary>
    public static string FindJoinUrl(string text)
    {
        var m = JoinRx.Match(text ?? "");
        return m.Success ? m.Value.TrimEnd('.', ',', ')', '>', ';') : "";
    }

    /// <summary>"in 12 min", "in 1 h 5 min", "now", "tomorrow 09:00", "Mon 14:00".</summary>
    public static string Relative(CalOccurrence o, DateTime now)
    {
        if (o.Start <= now) return o.End > now ? $"now · ends {Formatters.Time(o.End)}" : "now";
        var d = o.Start - now;
        if (d.TotalMinutes < 1) return "starting now";
        if (d.TotalMinutes < 60) return $"in {(int)Math.Ceiling(d.TotalMinutes)} min";
        if (d.TotalHours < 6) return $"in {(int)d.TotalHours} h {(d.Minutes > 0 ? d.Minutes + " min" : "")}".TrimEnd();
        if (o.Start.Date == now.Date) return $"today {Formatters.Time(o.Start)}";
        if (o.Start.Date == now.Date.AddDays(1)) return $"tomorrow {Formatters.Time(o.Start)}";
        return Formatters.DayTime(o.Start);
    }

    // ---------------------------------------------------------------- parsing helpers
    private static List<string> Unfold(string ics)
    {
        var res = new List<string>();
        foreach (var raw in ics.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            if (raw.Length > 0 && (raw[0] == ' ' || raw[0] == '\t') && res.Count > 0) res[^1] += raw.Substring(1);
            else res.Add(raw);
        }
        return res;
    }

    private static bool SplitProp(string line, out string name, out string pars, out string value)
    {
        name = pars = value = "";
        bool q = false; int colon = -1;
        for (int i = 0; i < line.Length; i++)
        {
            if (line[i] == '"') q = !q;
            else if (line[i] == ':' && !q) { colon = i; break; }
        }
        if (colon <= 0) return false;
        string head = line.Substring(0, colon);
        value = line.Substring(colon + 1);
        int semi = head.IndexOf(';');
        name = semi < 0 ? head : head.Substring(0, semi);
        pars = semi < 0 ? "" : head.Substring(semi + 1);
        return true;
    }

    private static string Unescape(string s)
    {
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '\\' && i + 1 < s.Length)
            {
                char n = s[++i];
                sb.Append(n is 'n' or 'N' ? '\n' : n);
            }
            else sb.Append(s[i]);
        }
        return sb.ToString();
    }

    /// <summary>Parses an iCalendar DATE / DATE-TIME (UTC "Z", TZID=..., or floating) into local time.</summary>
    public static bool TryParseDate(string pars, string value, out DateTime local, out bool allDay)
    {
        local = default; allDay = false;
        value = value.Trim();
        if (value.Length == 8 && DateTime.TryParseExact(value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
        { local = d; allDay = true; return true; }
        bool utc = value.EndsWith("Z", StringComparison.OrdinalIgnoreCase);
        string v = utc ? value[..^1] : value;
        if (!DateTime.TryParseExact(v, new[] { "yyyyMMdd'T'HHmmss", "yyyyMMdd'T'HHmm" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) return false;
        if (utc) { local = DateTime.SpecifyKind(t, DateTimeKind.Utc).ToLocalTime(); local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified); return true; }
        string? tzid = null;
        foreach (var p in pars.Split(';'))
            if (p.StartsWith("TZID=", StringComparison.OrdinalIgnoreCase)) tzid = p.Substring(5).Trim('"');
        if (tzid != null)
        {
            try
            {
                var tz = TimeZoneInfo.FindSystemTimeZoneById(tzid);
                local = DateTime.SpecifyKind(TimeZoneInfo.ConvertTime(DateTime.SpecifyKind(t, DateTimeKind.Unspecified), tz, TimeZoneInfo.Local), DateTimeKind.Unspecified);
                return true;
            }
            catch { /* unknown zone id: treat as local */ }
        }
        local = t;
        return true;
    }
}

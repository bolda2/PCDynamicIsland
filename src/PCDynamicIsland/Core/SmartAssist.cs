using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace PCDynamicIsland.Core;

// ====================================================================== smart clipboard
public enum ClipKind { None, Meeting, Otp, Tracking, Money, Translate, Article }

/// <summary>What a copied text is: Value = the useful part (link, code, tracking number, amount), Extra = service / currency / URL.</summary>
public sealed record ClipInsight(ClipKind Kind, string Value, string Extra = "");

/// <summary>Understands what you just copied, locally (no network): a meeting link, a one-time code, a parcel tracking number,
/// an amount in a foreign currency, or an English sentence worth translating. Pure logic.</summary>
public static class SmartClip
{
    private static readonly (Regex Re, string Name)[] Meetings =
    {
        (new Regex(@"https?://[\w.-]*zoom\.us/(j|my|w)/[^\s""'<>]+", RegexOptions.IgnoreCase), "Zoom"),
        (new Regex(@"https?://meet\.google\.com/[a-z]{3}-[a-z]{4}-[a-z]{3}[^\s""'<>]*", RegexOptions.IgnoreCase), "Google Meet"),
        (new Regex(@"https?://teams\.(microsoft|live)\.com/(l/meetup-join|meet)/[^\s""'<>]+", RegexOptions.IgnoreCase), "Teams"),
        (new Regex(@"https?://(www\.)?(discord\.gg|discord\.com/invite)/[^\s""'<>]+", RegexOptions.IgnoreCase), "Discord"),
    };
    private static readonly Regex Code = new(@"(?<![\d-])(\d{4,8})(?![\d-])", RegexOptions.Compiled);
    private static readonly Regex CodeWords = new(@"code|otp|verif|passcode|pin\b|one[- ]time|رمز|كود|التحقق|تأكيد", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex[] Tracking =
    {
        new(@"\b1Z[0-9A-Z]{16}\b"),                 // UPS
        new(@"\b[A-Z]{2}\d{9}[A-Z]{2}\b"),          // UPU S10 (postal, Egypt Post, AliExpress...)
        new(@"\bJD\d{16,18}\b"),                    // DHL eCommerce
        new(@"\bTBA\d{12}\b"),                      // Amazon
    };
    private static readonly Regex Money = new(
        @"(?<c1>\$|€|£|USD|EUR|GBP|SAR|AED|KWD)\s?(?<a1>\d{1,3}(?:[,\s]\d{3})*(?:\.\d+)?|\d+(?:\.\d+)?)|(?<a2>\d{1,3}(?:,\d{3})*(?:\.\d+)?|\d+(?:\.\d+)?)\s?(?<c2>USD|EUR|GBP|SAR|AED|KWD|\$|€|£|dollars?|euros?)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static ClipInsight Analyze(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return new(ClipKind.None, "");
        string t = text.Trim();
        foreach (var (re, name) in Meetings) { var m = re.Match(t); if (m.Success) return new(ClipKind.Meeting, m.Value.TrimEnd('.', ',', ')'), name); }
        if (t.Length <= 200)
        {
            var codes = Code.Matches(t);
            if (codes.Count >= 1 && (t.All(char.IsDigit) || CodeWords.IsMatch(t)))
                return new(ClipKind.Otp, codes[0].Groups[1].Value);
        }
        foreach (var re in Tracking) { var m = re.Match(t); if (m.Success) return new(ClipKind.Tracking, m.Value, "https://parcelsapp.com/en/tracking/" + m.Value); }
        if (Summarizer.LooksLikeArticle(t)) return new(ClipKind.Article, t);
        if (t.Length <= 80)
        {
            var mm = Money.Match(t);
            if (mm.Success)
            {
                string amount = (mm.Groups["a1"].Success ? mm.Groups["a1"].Value : mm.Groups["a2"].Value).Replace(",", "").Replace(" ", "");
                string cur = Currency(mm.Groups["c1"].Success ? mm.Groups["c1"].Value : mm.Groups["c2"].Value);
                if (cur.Length > 0 && double.TryParse(amount, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0)
                    return new(ClipKind.Money, v.ToString(CultureInfo.InvariantCulture), cur);
            }
        }
        if (LooksEnglishSentence(t)) return new(ClipKind.Translate, t);
        return new(ClipKind.None, "");
    }

    public static string Currency(string s) => s.Trim().ToUpperInvariant() switch
    {
        "$" or "USD" or "DOLLAR" or "DOLLARS" => "USD", "€" or "EUR" or "EURO" or "EUROS" => "EUR", "£" or "GBP" => "GBP",
        "SAR" => "SAR", "AED" => "AED", "KWD" => "KWD", _ => ""
    };

    /// <summary>At least four words, mostly Latin letters, no link / code / path: a sentence, not data.</summary>
    public static bool LooksEnglishSentence(string t)
    {
        if (t.Length is < 15 or > 500 || t.Contains("://", StringComparison.Ordinal) || t.Contains('\\') || t.Contains('{') || t.Contains(';')) return false;
        var words = t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 4) return false;
        int letters = t.Count(char.IsLetter), latin = t.Count(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z');
        return letters > 0 && latin >= letters * 0.9 && letters >= t.Length * 0.6;
    }

    /// <summary>"$25" with rate 49.6 -> "≈ 1,240 EGP".</summary>
    public static string Convert(double amount, double rateToEgp) =>
        "≈ " + (amount * rateToEgp).ToString(amount * rateToEgp >= 100 ? "#,0" : "#,0.##", CultureInfo.InvariantCulture) + " EGP";
}

// ====================================================================== habits
/// <summary>
/// What the island learns from how you use the PC (kept only on this PC): when each app is first opened each day, productive
/// minutes per hour, late nights, and the usual GPU / CPU heat per app. From it come the "your usual apps?" suggestion,
/// the focus-hour nudge, a weekly late-night note and "hotter than usual" warnings. Pure logic.
/// </summary>
public sealed class HabitLog
{
    public Dictionary<string, Dictionary<string, int>> FirstSeen { get; set; } = new();      // day -> app -> minute of day
    public Dictionary<string, string> Paths { get; set; } = new(StringComparer.OrdinalIgnoreCase);   // app -> exe path
    public Dictionary<string, double[]> FocusMinutes { get; set; } = new();                   // day -> productive minutes per hour (24)
    public Dictionary<string, double> LateMinutes { get; set; } = new();                         // day -> active minutes 01:00-05:00
    public Dictionary<string, double[]> Heat { get; set; } = new(StringComparer.OrdinalIgnoreCase); // app -> [average °C, samples]
    public Dictionary<string, string> Shown { get; set; } = new();                            // nudge key -> day / slot shown
    public const int KeepDays = 21;

    private static readonly HashSet<string> Productive = new(StringComparer.OrdinalIgnoreCase)
    {
        "code", "devenv", "rider64", "idea64", "pycharm64", "studio64", "winword", "excel", "powerpnt", "onenote", "notion", "obsidian",
        "figma", "photoshop", "illustrator", "adobe premiere pro", "afterfx", "blender", "postman", "windowsterminal", "sublime_text", "notepad++"
    };
    public static bool IsProductive(string app) => Productive.Contains(AppThemes.Normalize(app));

    /// <summary>A 15-second sample of the app in front (the user is active).</summary>
    public void Sample(string app, string path, DateTime local, double seconds)
    {
        string a = AppThemes.Normalize(app);
        if (AppThemes.IsIgnored(a) || a == "explorer") return;
        // the hours after midnight belong to the evening before
        string day = UsageLog.DayKey(local.Hour < 5 ? local.AddDays(-1) : local);
        if (!FirstSeen.TryGetValue(day, out var fs)) FirstSeen[day] = fs = new(StringComparer.OrdinalIgnoreCase);
        int minute = local.Hour * 60 + local.Minute;
        if (local.Hour >= 5 && !fs.ContainsKey(a)) fs[a] = minute;
        if (path.Length > 0) Paths[a] = path;
        if (IsProductive(a))
        {
            string d = UsageLog.DayKey(local);
            if (!FocusMinutes.TryGetValue(d, out var h)) FocusMinutes[d] = h = new double[24];
            h[local.Hour] += seconds / 60;
        }
        if (local.Hour is >= 1 and < 5) LateMinutes[day] = (LateMinutes.TryGetValue(day, out var lm) ? lm : 0) + seconds / 60;
        Trim(local);
    }

    private void Trim(DateTime local)
    {
        string cut = UsageLog.DayKey(local.AddDays(-KeepDays));
        foreach (var k in FirstSeen.Keys.Where(k => string.CompareOrdinal(k, cut) < 0).ToList()) FirstSeen.Remove(k);
        foreach (var k in FocusMinutes.Keys.Where(k => string.CompareOrdinal(k, cut) < 0).ToList()) FocusMinutes.Remove(k);
        foreach (var k in LateMinutes.Keys.Where(k => string.CompareOrdinal(k, cut) < 0).ToList()) LateMinutes.Remove(k);
    }

    /// <summary>Apps you usually open around this time (on 3+ of the last 7 days, within 30 min) that aren't open yet today.
    /// Returns them only as a routine (2+ apps) or a very strong single habit (5+ days).</summary>
    public List<string> UsualNow(DateTime local, ISet<string> running)
    {
        string today = UsageLog.DayKey(local);
        int now = local.Hour * 60 + local.Minute;
        FirstSeen.TryGetValue(today, out var seenToday);
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int d = 1; d <= 7; d++)
        {
            if (!FirstSeen.TryGetValue(UsageLog.DayKey(local.AddDays(-d)), out var fs)) continue;
            foreach (var (app, min) in fs)
                if (Math.Abs(min - now) <= 30) counts[app] = (counts.TryGetValue(app, out var c) ? c : 0) + 1;
        }
        var apps = counts.Where(kv => kv.Value >= 3 && Paths.ContainsKey(kv.Key) && !running.Contains(kv.Key) && (seenToday == null || !seenToday.ContainsKey(kv.Key)))
            .OrderByDescending(kv => kv.Value).Select(kv => kv.Key).Take(4).ToList();
        if (apps.Count == 1 && counts[apps[0]] < 5) return new List<string>();
        return apps;
    }

    /// <summary>Your most productive hour over the last week (avg 25+ productive minutes), or -1.</summary>
    public int FocusHour(DateTime local)
    {
        var avg = new double[24]; int days = 0;
        for (int d = 1; d <= 7; d++)
            if (FocusMinutes.TryGetValue(UsageLog.DayKey(local.AddDays(-d)), out var h)) { days++; for (int i = 0; i < 24; i++) avg[i] += h[i]; }
        if (days < 3) return -1;
        int best = Enumerable.Range(0, 24).OrderByDescending(i => avg[i]).First();
        return avg[best] / days >= 25 ? best : -1;
    }

    /// <summary>Nights (of the last 7) with 20+ active minutes between 01:00 and 05:00.</summary>
    public int LateNights(DateTime local) =>
        Enumerable.Range(1, 7).Count(d => LateMinutes.TryGetValue(UsageLog.DayKey(local.AddDays(-d)), out var m) && m >= 20);

    /// <summary>Learns the usual temperature of an app (slow running average).</summary>
    public void LearnHeat(string app, double temp)
    {
        string a = AppThemes.Normalize(app);
        if (!Heat.TryGetValue(a, out var h)) Heat[a] = h = new double[] { temp, 0 };
        h[1] = Math.Min(h[1] + 1, 500);
        h[0] += (temp - h[0]) / Math.Max(10, h[1]);
    }

    /// <summary>Usual temperature once it is known well enough (40+ samples), else null.</summary>
    public double? UsualHeat(string app) => Heat.TryGetValue(AppThemes.Normalize(app), out var h) && h[1] >= 40 ? h[0] : null;

    /// <summary>True once per key per period (day, week...): records it.</summary>
    public bool Once(string key, string period)
    {
        if (Shown.TryGetValue(key, out var p) && p == period) return false;
        Shown[key] = period;
        return true;
    }
}

/// <summary>Running hotter than usual for this app: 8 °C+ above its own normal for two minutes.</summary>
public sealed class HeatWatch
{
    private DateTime? _since;
    public const double Margin = 8;
    public bool Update(double temp, double? usual, DateTime nowUtc)
    {
        if (usual == null || temp < usual + Margin || temp < 65) { _since = null; return false; }
        _since ??= nowUtc;
        if (nowUtc - _since.Value < TimeSpan.FromMinutes(2)) return false;
        _since = null;
        return true;
    }
}

// ====================================================================== protection
public static class DiskAdvice
{
    /// <summary>Low when under 10 % free or under 15 GB.</summary>
    public static bool Low(long free, long total) => total > 0 && (free < total / 10 || free < 15L * 1024 * 1024 * 1024);
}

public enum NetIssue { None, RouterDown, IspDown, HighPing }

public static class NetDoctor
{
    public const int HighPingMs = 150;
    /// <summary>Where the problem is: no answer from your router = Wi-Fi / cable / router; router fine but the internet silent = provider.</summary>
    public static NetIssue Diagnose(bool gatewayOk, bool internetOk, double pingMs) =>
        !internetOk ? (gatewayOk ? NetIssue.IspDown : NetIssue.RouterDown) : pingMs >= HighPingMs ? NetIssue.HighPing : NetIssue.None;

    public static string Explain(NetIssue i, double ms) => i switch
    {
        NetIssue.RouterDown => "Your router isn't answering - check Wi-Fi / the cable, or restart the router",
        NetIssue.IspDown => "Your router is fine - the internet provider is down",
        NetIssue.HighPing => $"Ping {Math.Round(ms)} ms - something is using the connection, or the line is busy",
        _ => ""
    };
}

/// <summary>Things that happened while a call kept the island quiet, told once the call ends.</summary>
public static class MissedRecap
{
    public static string Line(IslandRequest r) => r.Match is { Kind: MatchViewKind.Goal } mv && mv.Match is { } m
        ? $"⚽ {m.HomeTag} {m.HomeScore}-{m.AwayScore} {m.AwayTag} · {mv.Goal?.Scorer} {mv.Goal?.Minute}".Trim()
        : r.Kind == IslandKind.Notification ? $"🔔 {r.Title}" : r.Kind == IslandKind.Football ? $"⚽ {r.Title}" : "";
}

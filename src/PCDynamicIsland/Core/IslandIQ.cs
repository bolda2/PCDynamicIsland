using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PCDynamicIsland.Core;

// ====================================================================== Smart Awareness
/// <summary>What you are doing right now, from the app in front, the microphone and the keyboard (nothing is read from windows).</summary>
public enum ActivityMode { Normal, Work, Gaming, Watching, Meeting }

public static class Awareness
{
    private static readonly HashSet<string> Games = new(StringComparer.OrdinalIgnoreCase)
    {
        "valorant-win64-shipping", "valorant", "cs2", "csgo", "dota2", "leagueoflegends", "league of legends", "fortnitec lient-win64-shipping",
        "fortniteclient-win64-shipping", "r5apex", "r5apex_dx12", "eldenring", "gta5", "gtav", "rdr2", "minecraft", "javaw", "overwatch",
        "rocketleague", "fc25", "fc26", "fifa23", "efootball", "cod", "modernwarfare", "blackops6", "destiny2", "pubg", "tslgame", "rainbowsix",
        "eafc25", "eafc26", "fc27", "eafc27", "marvelrivals", "thefinals", "deadlock", "cyberpunk2077", "witcher3", "baldursgate3", "bg3", "palworld-win64-shipping",
    };
    private static readonly HashSet<string> Watch = new(StringComparer.OrdinalIgnoreCase)
    {
        "vlc", "iptvsmarterspro", "netflix", "primevideo", "disneyplus", "potplayer", "potplayermini64", "mpc-hc64", "mpc-be64", "kmplayer", "wmplayer", "video.ui", "microsoft.media.player",
    };
    private static readonly HashSet<string> WorkApps = new(StringComparer.OrdinalIgnoreCase)
    {
        "code", "devenv", "rider64", "idea64", "pycharm64", "webstorm64", "clion64", "sublime_text", "notepad++", "cursor", "windsurf",
        "winword", "excel", "powerpnt", "onenote", "notion", "obsidian", "figma", "photoshop", "illustrator", "afterfx", "premiere pro", "blender",
        "windowsterminal", "wt", "powershell", "cmd", "postman", "pgadmin4", "ssms", "datagrip64", "unity", "unrealeditor", "acrobat",
    };

    public static bool IsGame(string process) => Games.Contains(AppThemes.Normalize(process));

    /// <summary>Meeting (microphone in use) beats everything; then games, players, and work apps. "Work" only counts while you're typing
    /// or clicking (input in the last <c>activeSeconds</c>).</summary>
    public static ActivityMode Classify(string process, bool onCall, double idleSeconds, double activeSeconds = 20)
    {
        if (onCall) return ActivityMode.Meeting;
        string p = AppThemes.Normalize(process);
        if (Games.Contains(p)) return ActivityMode.Gaming;
        if (Watch.Contains(p)) return ActivityMode.Watching;
        if (WorkApps.Contains(p) && idleSeconds < activeSeconds) return ActivityMode.Work;
        return ActivityMode.Normal;
    }

    /// <summary>A short label for the mode banner.</summary>
    public static string Label(ActivityMode m) => m switch
    {
        ActivityMode.Gaming => "Gaming mode · only what matters",
        ActivityMode.Watching => "Watching · small and quiet",
        ActivityMode.Work => "Deep work · waits for a pause",
        ActivityMode.Meeting => "In a call · quiet",
        _ => "",
    };

    /// <summary>The resting pill's style that suits the mode (used when the app itself has no look): neon for games, glass for films,
    /// minimal while working.</summary>
    public static CompactStyle? StyleFor(ActivityMode m) => m switch
    {
        ActivityMode.Gaming => CompactStyle.Neon,
        ActivityMode.Watching => CompactStyle.Glass,
        ActivityMode.Work => CompactStyle.Minimal,
        _ => null,
    };
}

// ====================================================================== notification types
public enum NoticeType { Message, Mail, Social, Calendar, Warning, Success, Call, Other }

/// <summary>Each kind of notification has its own icon, colour and entrance: messages drop in, mail slides in like a letter, reminders
/// ring like a bell, warnings shake with a red edge, successes pop with a tick. Decided from the app name and the words. Pure logic.</summary>
public static class NoticeTypes
{
    private static readonly string[] Messengers = { "whatsapp", "telegram", "messenger", "signal", "discord", "slack", "teams", "viber", "line", "wechat", "skype", "phone link", "your phone" };
    private static readonly string[] Mailers = { "outlook", "mail", "gmail", "thunderbird", "proton" };
    private static readonly string[] Socials = { "instagram", "facebook", "twitter", "x", "tiktok", "snapchat", "linkedin", "reddit", "youtube", "threads" };

    public static NoticeType Classify(string app, string title, string message)
    {
        string a = app.ToLowerInvariant(), t = (title + " " + message).ToLowerInvariant();
        if (a is "reminder" or "timer" || a.Contains("calendar")) return NoticeType.Calendar;
        if (t.Contains("incoming call") || t.Contains("مكالمة واردة") || t.Contains("is calling")) return NoticeType.Call;
        if (Messengers.Any(m => a.Contains(m))) return NoticeType.Message;
        if (Mailers.Any(m => a.Contains(m))) return NoticeType.Mail;
        if (Socials.Any(s => a == s || a.StartsWith(s + " ") || a.Contains(s + ".com"))) return NoticeType.Social;
        if (Regex.IsMatch(t, @"\b(error|failed|failure|warning|low|critical|denied|blocked|virus|threat)\b") || t.Contains("فشل") || t.Contains("تحذير")) return NoticeType.Warning;
        if (Regex.IsMatch(t, @"\b(done|completed|complete|finished|success|installed|ready|saved|uploaded)\b") || t.Contains("تم ")) return NoticeType.Success;
        return NoticeType.Other;
    }

    /// <summary>Segoe Fluent icon, colour and entrance motion ("drop", "slide", "pop", "swing", "shake", "check", "ring", "fade").</summary>
    public static (string Glyph, uint Argb, string Motion) Look(NoticeType t) => t switch
    {
        NoticeType.Message => ("\uE8BD", 0xFF30D158, "drop"),
        NoticeType.Mail => ("\uE715", 0xFF0A84FF, "slide"),
        NoticeType.Social => ("\uE716", 0xFFFF375F, "pop"),
        NoticeType.Calendar => ("\uEA8F", 0xFFFF9F0A, "swing"),
        NoticeType.Warning => ("\uE7BA", 0xFFFF453A, "shake"),
        NoticeType.Success => ("\uE73E", 0xFF30D158, "check"),
        NoticeType.Call => ("\uE717", 0xFF30D158, "ring"),
        _ => ("\uE8BD", 0xFF5AC8FA, "fade"),
    };
}

// ====================================================================== Island IQ
public enum IQAction { Show, Glance, Drop, Defer }

/// <summary>What Island IQ decided for one request: how to show it, for how long, and whether its two buttons swap places.</summary>
public sealed record IQDecision(IQAction Action, double Seconds, bool SwapActions, string Reason);

/// <summary>
/// Island IQ: learns, per source (each app's notifications, clipboard cards, match cards, ...), whether you open / hover / use what it
/// shows or let it time out, and how long you look at it. From that it decides what deserves to open, what only shows as a small glance,
/// what just drops in silently, when to wait for a pause in your typing, how long to stay, and which button to offer first.
/// Urgent things (timers, reminders, meetings, warnings, priority 3+) always open. Everything stays on this PC. Pure logic.
/// </summary>
public sealed class IslandIQ
{
    public sealed class Stat
    {
        public double Engage { get; set; } = 0.5;     // moving average of "you used it" (1) vs "you let it time out" (0)
        public int Seen { get; set; }
        public double Dwell { get; set; }             // average seconds you kept it open when you engaged
        public int A1 { get; set; }
        public int A2 { get; set; }
        public DateTime LastUtc { get; set; }
    }

    /// <summary>The engine the app is using (Settings reads its explanation from here).</summary>
    public static IslandIQ? Current { get; set; }

    private readonly Dictionary<string, Stat> _stats = new(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyDictionary<string, Stat> Stats => _stats;
    private const double Rate = 0.22;
    public const int Warmup = 5;

    /// <summary>The thing being learned about: "n:WhatsApp", "clip", "dl", "match", "goal", ...</summary>
    public static string Source(IslandRequest r)
    {
        if (r.Key.StartsWith("n:", StringComparison.Ordinal)) return "n:" + r.Key[2..].Split('|')[0];
        int c = r.Key.IndexOf(':');
        string head = c > 0 ? r.Key[..c] : r.Key;
        return r.Kind + ":" + head;
    }

    /// <summary>Never learned away: things you asked for or must not miss.</summary>
    public static bool Urgent(IslandRequest r) =>
        r.Priority >= 3 || r.Kind is IslandKind.Timer or IslandKind.Focus or IslandKind.Calendar or IslandKind.Volume or IslandKind.Brightness
        || r.Key.StartsWith("n:reminder", StringComparison.Ordinal) || r.Key.StartsWith("n:timer", StringComparison.Ordinal)
        || r.Key.StartsWith("net:", StringComparison.Ordinal) || r.Key.StartsWith("bat:", StringComparison.Ordinal);

    public IQDecision Decide(IslandRequest r, ActivityMode mode, bool typingNow, bool quietHour)
    {
        double seconds = r.Seconds;
        bool urgent = Urgent(r);
        _stats.TryGetValue(Source(r), out var st);
        bool swap = st != null && !r.Expandable && r.Action1.Length > 0 && r.Action2.Length > 0 && st.A2 >= 3 && st.A2 > st.A1 * 2;
        if (urgent) return new IQDecision(IQAction.Show, seconds, swap, "urgent");

        // the situation first
        switch (mode)
        {
            case ActivityMode.Gaming: return new IQDecision(IQAction.Drop, 0, false, "gaming");
            case ActivityMode.Watching: return new IQDecision(IQAction.Glance, 3, false, "watching");
            case ActivityMode.Work when typingNow: return new IQDecision(IQAction.Defer, seconds, swap, "typing");
        }

        // then what you taught it
        if (st != null && st.Seen >= Warmup)
        {
            if (st.Engage < 0.12 && st.Seen >= 8) return new IQDecision(IQAction.Drop, 0, false, "you never open these");
            if (st.Engage < 0.28) return new IQDecision(IQAction.Glance, 3, false, "you rarely open these");
            // stay as long as you usually look, within reason
            double want = st.Dwell > 0 ? st.Dwell + 1.5 : seconds;
            seconds = Math.Clamp(seconds * (0.7 + 0.6 * st.Engage) * 0.5 + want * 0.5, 3, Math.Max(4, seconds * 1.6));
        }
        if (quietHour) return new IQDecision(IQAction.Glance, 3, false, "night");
        return new IQDecision(IQAction.Show, Math.Round(seconds, 1), swap, st == null || st.Seen < Warmup ? "learning" : "learned");
    }

    /// <summary>The card was shown and you clicked it, hovered it or used a button (true), or it timed out untouched (false).</summary>
    public void Learn(IslandRequest r, bool engaged, double dwellSeconds, int action, DateTime nowUtc)
    {
        if (Urgent(r)) return;
        string k = Source(r);
        if (!_stats.TryGetValue(k, out var st)) _stats[k] = st = new Stat();
        st.Seen++;
        st.Engage += ((engaged ? 1 : 0) - st.Engage) * Rate;
        if (engaged && dwellSeconds > 0) st.Dwell = st.Dwell <= 0 ? dwellSeconds : st.Dwell + (Math.Min(dwellSeconds, 30) - st.Dwell) * Rate;
        if (action == 1) st.A1++; else if (action == 2) st.A2++;
        st.LastUtc = nowUtc;
    }

    /// <summary>"WhatsApp · opens", "Telegram · icon only" for Settings.</summary>
    public List<string> Explain(int max = 8) => _stats.Where(p => p.Value.Seen >= Warmup).OrderByDescending(p => p.Value.Seen).Take(max)
        .Select(p => $"{Name(p.Key)} · {(p.Value.Engage < 0.12 && p.Value.Seen >= 8 ? "icon only" : p.Value.Engage < 0.28 ? "small glance" : "opens")} ({Math.Round(p.Value.Engage * 100)}% used)").ToList();

    private static string Name(string source) => source.StartsWith("n:", StringComparison.Ordinal) ? source[2..] : source.Split(':').Last();

    public void Reset() => _stats.Clear();

    public string ToJson() => JsonSerializer.Serialize(_stats);

    public static IslandIQ FromJson(string? json)
    {
        var iq = new IslandIQ();
        if (string.IsNullOrWhiteSpace(json)) return iq;
        try
        {
            var d = JsonSerializer.Deserialize<Dictionary<string, Stat>>(json);
            if (d != null) foreach (var (k, v) in d) iq._stats[k] = v;
        }
        catch { }
        return iq;
    }
}

// ====================================================================== appointments in messages
public sealed record Appointment(DateTime Start, string Title, string Phrase);

/// <summary>
/// Finds a meeting time in a message: "tomorrow at 8pm", "Friday 18:30", "نتقابل بكرة الساعة 8", "الخميس 9 بالليل", "today at 10am".
/// Needs a time; a day alone ("see you tomorrow") is not an appointment. Hours without am/pm: 1-6 are afternoon, 7-11 morning unless
/// night words ("tonight", "بالليل", "مساء") say otherwise. Pure logic.
/// </summary>
public static class AppointmentParser
{
    private static readonly (string Word, int Days)[] DayWords =
    {
        ("day after tomorrow", 2), ("بعد بكرة", 2), ("بعد بكره", 2), ("tomorrow", 1), ("بكرة", 1), ("بكره", 1), ("غدا", 1), ("غداً", 1),
        ("tonight", 0), ("today", 0), ("النهارده", 0), ("النهاردة", 0), ("الليلة", 0), ("الليله", 0), ("اليوم", 0),
    };
    private static readonly (string Word, DayOfWeek Day)[] Weekdays =
    {
        ("saturday", DayOfWeek.Saturday), ("sunday", DayOfWeek.Sunday), ("monday", DayOfWeek.Monday), ("tuesday", DayOfWeek.Tuesday),
        ("wednesday", DayOfWeek.Wednesday), ("thursday", DayOfWeek.Thursday), ("friday", DayOfWeek.Friday),
        ("السبت", DayOfWeek.Saturday), ("الحد", DayOfWeek.Sunday), ("الأحد", DayOfWeek.Sunday), ("الاحد", DayOfWeek.Sunday),
        ("الاتنين", DayOfWeek.Monday), ("الإثنين", DayOfWeek.Monday), ("الاثنين", DayOfWeek.Monday), ("التلات", DayOfWeek.Tuesday),
        ("الثلاثاء", DayOfWeek.Tuesday), ("الأربع", DayOfWeek.Wednesday), ("الاربع", DayOfWeek.Wednesday), ("الخميس", DayOfWeek.Thursday),
        ("الجمعة", DayOfWeek.Friday), ("الجمعه", DayOfWeek.Friday),
    };
    private static readonly string[] Night = { "tonight", "pm", "p.m", "evening", "night", "بالليل", "الليلة", "الليله", "مساء", "مساءً", "بليل", "العصر", "المغرب" };
    private static readonly string[] Morning = { "am", "a.m", "morning", "الصبح", "صباحا", "صباحاً", "الضهر", "الظهر" };

    private static readonly Regex Time = new(
        @"(?:\bat\s+|الساعة\s*|الساعه\s*|\bس\s*|@\s*)?(?<h>[0-2]?\d)(?:[:.](?<m>[0-5]\d))?\s*(?<ap>a\.?m\.?|p\.?m\.?|ص(?![؀-ۿ])|م(?![؀-ۿ]))?(?![\d%])",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static Appointment? Find(string text, DateTime now)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 600) return null;
        string t = ToLatinDigits(text);
        string low = t.ToLowerInvariant();

        // the day
        DateTime? day = null; string dayPhrase = "";
        foreach (var (w, d) in DayWords) if (Contains(low, w)) { day = now.Date.AddDays(d); dayPhrase = w; break; }
        if (day == null)
            foreach (var (w, d) in Weekdays)
                if (Contains(low, w))
                {
                    int ahead = ((int)d - (int)now.DayOfWeek + 7) % 7;
                    day = now.Date.AddDays(ahead == 0 ? 7 : ahead); dayPhrase = w; break;
                }

        // the time: an explicit marker ("at", "الساعة", ":" or am/pm) is required so prices and counts don't look like times
        foreach (Match m in Time.Matches(low))
        {
            string ap = m.Groups["ap"].Value.ToLowerInvariant().Replace(".", "");
            bool nightWord = Night.Any(n => Contains(low, n)), morningWord = Morning.Any(n => Contains(low, n));
            bool marked = m.Groups["m"].Success || ap.Length > 0 || Regex.IsMatch(m.Value, @"^(at\s|الساعة|الساعه|س\s|@)")
                || (day != null && (nightWord || morningWord));
            if (!marked) continue;
            int h = int.Parse(m.Groups["h"].Value, CultureInfo.InvariantCulture);
            int mi = m.Groups["m"].Success ? int.Parse(m.Groups["m"].Value, CultureInfo.InvariantCulture) : 0;
            if (h > 23) continue;
            bool night = ap is "pm" or "م" || (ap.Length == 0 && nightWord);
            bool morning = ap is "am" or "ص" || (ap.Length == 0 && !nightWord && morningWord);
            if (h <= 12)
            {
                if (night && h < 12) h += 12;
                else if (morning) { if (h == 12) h = 0; }
                else if (h >= 1 && h <= 6) h += 12;            // "at 5" is five in the afternoon
            }
            var start = (day ?? now.Date).AddHours(h).AddMinutes(mi);
            if (day == null && start <= now) start = start.AddDays(1);
            if (start <= now || start - now > TimeSpan.FromDays(14)) continue;
            return new Appointment(start, Title(text), (dayPhrase + " " + m.Value.Trim()).Trim());
        }
        return null;
    }

    private static bool Contains(string low, string word)
    {
        if (word.Any(c => c > 127)) return low.Contains(word);
        return Regex.IsMatch(low, @"(?<![a-z])" + Regex.Escape(word) + @"(?![a-z])");
    }

    private static string ToLatinDigits(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s) sb.Append(c is >= '\u0660' and <= '\u0669' ? (char)('0' + c - '\u0660') : c is >= '\u06F0' and <= '\u06F9' ? (char)('0' + c - '\u06F0') : c);
        return sb.ToString();
    }

    private static string Title(string text)
    {
        string t = Regex.Replace(text.Trim(), @"\s+", " ");
        return t.Length > 60 ? t[..57] + "..." : t;
    }

    /// <summary>A calendar file (iCalendar) the default calendar app opens, so you add the event yourself.</summary>
    public static string Ics(Appointment a, string title, string note, DateTime nowUtc, TimeSpan? length = null)
    {
        string Esc(string s) => s.Replace("\\", "\\\\").Replace(";", "\\;").Replace(",", "\\,").Replace("\r", "").Replace("\n", "\\n");
        string Utc(DateTime local) => local.ToUniversalTime().ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var end = a.Start + (length ?? TimeSpan.FromHours(1));
        return string.Join("\r\n", new[]
        {
            "BEGIN:VCALENDAR", "VERSION:2.0", "PRODID:-//PC Dynamic Island//EN", "BEGIN:VEVENT",
            $"UID:{Guid.NewGuid()}@pcdynamicisland", $"DTSTAMP:{nowUtc:yyyyMMdd'T'HHmmss'Z'}", $"DTSTART:{Utc(a.Start)}", $"DTEND:{Utc(end)}",
            $"SUMMARY:{Esc(title)}", $"DESCRIPTION:{Esc(note)}",
            "BEGIN:VALARM", "TRIGGER:-PT15M", "ACTION:DISPLAY", $"DESCRIPTION:{Esc(title)}", "END:VALARM",
            "END:VEVENT", "END:VCALENDAR", ""
        });
    }
}

// ====================================================================== secret animations
public enum SecretMove { None, Jelly, Rainbow, Eyes, Midnight }

/// <summary>Hidden moves: three quick clicks make the island wobble like jelly, a fast flick of the mouse wheel sends a rainbow around
/// its edge, resting the cursor on an idle island wakes up a pair of eyes that follow it, and it sparkles once at midnight. Pure logic.</summary>
public sealed class SecretMoves
{
    private readonly List<DateTime> _clicks = new(), _wheels = new();
    private DateTime _lastFired = DateTime.MinValue;

    public SecretMove Click(DateTime nowUtc)
    {
        _clicks.Add(nowUtc);
        _clicks.RemoveAll(t => (nowUtc - t).TotalMilliseconds > 700);
        if (_clicks.Count >= 3 && Ready(nowUtc)) { _clicks.Clear(); return SecretMove.Jelly; }
        return SecretMove.None;
    }

    public SecretMove Wheel(DateTime nowUtc)
    {
        _wheels.Add(nowUtc);
        _wheels.RemoveAll(t => (nowUtc - t).TotalMilliseconds > 900);
        if (_wheels.Count >= 7 && Ready(nowUtc)) { _wheels.Clear(); return SecretMove.Rainbow; }
        return SecretMove.None;
    }

    /// <summary>Cursor resting on the idle island for this long wakes the eyes.</summary>
    public static readonly TimeSpan EyesAfter = TimeSpan.FromSeconds(2.5);

    public static bool IsMidnight(DateTime local, DateTime? lastShownDay) => local.Hour == 0 && local.Minute == 0 && lastShownDay != local.Date;

    /// <summary>Where the pupils look: the cursor's direction from the eye, limited to the eye's size.</summary>
    public static (double X, double Y) Look(double dx, double dy, double reach)
    {
        double d = Math.Sqrt(dx * dx + dy * dy);
        if (d < 0.001) return (0, 0);
        double k = Math.Min(1, d / 60) * reach / d;
        return (dx * k, dy * k);
    }

    private bool Ready(DateTime nowUtc)
    {
        if ((nowUtc - _lastFired).TotalSeconds < 1.5) return false;
        _lastFired = nowUtc;
        return true;
    }
}

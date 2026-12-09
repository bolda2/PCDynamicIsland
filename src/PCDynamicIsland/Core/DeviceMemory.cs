using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PCDynamicIsland.Core;

public enum MemoryKind { Message, Link, Download, Note, Reminder }

/// <summary>One thing the island saw.</summary>
public sealed class MemoryItem
{
    public DateTime At { get; set; }
    public MemoryKind Kind { get; set; }
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
    public string From { get; set; } = "";
    public string Link { get; set; } = "";
    public string Path { get; set; } = "";
}

/// <summary>What the island showed over the last month. The app keeps it encrypted on this PC.</summary>
public sealed class MemoryBook
{
    public const int Days = 30, Most = 3000;
    public List<MemoryItem> Items { get; set; } = new();

    public static MemoryBook FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new MemoryBook();
        try { var b = JsonSerializer.Deserialize<MemoryBook>(json) ?? new MemoryBook(); b.Items ??= new(); return b; }
        catch (JsonException) { return new MemoryBook(); }
    }

    public string ToJson() => JsonSerializer.Serialize(this);

    /// <summary>Adds it unless it is empty or the same thing was just added. Codes and anything that looks like a password never get in.</summary>
    public bool Add(MemoryItem item)
    {
        if (string.IsNullOrWhiteSpace(item.Title + item.Text + item.Link + item.Path)) return false;
        if (ClipboardClassifier.LooksSensitive(item.Text) || ClipboardClassifier.LooksSensitive(item.Title)) return false;
        if (item.Kind == MemoryKind.Message && OtpCodes.Find(item.Title, item.Text) != null) return false;
        if (Items.Any(x => x.Kind == item.Kind && x.Title == item.Title && x.Text == item.Text && x.Link == item.Link && x.Path == item.Path && (item.At - x.At).Duration() < TimeSpan.FromMinutes(2))) return false;
        if (item.Text.Length > 600) item.Text = item.Text[..600];
        Items.Add(item);
        Trim(item.At);
        return true;
    }

    public void Trim(DateTime now)
    {
        Items.RemoveAll(x => now - x.At > TimeSpan.FromDays(Days));
        if (Items.Count > Most) Items.RemoveRange(0, Items.Count - Most);
    }
}

/// <summary>What a question asks for: when, what kind of thing, from which app, and the words to look for.</summary>
public sealed record MemoryQuestion(DateTime? From, DateTime? To, MemoryKind? Kind, string App, IReadOnlyList<string> Words);

/// <summary>Finds things in the memory from a question typed in Egyptian Arabic or English. Pure.</summary>
public static class MemorySearch
{
    private static readonly string[] Asking =
        { "فين", "وصلني", "اتبعت", "بعتلي", "بعت لي", "لينك", "رابط", "الملف اللي", "نزلت", "نزلته", "حملت", "رساله", "نوت", "ملاحظه", "قالي", "كتبت", "دور على", "دورلي",
          "where is", "where's", "link", "download", "message", "sent me", "i saved", "my note" };

    private static readonly (MemoryKind Kind, string[] Words)[] Kinds =
    {
        (MemoryKind.Link, new[] { "لينك", "لينكات", "رابط", "روابط", "link", "url" }),
        (MemoryKind.Note, new[] { "نوت", "ملاحظه", "ملاحظات", "note", "notes" }),
        (MemoryKind.Reminder, new[] { "تذكير", "تذكيرات", "reminder" }),
        (MemoryKind.Download, new[] { "ملف", "ملفات", "تحميل", "تحميلات", "نزلت", "نزلته", "حملت", "حملته", "download", "downloads", "file", "files" }),
        (MemoryKind.Message, new[] { "رساله", "رسايل", "رسائل", "اشعار", "اشعارات", "message", "messages", "notification" }),
    };

    private static readonly (string App, string[] Words)[] Apps =
    {
        ("whatsapp", new[] { "واتساب", "واتس", "whatsapp" }),
        ("discord", new[] { "ديسكورد", "discord" }),
        ("telegram", new[] { "تليجرام", "تلجرام", "telegram" }),
        ("mail", new[] { "ايميل", "الايميل", "ميل", "mail", "email", "gmail", "outlook" }),
        ("messenger", new[] { "ماسنجر", "messenger" }),
        ("teams", new[] { "تيمز", "teams" }),
    };

    private static readonly HashSet<string> Filler = new(StringComparer.Ordinal)
    {
        "فين", "اللي", "الي", "ده", "دي", "دا", "في", "من", "علي", "عن", "عند", "كان", "كانت", "وصلني", "وصل", "وصلت", "اتبعت", "اتبعتلي", "بعتلي", "بعت", "بعتها", "بعته", "لي", "ليا",
        "بتاع", "بتاعت", "ايه", "هو", "هي", "يا", "انا", "هات", "هاتلي", "عايز", "ممكن", "دور", "دورلي", "وريني", "اعرض", "اعرضلي", "كل", "اخر", "قالي", "قال", "كتبت", "كتبته", "معايا",
        "the", "my", "where", "is", "was", "me", "a", "an", "of", "from", "did", "i", "that", "which", "about", "find", "show", "sent", "saved", "get", "got", "s",
        "امبارح", "البارح", "النهارده", "النهارد", "اليوم", "اول", "الاسبوع", "اسبوع", "الشهر", "شهر", "فات", "كام", "يوم", "today", "yesterday", "week", "month", "last", "this",
        "السبت", "الاحد", "الحد", "الاتنين", "الاثنين", "التلات", "الثلاثاء", "الاربع", "الاربعاء", "الخميس", "الجمعه",
    };

    /// <summary>The question is about something seen before (not about the PC's health).</summary>
    public static bool IsMemoryQuestion(string question)
    {
        string q = AskPc.Normalize(question);
        return Asking.Any(w => q.Contains(w, StringComparison.Ordinal));
    }

    public static MemoryQuestion Parse(string question, DateTime now)
    {
        string q = AskPc.Normalize(question);
        var tokens = Regex.Split(q, @"[^\p{L}\p{Nd}._-]+").Select(t => t.Trim('.', '_', '-')).Where(t => t.Length > 0).ToList();
        // "اللينك" is "لينك", "والملف" is "ملف"
        static string Bare(string t) => t.StartsWith("وال", StringComparison.Ordinal) && t.Length > 4 ? t[3..] : t.StartsWith("ال", StringComparison.Ordinal) && t.Length > 3 ? t[2..] : t;

        DateTime today = now.Date;
        DateTime? from = null, to = null;
        void Day(int ago) { from = today.AddDays(-ago); to = from.Value.AddDays(1); }
        if (q.Contains("اول امبارح", StringComparison.Ordinal)) Day(2);
        else if (q.Contains("امبارح", StringComparison.Ordinal) || q.Contains("البارح", StringComparison.Ordinal) || q.Contains("yesterday", StringComparison.Ordinal)) Day(1);
        else if (q.Contains("النهارد", StringComparison.Ordinal) || q.Contains("اليوم", StringComparison.Ordinal) || q.Contains("today", StringComparison.Ordinal)) Day(0);
        else if (q.Contains("الاسبوع اللي فات", StringComparison.Ordinal) || q.Contains("last week", StringComparison.Ordinal)) { from = today.AddDays(-14); to = today.AddDays(-6); }
        else if (q.Contains("اسبوع", StringComparison.Ordinal) || q.Contains("week", StringComparison.Ordinal) || q.Contains("كام يوم", StringComparison.Ordinal)) { from = today.AddDays(-7); }
        else if (q.Contains("شهر", StringComparison.Ordinal) || q.Contains("month", StringComparison.Ordinal)) { from = today.AddDays(-31); }
        else
        {
            var days = new (string, DayOfWeek)[] { ("السبت", DayOfWeek.Saturday), ("الاحد", DayOfWeek.Sunday), ("الحد", DayOfWeek.Sunday), ("الاتنين", DayOfWeek.Monday), ("التلات", DayOfWeek.Tuesday),
                ("الاربع", DayOfWeek.Wednesday), ("الخميس", DayOfWeek.Thursday), ("الجمعه", DayOfWeek.Friday) };
            foreach (var (word, dow) in days)
                if (tokens.Contains(word)) { int ago = ((int)today.DayOfWeek - (int)dow + 7) % 7; Day(ago == 0 ? 7 : ago); break; }
        }

        MemoryKind? kind = null;
        foreach (var (k, words) in Kinds)
            if (tokens.Any(t => words.Contains(t) || words.Contains(Bare(t)))) { kind = k; break; }
        string app = "";
        foreach (var (name, words) in Apps)
            if (tokens.Any(t => words.Contains(t) || words.Contains(Bare(t)))) { app = name; break; }

        var keys = tokens.Where(t => !Filler.Contains(t) && !Filler.Contains(Bare(t))
                && !Kinds.Any(k => k.Words.Contains(t) || k.Words.Contains(Bare(t))) && !Apps.Any(a => a.Words.Contains(t) || a.Words.Contains(Bare(t))))
            .Select(Bare).Where(t => t.Length > 1).Distinct().ToList();
        return new MemoryQuestion(from, to, kind, app, keys);
    }

    /// <summary>The best matches, newest first among equals. <c>Loose</c> = no item had the words, so these only match the rest.</summary>
    public static (List<MemoryItem> Hits, bool Loose) Search(IEnumerable<MemoryItem> items, MemoryQuestion q, int most = 8)
    {
        var pool = items.Where(x =>
            (q.From == null || x.At >= q.From) && (q.To == null || x.At < q.To)
            && (q.Kind == null || x.Kind == q.Kind || (q.Kind == MemoryKind.Link && x.Link.Length > 0))
            && (q.App.Length == 0 || IsFrom(x.From, q.App))).ToList();
        if (q.Words.Count == 0)
            return (pool.OrderByDescending(x => x.At).Take(most).ToList(), false);
        var scored = pool.Select(x =>
        {
            string title = AskPc.Normalize(x.Title), all = AskPc.Normalize($"{x.Title} {x.Text} {x.From} {x.Link} {System.IO.Path.GetFileName(x.Path)}");
            int score = q.Words.Sum(w => all.Contains(w, StringComparison.Ordinal) ? title.Contains(w, StringComparison.Ordinal) ? 3 : 2 : 0);
            return (Item: x, Score: score);
        }).Where(s => s.Score > 0).OrderByDescending(s => s.Score).ThenByDescending(s => s.Item.At).Take(most).Select(s => s.Item).ToList();
        if (scored.Count > 0 || (q.Kind == null && q.From == null && q.App.Length == 0)) return (scored, false);
        return (pool.OrderByDescending(x => x.At).Take(most).ToList(), true);
    }

    private static bool IsFrom(string from, string app)
    {
        string f = from.ToLowerInvariant();
        return app == "mail" ? f.Contains("mail", StringComparison.Ordinal) || f.Contains("outlook", StringComparison.Ordinal) || f.Contains("بريد", StringComparison.Ordinal)
            : f.Contains(app, StringComparison.Ordinal);
    }

    /// <summary>The quick notes file: "2026-12-09 14:05  text" per line.</summary>
    public static List<MemoryItem> Notes(IEnumerable<string> lines)
    {
        var list = new List<MemoryItem>();
        foreach (var line in lines)
        {
            if (line.Length < 18 || !DateTime.TryParseExact(line[..16], "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)) continue;
            string text = line[16..].Trim();
            if (text.Length > 0) list.Add(new MemoryItem { At = at, Kind = MemoryKind.Note, Title = text, From = "نوتة", Link = LinkCheck.FirstLink(text) ?? "" });
        }
        return list;
    }

    /// <summary>"النهارده ٢:١٥", "امبارح", "الخميس ٣ ديسمبر" for a row.</summary>
    public static string When(DateTime at, DateTime now)
    {
        int ago = (now.Date - at.Date).Days;
        string time = Formatters.Time(at);
        return ago == 0 ? $"النهارده {time}" : ago == 1 ? $"امبارح {time}" : ago < 0 ? at.ToString("d/M", CultureInfo.InvariantCulture) + " " + time
            : $"من {ago} يوم · {at.ToString("d/M", CultureInfo.InvariantCulture)}";
    }
}

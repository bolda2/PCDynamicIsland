using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace PCDynamicIsland.Core;

/// <summary>
/// Reading an article out of a web page and picking its most telling sentences (Arabic or English). The quick summary the island shows at
/// once, with or without a local model to write a better one. Pure.
/// </summary>
public static class Summarizer
{
    private static readonly Regex Junk = new(@"<(script|style|noscript|svg|nav|header|footer|aside|form|figure|iframe|template|button)\b[^>]*>.*?</\1\s*>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex Comments = new(@"<!--.*?-->", RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex Blocks = new(@"<(p|h2|h3|li|blockquote)\b[^>]*>(.*?)</\1\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex Tags = new(@"<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);

    /// <summary>The page's title and the article's paragraphs, one per line (the biggest article or main part when the page marks it).</summary>
    public static (string Title, string Text) ExtractArticle(string html)
    {
        string title = Match1(html, @"<meta[^>]+property=[""']og:title[""'][^>]+content=[""']([^""']+)[""']")
            ?? Match1(html, @"<meta[^>]+content=[""']([^""']+)[""'][^>]+property=[""']og:title[""']")
            ?? Match1(html, @"<title[^>]*>(.*?)</title>") ?? "";
        string body = Comments.Replace(html, " ");
        body = Junk.Replace(body, " ");
        string scope = Biggest(body, "article") ?? Biggest(body, "main") ?? body;
        var lines = new List<string>();
        foreach (Match m in Blocks.Matches(scope))
        {
            string line = Clean(m.Groups[2].Value);
            if (line.Length >= (m.Groups[1].Value.ToLowerInvariant() is "h2" or "h3" ? 12 : 40) && !lines.Contains(line)) lines.Add(line);
        }
        return (Clean(title), string.Join("\n", lines));
    }

    private static string? Match1(string s, string pattern) =>
        Regex.Match(s, pattern, RegexOptions.IgnoreCase | RegexOptions.Singleline) is { Success: true } m ? m.Groups[1].Value : null;

    private static string? Biggest(string html, string tag)
    {
        var all = Regex.Matches(html, $@"<{tag}\b[^>]*>(.*?)</{tag}\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline).Select(m => m.Groups[1].Value).ToList();
        var best = all.OrderByDescending(s => s.Length).FirstOrDefault();
        return best != null && Tags.Replace(best, "").Length > 600 ? best : null;
    }

    private static string Clean(string s) => Spaces.Replace(WebUtility.HtmlDecode(Tags.Replace(s, " ")), " ").Trim();

    /// <summary>Sentences of a text (paragraph breaks end one too), those long enough to say something.</summary>
    public static List<string> Sentences(string text) => text.Split('\n', StringSplitOptions.RemoveEmptyEntries)
        .SelectMany(p => Regex.Split(p, @"(?<=[.!?؟…])\s+"))
        .Select(s => s.Trim())
        .Where(s => s.Length is >= 35 and <= 420)
        .ToList();

    private static readonly HashSet<string> Stop = new(("the a an and or but of to in on at for from by with as is are was were be been it its this that these those they them their he she his her we you i " +
        "not no so than then there here has have had will would can could may might also more most some any all about after before over under into out up down " +
        "who which what when where why how said says one two new just like very " +
        "في من الى على عن مع هذا هذه ذلك التي الذي الذين ما لا لم لن قد كان كانت يكون ان إن أن او أو ثم حيث بين كل بعض غير بعد قبل عند حتى منذ خلال وقد وأن وإن " +
        "هو هي هم انه إنه أنه كما لكن ولكن اللي ده دي دول مش علشان عشان او فيه يعني كده اوي كمان").Split(' ').Select(AskPc.Normalize));

    private static IEnumerable<string> Words(string s) =>
        Regex.Matches(AskPc.Normalize(s), @"\p{L}{3,}|\d+").Select(m => m.Value).Where(w => !Stop.Contains(w))
            .Select(w => w.Length > 4 && w.StartsWith("ال", StringComparison.Ordinal) ? w[2..] : w);

    /// <summary>The most telling sentences, in the order they appear: the words the article keeps coming back to, with a lean toward the
    /// opening and the headline, and no two saying the same thing.</summary>
    public static List<string> Summarize(string text, string title, int count = 3)
    {
        var sentences = Sentences(text);
        if (sentences.Count <= count) return sentences;
        var bags = sentences.Select(s => Words(s).ToList()).ToList();
        var freq = bags.SelectMany(b => b).GroupBy(w => w).ToDictionary(g => g.Key, g => (double)g.Count());
        var head = Words(title).ToHashSet();
        var scored = sentences.Select((s, i) =>
        {
            var bag = bags[i];
            double score = bag.Count == 0 ? 0 : bag.Distinct().Sum(w => freq[w] - 1) / Math.Sqrt(bag.Count + 4);
            score *= 1 + (i == 0 ? 0.6 : i < 3 ? 0.3 : 0) + 0.25 * bag.Count(head.Contains);
            return (Index: i, Score: score);
        }).OrderByDescending(x => x.Score).ToList();
        var picked = new List<int>();
        foreach (var (i, _) in scored)
        {
            var mine = bags[i].ToHashSet();
            if (picked.Any(p => mine.Count > 0 && bags[p].Distinct().Count(mine.Contains) > mine.Count * 0.55)) continue;
            picked.Add(i);
            if (picked.Count == count) break;
        }
        return picked.OrderBy(i => i).Select(i => sentences[i]).ToList();
    }

    public static bool IsArabic(string text)
    {
        int letters = text.Count(char.IsLetter);
        return letters > 0 && text.Count(c => c is >= '؀' and <= 'ۿ') > letters * 0.3;
    }

    /// <summary>A link worth offering to summarize: a web page with some path (not a video, a file, a search or a social app).</summary>
    public static bool LooksLikeArticle(string text)
    {
        string t = text.Trim();
        if (t.Contains(' ') || t.Length > 600 || !Uri.TryCreate(t, UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https")) return false;
        string host = u.Host.ToLowerInvariant();
        string[] not = { "youtube.", "youtu.be", "google.", "drive.", "docs.", "facebook.", "instagram.", "tiktok.", "twitter.", "x.com", "twitch.", "spotify.", "discord", "whatsapp", "localhost", "github.com" };
        if (not.Any(n => host.Contains(n)) || u.IsLoopback) return false;
        // a sign-in, reset or invite link is a secret, not an article
        if (Regex.IsMatch(u.PathAndQuery, @"(token|auth|passw|reset|login|signin|verify|invite|session|apikey|secret|code=|key=)", RegexOptions.IgnoreCase)) return false;
        string path = u.AbsolutePath.TrimEnd('/');
        if (Regex.IsMatch(path, @"\.(zip|exe|msi|pdf|png|jpe?g|gif|webp|mp[34]|mkv|rar|7z|apk)$", RegexOptions.IgnoreCase)) return false;
        return path.Length >= 12 && (path.Count(c => c == '/') >= 2 || path.Contains('-'));
    }

    /// <summary>"• one\n• two\n• three".</summary>
    public static string Bullets(IEnumerable<string> points) => string.Join("\n", points.Select(p => "• " + p.TrimStart('•', '-', '*', ' ')));
}

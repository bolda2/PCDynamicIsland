using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace PCDynamicIsland.Core;

public sealed record LrcLine(TimeSpan At, string Text);

/// <summary>Synced-lyrics (LRC) parsing, current-line lookup and search-term cleanup. Pure logic.</summary>
public static class Lyrics
{
    private static readonly Regex Stamp = new(@"\[(\d{1,3}):(\d{1,2})(?:[.:](\d{1,3}))?\]", RegexOptions.Compiled);

    /// <summary>Parses "[mm:ss.xx]text" lines (several stamps per line allowed); metadata tags are skipped. Sorted by time.</summary>
    public static List<LrcLine> Parse(string? lrc)
    {
        var res = new List<LrcLine>();
        if (string.IsNullOrWhiteSpace(lrc)) return res;
        foreach (var raw in lrc.Replace("\r", "").Split('\n'))
        {
            var ms = Stamp.Matches(raw);
            if (ms.Count == 0) continue;
            var last = ms[ms.Count - 1];
            string text = raw.Substring(last.Index + last.Length).Trim();
            foreach (Match m in ms)
            {
                int min = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                int sec = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                double frac = 0;
                if (m.Groups[3].Success) { var f = m.Groups[3].Value; frac = int.Parse(f, CultureInfo.InvariantCulture) / Math.Pow(10, f.Length); }
                res.Add(new LrcLine(TimeSpan.FromSeconds(min * 60 + sec + frac), text));
            }
        }
        res.Sort((a, b) => a.At.CompareTo(b.At));
        return res;
    }

    /// <summary>Index of the line being sung at <paramref name="pos"/> (-1 before the first line).</summary>
    public static int IndexAt(IReadOnlyList<LrcLine> lines, TimeSpan pos)
    {
        int lo = 0, hi = lines.Count - 1, ans = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (lines[mid].At <= pos) { ans = mid; lo = mid + 1; } else hi = mid - 1;
        }
        return ans;
    }

    private static readonly Regex Noise = new(@"\s*[\(\[][^\)\]]*(official|video|lyric|audio|remaster|visualizer|hd|4k|mv|live|explicit|clip)[^\)\]]*[\)\]]",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Feat = new(@"\s*[\(\[]?\s*(feat\.?|ft\.?|featuring)\s+[^\)\]]*[\)\]]?", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Search terms for a track. Browser titles like "Artist - Song (Official Video)" are split; " - Topic" channels and noise are removed.</summary>
    public static (string Artist, string Track) SearchTerms(string title, string artist)
    {
        string t = Noise.Replace(title ?? "", "");
        t = Feat.Replace(t, "").Trim();
        string a = (artist ?? "").Replace(" - Topic", "", StringComparison.OrdinalIgnoreCase).Trim();
        if (a.EndsWith("VEVO", StringComparison.OrdinalIgnoreCase)) a = a[..^4].Trim();
        int dash = t.IndexOf(" - ", StringComparison.Ordinal);
        if (dash > 0 && (a.Length == 0 || !t.Contains(a, StringComparison.OrdinalIgnoreCase) || t.StartsWith(a, StringComparison.OrdinalIgnoreCase)))
        {
            string left = t[..dash].Trim(), right = t[(dash + 3)..].Trim();
            if (right.Length > 0) { a = left; t = right; }
        }
        return (a, t.Trim(' ', '-', '|'));
    }
}

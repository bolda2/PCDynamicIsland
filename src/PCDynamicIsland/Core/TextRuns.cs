using System;
using System.Collections.Generic;

namespace PCDynamicIsland.Core;

/// <summary>What a stretch of island text is: a word, a number (a score, a clock, a speed) or the unit that follows a number.</summary>
public enum RunKind : byte { Word, Number, Unit }

/// <summary>
/// Splits the island's short texts ("LIV 2-1 EVE 67'", "ATH–RMA 5:15 PM", "CPU 11%", "19°C Overcast", "↓ 1.2 MB/s") into words, numbers and
/// units, so the numbers can be drawn bold and bright, the units small and quiet and the words left as they are. Pure logic.
/// </summary>
public static class TextRuns
{
    // units that may follow a number; letters count only when no letter follows (so "5 PMS" and the team code "RMA" are words)
    private static readonly string[] Units =
    {
        "KB/s", "MB/s", "GB/s", "B/s", "Kbps", "Mbps", "Gbps", "km/h", "mph", "m/s", "GHz", "MHz", "Hz",
        "TB", "GB", "MB", "KB", "AM", "PM", "am", "pm", "min", "ms", "mm", "km", "pts", "°C", "°F", "°", "%",
        "W", "V", "h", "m", "s", "d", "K", "M", "G", "B"     // the last four are the compact speeds of the resting pill: "72K", "1.2M"
    };

    /// <summary>The kind of every UTF-16 character of <paramref name="s"/> (same length as the text).</summary>
    public static RunKind[] Classify(string? s)
    {
        s ??= "";
        var k = new RunKind[s.Length];
        int i = 0;
        while (i < s.Length)
        {
            int n = NumberEnd(s, i);
            if (n <= i) { i++; continue; }
            int u = UnitEnd(s, n);
            // digits glued to letters belong to a name ("XM4", "H264", "WH-1000XM4", "3D"), not to a figure
            bool glued = (i > 0 && char.IsLetter(s[i - 1])) || (u == n && n < s.Length && char.IsLetter(s[n]));
            if (glued) { i = n; continue; }
            for (int j = i; j < n; j++) k[j] = RunKind.Number;
            for (int j = n; j < u; j++) k[j] = RunKind.Unit;
            i = Math.Max(n, u);
        }
        return k;
    }

    /// <summary>True when the text holds at least one number (nothing to highlight otherwise).</summary>
    public static bool HasNumber(string? s)
    {
        if (string.IsNullOrEmpty(s)) return false;
        foreach (char c in s) if (char.IsDigit(c)) return true;
        return false;
    }

    /// <summary>The text cut into runs of one kind each: (start, length, kind).</summary>
    public static List<(int Start, int Length, RunKind Kind)> Segments(string? s)
    {
        s ??= "";
        var k = Classify(s);
        var list = new List<(int, int, RunKind)>();
        int i = 0;
        while (i < s.Length)
        {
            int j = i + 1;
            while (j < s.Length && k[j] == k[i]) j++;
            list.Add((i, j - i, k[i]));
            i = j;
        }
        return list;
    }

    /// <summary>End (exclusive) of the number starting at <paramref name="i"/>; <paramref name="i"/> itself when no number starts there.</summary>
    private static int NumberEnd(string s, int i)
    {
        int p = i;
        // a sign belongs to the number when it sits right in front of it and not inside a word
        if ((s[p] is '-' or '+' or '−') && p + 1 < s.Length && char.IsDigit(s[p + 1]) && (p == 0 || !char.IsLetterOrDigit(s[p - 1]))) p++;
        if (p >= s.Length || !char.IsDigit(s[p])) return i;
        while (p < s.Length)
        {
            if (char.IsDigit(s[p])) { p++; continue; }
            // 5:15  2-1  2–1  1.2  1,024  45'+2'  : the joiner is part of the number only when a digit follows it
            if (s[p] is ':' or '.' or ',' or '-' or '–' or '−' or '+' or '/' && p + 1 < s.Length && char.IsDigit(s[p + 1])) { p++; continue; }
            // the minute mark right behind the digits: 67'
            if (s[p] is '\'' or '′' && !(p + 1 < s.Length && char.IsLetter(s[p + 1]))) { p++; continue; }
            break;
        }
        return p;
    }

    /// <summary>End (exclusive) of the unit that follows the number ending at <paramref name="n"/> (one space allowed); <paramref name="n"/> when none.</summary>
    private static int UnitEnd(string s, int n)
    {
        int p = n;
        if (p < s.Length && s[p] == ' ') p++;
        foreach (var u in Units)
        {
            if (p + u.Length > s.Length || string.CompareOrdinal(s, p, u, 0, u.Length) != 0) continue;
            int e = p + u.Length;
            // a letter unit must end the word: "5 PMS" and "2-1 RMA" are not units
            if (char.IsLetter(u[^1]) && e < s.Length && char.IsLetter(s[e])) continue;
            // a letter unit right after a space only counts with a clock / measure, not a lone letter ("3 s" is fine, "3 d" too, but
            // "2 W" in a score line is the team code W) - single letters need to touch the number
            if (u.Length == 1 && char.IsLetter(u[0]) && p != n) continue;
            return e;
        }
        return n;
    }
}

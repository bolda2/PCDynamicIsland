using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace PCDynamicIsland.Core;

/// <summary>
/// File shelf: files / folders dropped on the island are kept (as paths, nothing is copied or moved) so they can be dragged out again
/// into any app or copied to the clipboard. Memory only. Pure logic; existence check injectable for tests.
/// </summary>
public sealed class FileShelf
{
    public const int Max = 30;
    private readonly List<string> _items = new();
    private readonly Func<string, bool> _exists;

    public FileShelf(Func<string, bool>? exists = null) => _exists = exists ?? (p => File.Exists(p) || Directory.Exists(p));

    public IReadOnlyList<string> Items { get { Prune(); return _items; } }
    public int Count => Items.Count;

    /// <summary>Adds existing paths (duplicates ignored, newest last, capped at <see cref="Max"/>). Returns how many were new.</summary>
    public int Add(IEnumerable<string> paths)
    {
        int added = 0;
        foreach (var p in paths)
        {
            if (string.IsNullOrWhiteSpace(p) || !_exists(p)) continue;
            if (_items.Any(x => string.Equals(x, p, StringComparison.OrdinalIgnoreCase))) continue;
            _items.Add(p); added++;
        }
        while (_items.Count > Max) _items.RemoveAt(0);
        return added;
    }

    public void Clear() => _items.Clear();
    private void Prune() => _items.RemoveAll(p => !_exists(p));
}

/// <summary>Quick countdown timer state. Times are UTC; pure logic.</summary>
public sealed class QuickTimerState
{
    public TimeSpan Total { get; private set; }
    public DateTime? EndsUtc { get; private set; }
    public bool Running => EndsUtc != null;

    public TimeSpan Remaining(DateTime nowUtc) => EndsUtc is { } e && e > nowUtc ? e - nowUtc : TimeSpan.Zero;
    public double Fraction(DateTime nowUtc) => Total <= TimeSpan.Zero ? 0 : Math.Clamp(1 - Remaining(nowUtc).TotalSeconds / Total.TotalSeconds, 0, 1);

    public void Start(TimeSpan length, DateTime nowUtc) { Total = length; EndsUtc = nowUtc + length; }

    /// <summary>Adds time to a running timer, or starts one.</summary>
    public void Add(TimeSpan extra, DateTime nowUtc)
    {
        if (EndsUtc is { } e && e > nowUtc) { EndsUtc = e + extra; Total += extra; }
        else Start(extra, nowUtc);
    }

    public void Stop() { EndsUtc = null; Total = TimeSpan.Zero; }

    /// <summary>True once when the timer reaches zero (then it stops).</summary>
    public bool TakeFinished(DateTime nowUtc)
    {
        if (EndsUtc is { } e && e <= nowUtc) { Stop(); return true; }
        return false;
    }

    private static readonly Regex Part = new(@"(\d+(?:[.,]\d+)?)\s*(h|hr|hrs|hour|hours|m|min|mins|minute|minutes|s|sec|secs|second|seconds)?", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>"10m", "1h30m", "90s", "2:30" (m:ss), "5" (minutes). Between 1 s and 24 h.</summary>
    public static bool TryParse(string? input, out TimeSpan t)
    {
        t = TimeSpan.Zero;
        var s = (input ?? "").Trim();
        if (s.Length == 0) return false;
        var colon = Regex.Match(s, @"^(\d{1,3}):(\d{2})$");
        if (colon.Success) t = TimeSpan.FromMinutes(int.Parse(colon.Groups[1].Value)) + TimeSpan.FromSeconds(int.Parse(colon.Groups[2].Value));
        else
        {
            // the whole input must be "<number><unit>" parts only
            if (!Regex.IsMatch(s, @"^(\s*\d+(?:[.,]\d+)?\s*(h|hr|hrs|hour|hours|m|min|mins|minute|minutes|s|sec|secs|second|seconds)?\s*)+$", RegexOptions.IgnoreCase)) return false;
            foreach (Match m in Part.Matches(s))
            {
                if (m.Length == 0) continue;
                double v = double.Parse(m.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
                string u = m.Groups[2].Success ? m.Groups[2].Value.ToLowerInvariant() : "m";
                t += u.StartsWith("h") ? TimeSpan.FromHours(v) : u.StartsWith("s") ? TimeSpan.FromSeconds(v) : TimeSpan.FromMinutes(v);
            }
        }
        return t >= TimeSpan.FromSeconds(1) && t <= TimeSpan.FromHours(24);
    }
}

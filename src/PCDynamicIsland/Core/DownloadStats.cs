using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace PCDynamicIsland.Core;

/// <summary>Downloads of one release: full packages (somebody getting the program) and update packages (copies updating themselves).</summary>
public sealed record ReleaseDownloads(string Tag, int Full, int Updates);

/// <summary>The totals now.</summary>
public sealed record DownloadTotals(int Full, int Updates, string LatestTag, int LatestFull);

/// <summary>What GitHub says about the downloads, remembered day by day so "today" can be told. Pure.</summary>
public sealed class DownloadLog
{
    /// <summary>date (yyyy-MM-dd) -> the first and last total of full downloads seen that day.</summary>
    public Dictionary<string, int[]> Days { get; set; } = new();
    /// <summary>The total already announced.</summary>
    public int Told { get; set; } = -1;

    public static DownloadLog FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new DownloadLog();
        try { var l = JsonSerializer.Deserialize<DownloadLog>(json) ?? new DownloadLog(); l.Days ??= new(); return l; }
        catch (JsonException) { return new DownloadLog(); }
    }

    public string ToJson() => JsonSerializer.Serialize(this);

    private static string Key(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public void Record(DateTime now, int full)
    {
        string k = Key(now);
        if (Days.TryGetValue(k, out var v) && v.Length == 2) v[1] = full;
        else Days[k] = new[] { full, full };
        foreach (var old in Days.Keys.OrderByDescending(x => x, StringComparer.Ordinal).Skip(60).ToList()) Days.Remove(old);
    }

    /// <summary>New full downloads today: counted from where yesterday (or the last day looked at) ended; on the very first day, from the
    /// first look.</summary>
    public int Today(DateTime now)
    {
        if (!Days.TryGetValue(Key(now), out var today) || today.Length != 2) return 0;
        var before = Days.Where(d => string.CompareOrdinal(d.Key, Key(now)) < 0 && d.Value.Length == 2).OrderByDescending(d => d.Key, StringComparer.Ordinal).FirstOrDefault();
        return Math.Max(0, today[1] - (before.Value?[1] ?? today[0]));
    }

    /// <summary>Releases from GitHub's list (newest first). Checksum files don't count.</summary>
    public static List<ReleaseDownloads> Parse(string json)
    {
        var list = new List<ReleaseDownloads>();
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
        foreach (var r in doc.RootElement.EnumerateArray())
        {
            if (r.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True) continue;
            string tag = r.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
            int full = 0, updates = 0;
            bool packs = false;
            if (r.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
                foreach (var a in assets.EnumerateArray())
                {
                    string name = a.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                    if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !name.EndsWith(".msix", StringComparison.OrdinalIgnoreCase)) continue;
                    int count = a.TryGetProperty("download_count", out var c) && c.TryGetInt32(out var x) ? x : 0;
                    if (name.Contains("-update-", StringComparison.OrdinalIgnoreCase)) updates += count; else full += count;
                    packs |= name.Contains("-update-", StringComparison.OrdinalIgnoreCase);
                }
            // before there was a small update package, copies updated themselves with the full one: those aren't new people
            if (!packs) { updates += full; full = 0; }
            list.Add(new ReleaseDownloads(tag, full, updates));
        }
        return list;
    }

    public static DownloadTotals Totals(IReadOnlyList<ReleaseDownloads> releases) => new(
        releases.Sum(r => r.Full), releases.Sum(r => r.Updates),
        releases.Count > 0 ? releases[0].Tag : "", releases.Count > 0 ? releases[0].Full : 0);
}

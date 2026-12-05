using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace PCDynamicIsland.Core;

/// <summary>A game free on the Epic Games Store: its title, store page, and until (or from) when.</summary>
public sealed record EpicGame(string Title, string Url, DateTime UntilUtc, DateTime FromUtc);

/// <summary>Epic's public free-games feed: what is free now and what comes next (a 100 % discount). Pure.</summary>
public static class EpicFree
{
    public const string FreeGamesPage = "https://store.epicgames.com/en-US/free-games";

    public static (List<EpicGame> Now, List<EpicGame> Next) Parse(string json, DateTime nowUtc)
    {
        var now = new List<EpicGame>(); var next = new List<EpicGame>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("data", out var data) || !data.TryGetProperty("Catalog", out var cat)
                || !cat.TryGetProperty("searchStore", out var ss) || !ss.TryGetProperty("elements", out var els)) return (now, next);
            foreach (var e in els.EnumerateArray())
            {
                string title = e.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "";
                if (title.Length == 0) continue;
                if (!e.TryGetProperty("promotions", out var p) || p.ValueKind != JsonValueKind.Object) continue;
                string url = Url(e);
                foreach (var (prop, list, current) in new[] { ("promotionalOffers", now, true), ("upcomingPromotionalOffers", next, false) })
                {
                    if (!p.TryGetProperty(prop, out var groups) || groups.ValueKind != JsonValueKind.Array) continue;
                    foreach (var g in groups.EnumerateArray())
                    {
                        if (!g.TryGetProperty("promotionalOffers", out var offers) || offers.ValueKind != JsonValueKind.Array) continue;
                        foreach (var o in offers.EnumerateArray())
                        {
                            if (!o.TryGetProperty("discountSetting", out var ds) || !ds.TryGetProperty("discountPercentage", out var dp) || dp.GetInt32() != 0) continue;
                            var from = Date(o, "startDate"); var until = Date(o, "endDate");
                            if (current && (nowUtc < from || nowUtc >= until)) continue;
                            if (!list.Any(x => x.Title == title)) list.Add(new EpicGame(title, url, until, from));
                        }
                    }
                }
            }
        }
        catch (JsonException) { }
        return (now, next);
    }

    private static DateTime Date(JsonElement o, string name) =>
        o.TryGetProperty(name, out var v) && DateTime.TryParse(v.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d)
            ? d : DateTime.MinValue;

    /// <summary>The game's store page (its page slug), or the free-games page.</summary>
    private static string Url(JsonElement e)
    {
        string slug = "";
        foreach (var name in new[] { "offerMappings", "catalogNs" })
        {
            var arr = name == "catalogNs" ? (e.TryGetProperty("catalogNs", out var cn) && cn.TryGetProperty("mappings", out var m) ? m : default) : (e.TryGetProperty(name, out var om) ? om : default);
            if (arr.ValueKind != JsonValueKind.Array) continue;
            foreach (var x in arr.EnumerateArray())
                if (x.TryGetProperty("pageSlug", out var ps) && ps.GetString() is { Length: > 0 } s) { slug = s; break; }
            if (slug.Length > 0) break;
        }
        if (slug.Length == 0 && e.TryGetProperty("productSlug", out var pr) && pr.GetString() is { Length: > 0 } p) slug = p.Split('/')[0];
        return slug.Length > 0 ? "https://store.epicgames.com/en-US/p/" + Uri.EscapeDataString(slug) : FreeGamesPage;
    }

    /// <summary>What the card says: who's free, until when, and what's next.</summary>
    public static (string Title, string Subtitle, string Body) Card(IReadOnlyList<EpicGame> now, IReadOnlyList<EpicGame> next)
    {
        string title = now.Count == 1 ? $"Free on Epic: {now[0].Title}" : $"{now.Count} free games on Epic";
        var until = now.Count > 0 ? now.Min(g => g.UntilUtc) : DateTime.MinValue;
        string sub = until > DateTime.MinValue ? $"Free until {Formatters.DayTime(until.ToLocalTime())} · keep it forever once claimed" : "Claim it in the Epic launcher";
        var lines = new List<string>();
        if (now.Count > 1) lines.AddRange(now.Select(g => "Free now · " + g.Title));
        var real = next.Where(g => !g.Title.StartsWith("Mystery Game", StringComparison.OrdinalIgnoreCase)).ToList();
        if (real.Count > 0) lines.Add("Next · " + string.Join(", ", real.Select(g => g.Title)) + (real[0].FromUtc > DateTime.MinValue ? $" ({Formatters.DayTime(real[0].FromUtc.ToLocalTime())})" : ""));
        else if (next.Count > 0) lines.Add("Next · a mystery game" + (next[0].FromUtc > DateTime.MinValue ? $" ({Formatters.DayTime(next[0].FromUtc.ToLocalTime())})" : ""));
        return (title, sub, string.Join("\n", lines));
    }

    /// <summary>"Strange Antiquities|Other" - what was announced, to say each week's games once.</summary>
    public static string Key(IReadOnlyList<EpicGame> now) => string.Join("|", now.Select(g => g.Title).OrderBy(t => t, StringComparer.Ordinal));
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace PCDynamicIsland.Core;

/// <summary>Spellings to try when the weather geocoder doesn't know the typed city ("fayoum" -> "El Fayoum", "Al Fayyum").
/// Arabic / Egyptian place names are written many ways; the first variant that resolves wins. Pure logic.</summary>
public static class GeoNames
{
    public const int MaxTries = 8;

    public static IReadOnlyList<string> Variants(string city)
    {
        var res = new List<string>();
        void Add(string s) { s = s.Trim(); if (s.Length > 1 && !res.Contains(s, StringComparer.OrdinalIgnoreCase)) res.Add(s); }
        string c = city.Trim();
        Add(c);
        string head = c.Split(',')[0].Trim();          // "Fayoum, Egypt" -> "Fayoum"
        Add(head);
        string bare = head;
        foreach (var p in new[] { "al ", "el ", "al-", "el-" })
            if (bare.StartsWith(p, StringComparison.OrdinalIgnoreCase)) { bare = bare[p.Length..]; break; }
        var spellings = new List<string> { bare };
        foreach (var (a, b) in new[] { ("ou", "u"), ("u", "ou"), ("ay", "ayy"), ("ai", "ay"), ("ee", "i"), ("oo", "u"), ("e", "a") })
        {
            int i = bare.IndexOf(a, StringComparison.OrdinalIgnoreCase);
            if (i >= 0) spellings.Add(bare[..i] + b + bare[(i + a.Length)..]);
        }
        foreach (var s in spellings) { Add("El " + Title(s)); Add("Al " + Title(s)); Add(Title(s)); }
        return res.Take(MaxTries).ToList();
    }

    private static string Title(string s) => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(s.ToLowerInvariant());
}

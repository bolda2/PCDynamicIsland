using System;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace PCDynamicIsland.Core;

/// <summary>
/// Where goal-card pictures come from: the player's photo from Wikipedia (free, no key), else ESPN's shirt picture with the scorer's
/// number in the team kit; team crests from ESPN's CDN. Only https images on these hosts are ever downloaded. Pure logic.
/// </summary>
public static class PhotoLookup
{
    public static string WikiSearchUrl(string playerName) =>
        "https://en.wikipedia.org/w/api.php?action=query&format=json&formatversion=2&generator=search&gsrlimit=1&prop=pageimages&piprop=thumbnail&pithumbsize=500&gsrsearch="
        + Uri.EscapeDataString(playerName + " footballer");

    /// <summary>Thumbnail URL from the Wikipedia search answer, only if the page is about this player (the surname must be in the title).</summary>
    public static string? ParseWikiThumb(string json, string playerName)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("query", out var q) || !q.TryGetProperty("pages", out var pages) || pages.GetArrayLength() == 0) return null;
            var p = pages[0];
            string title = p.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "";
            if (!TitleMatches(title, playerName)) return null;
            if (!p.TryGetProperty("thumbnail", out var th) || !th.TryGetProperty("source", out var src)) return null;
            string url = src.GetString() ?? "";
            return IsTrustedImage(url) ? url : null;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>"Dominik Szoboszlai" matches "Dominik Szoboszlai"; "Vinícius Júnior" matches "Vinicius Junior (footballer)". Accents ignored.</summary>
    public static bool TitleMatches(string title, string playerName)
    {
        var parts = Fold(playerName).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return false;
        string t = Fold(title);
        return t.Contains(parts[^1], StringComparison.Ordinal) || (parts.Length > 1 && t.Contains(parts[0], StringComparison.Ordinal) && parts[0].Length > 3);
    }

    public static string JerseyUrl(string leagueId, string eventId, string athleteId) =>
        Digits(eventId) && Digits(athleteId) && leagueId.All(c => char.IsLetterOrDigit(c) || c == '.')
            ? $"https://stitcher.espn.com/sports/soccer/leagues/{leagueId}/events/{eventId}/athletes/{athleteId}/jersey.png?darkMode=true" : "";

    /// <summary>https on Wikimedia / ESPN image hosts only.</summary>
    public static bool IsTrustedImage(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps) return false;
        string h = u.Host.ToLowerInvariant();
        return h.EndsWith(".wikimedia.org", StringComparison.Ordinal) || h == "a.espncdn.com" || h == "stitcher.espn.com" || h == "cdn.discordapp.com";
    }

    private static bool Digits(string s) => s.Length > 0 && s.All(char.IsDigit);

    private static string Fold(string s)
    {
        var sb = new StringBuilder();
        foreach (char c in s.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }
}

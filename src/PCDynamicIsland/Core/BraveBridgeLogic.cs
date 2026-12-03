using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PCDynamicIsland.Core;

/// <summary>One page's media state as reported by the Brave extension (every string is length-limited, nothing is trusted).</summary>
public sealed record BraveMedia(int TabId, string Title, string Artist, string Album, string ArtworkUrl, string Host, string Site,
    bool Playing, double PositionSeconds, double DurationSeconds, bool CanNext, bool CanPrev, bool CanSeek);

/// <summary>Rules for the loopback bridge between the Brave extension and the island: auth, origin checks, payload parsing, site naming, commands.</summary>
public static class BraveBridgeLogic
{
    public const string MediaPath = "/v1/media", PingPath = "/v1/ping";
    public static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(6);

    public static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();

    public static bool TokenOk(string? presented, string expected)
    {
        if (string.IsNullOrEmpty(expected) || string.IsNullOrEmpty(presented)) return false;
        var a = Encoding.UTF8.GetBytes(presented); var b = Encoding.UTF8.GetBytes(expected);
        return CryptographicOperations.FixedTimeEquals(a, b);
    }

    /// <summary>"Bearer abc" -> "abc".</summary>
    public static string? BearerToken(string? authorization) =>
        authorization != null && authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? authorization[7..].Trim() : null;

    /// <summary>Only the loopback names with our port are accepted as Host (blocks DNS-rebinding).</summary>
    public static bool HostOk(string? hostHeader, int port) =>
        hostHeader != null && (hostHeader.Equals($"127.0.0.1:{port}", StringComparison.OrdinalIgnoreCase) || hostHeader.Equals($"localhost:{port}", StringComparison.OrdinalIgnoreCase));

    /// <summary>Requests from ordinary web pages (Origin http/https) are refused; the extension's service worker sends a chrome-extension:// origin.</summary>
    public static bool OriginOk(string? origin) =>
        string.IsNullOrEmpty(origin) || origin.StartsWith("chrome-extension://", StringComparison.OrdinalIgnoreCase);

    public static (string Host, string Site) Classify(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttps && u.Scheme != Uri.UriSchemeHttp)) return ("", "Brave");
        string h = u.Host.ToLowerInvariant();
        string site = h switch
        {
            "music.youtube.com" => "YouTube Music",
            "www.youtube.com" or "youtube.com" or "m.youtube.com" => "YouTube",
            "open.spotify.com" => "Spotify Web",
            "soundcloud.com" or "www.soundcloud.com" => "SoundCloud",
            "www.twitch.tv" or "twitch.tv" => "Twitch",
            _ when h.EndsWith(".bandcamp.com") => "Bandcamp",
            _ => "Brave"
        };
        return (h, site);
    }

    private static string Clip(string? s, int max) { s = (s ?? "").Replace("\r", " ").Replace("\n", " ").Trim(); return s.Length > max ? s[..max] : s; }

    public static BraveMedia? ParseMedia(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object) return null;
            string title = Clip(Str(r, "title"), 200);
            if (title.Length == 0) return null;
            var (host, site) = Classify(Str(r, "url"));
            string art = Str(r, "artwork");
            if (!(Uri.TryCreate(art, UriKind.Absolute, out var au) && au.Scheme == Uri.UriSchemeHttps)) art = "";
            return new BraveMedia((int)Math.Clamp(Num(r, "tabId"), 0, int.MaxValue), title, Clip(Str(r, "artist"), 120), Clip(Str(r, "album"), 120), art, host, site,
                Bool(r, "playing"), Math.Max(0, Finite(Num(r, "position"))), Math.Max(0, Finite(Num(r, "duration"))),
                Bool(r, "canNext"), Bool(r, "canPrev"), Bool(r, "canSeek"));
        }
        catch (JsonException) { return null; }
    }

    private static double Finite(double d) => double.IsNaN(d) || double.IsInfinity(d) ? 0 : d;
    private static string Str(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    private static double Num(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
    private static bool Bool(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;

    public static bool IsStale(DateTime lastSeenUtc, DateTime nowUtc) => nowUtc - lastSeenUtc > StaleAfter;
}

/// <summary>Commands waiting for the extension; it picks them up in the reply to its next state post (so the app never connects out).</summary>
public sealed class BraveCommandQueue
{
    private readonly ConcurrentQueue<string> _q = new();
    private static readonly string[] Allowed = { "playpause", "next", "prev" };

    public bool EnqueueSimple(string cmd)
    {
        if (!Allowed.Contains(cmd)) return false;
        Trim(); _q.Enqueue(JsonSerializer.Serialize(new { cmd })); return true;
    }

    public void EnqueueSeek(double seconds)
    {
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0 || seconds > 86400) return;
        Trim(); _q.Enqueue(JsonSerializer.Serialize(new { cmd = "seek", seconds }));
    }

    private void Trim() { while (_q.Count >= 8) _q.TryDequeue(out _); }

    /// <summary>JSON reply body: {"commands":[...]}.</summary>
    public string DrainAsReply()
    {
        var items = new System.Collections.Generic.List<string>();
        while (_q.TryDequeue(out var c)) items.Add(c);
        return "{\"commands\":[" + string.Join(",", items) + "]}";
    }
}

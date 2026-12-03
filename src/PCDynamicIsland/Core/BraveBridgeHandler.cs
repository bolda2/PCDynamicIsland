using System;
using System.Collections.Generic;

namespace PCDynamicIsland.Core;

/// <summary>Outcome of one bridge request. <see cref="Media"/> is set only for an accepted POST /v1/media.</summary>
public sealed record BridgeResponse(int Status, string Body, BraveMedia? Media);

/// <summary>
/// Pure request handling of the Brave bridge (no sockets): Host check (anti DNS-rebinding) -> Origin check (no web pages) -> bearer token ->
/// route. GET /v1/ping answers {"ok":true}; POST /v1/media takes the extension's state and answers with the queued commands.
/// </summary>
public static class BraveBridgeHandler
{
    public static BridgeResponse Process(HttpRequestLite req, int port, string token, BraveCommandQueue commands)
    {
        string? Header(string name) => req.Headers.TryGetValue(name, out var v) ? v : null;
        if (!BraveBridgeLogic.HostOk(Header("host"), port)) return new(403, "{\"error\":\"bad host\"}", null);
        if (!BraveBridgeLogic.OriginOk(Header("origin"))) return new(403, "{\"error\":\"bad origin\"}", null);
        if (!BraveBridgeLogic.TokenOk(BraveBridgeLogic.BearerToken(Header("authorization")), token)) return new(401, "{\"error\":\"unauthorized\"}", null);

        if (req.Path == BraveBridgeLogic.PingPath)
            return req.Method == "GET" ? new(200, "{\"ok\":true,\"app\":\"PCDynamicIsland\"}", null) : new(405, "{\"error\":\"method\"}", null);
        if (req.Path == BraveBridgeLogic.MediaPath)
        {
            if (req.Method != "POST") return new(405, "{\"error\":\"method\"}", null);
            var media = BraveBridgeLogic.ParseMedia(req.Body);
            if (media == null) return new(400, "{\"error\":\"bad media\"}", null);
            return new(200, commands.DrainAsReply(), media);
        }
        return new(404, "{\"error\":\"not found\"}", null);
    }

    /// <summary>Island media state for a page reported by the extension. The source label is the site (YouTube Music, Spotify Web, ...), the artwork is attached by the caller.</summary>
    public static MediaInfo ToMediaInfo(BraveMedia m) => new()
    {
        HasSession = true,
        Source = MediaSource.Brave,
        SourceName = m.Site,
        Key = $"{m.TabId}|{m.Title}|{m.Artist}",
        Title = m.Title,
        Artist = m.Artist,
        Status = m.Playing ? "Playing" : "Paused",
        IsPlaying = m.Playing,
        Duration = TimeSpan.FromSeconds(m.DurationSeconds),
        BasePosition = TimeSpan.FromSeconds(m.PositionSeconds),
        SnapshotUtc = DateTime.UtcNow,
        Rate = 1.0,
        CanPlayPause = true, CanNext = m.CanNext, CanPrev = m.CanPrev, CanSeek = m.CanSeek && m.DurationSeconds > 0,
    };

    /// <summary>Art is fetched only for https URLs whose host is a real name (no IP literals, no localhost / .local / .internal), so a page cannot make the app probe the LAN.</summary>
    public static bool IsSafeArtworkUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps
        && u.HostNameType == UriHostNameType.Dns && u.Host.Contains('.')
        && !u.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) && !u.Host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase)
        && !u.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase);
}

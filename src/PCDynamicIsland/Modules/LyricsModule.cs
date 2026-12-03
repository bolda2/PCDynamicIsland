using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>Synced lyrics for a track (Lines null = none found).</summary>
public sealed record LyricsLoaded(string TrackKey, IReadOnlyList<LrcLine>? Lines);

/// <summary>
/// Synced lyrics from LRCLIB (https://lrclib.net, free, no account). Only the song title, artist and length are sent, and only while the
/// "Lyrics" setting is on. Results are cached in memory for the session.
/// </summary>
public sealed class LyricsModule : IIslandModule
{
    public string Name => "Lyrics (LRCLIB)";
    private static readonly HttpClient Http = CreateClient();
    private IslandContext _ctx = null!;
    private IDisposable? _sub;
    private string _lastKey = "";
    private readonly Dictionary<string, IReadOnlyList<LrcLine>?> _cache = new();
    private CancellationTokenSource? _cts;

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(12), BaseAddress = new Uri("https://lrclib.net/") };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("PCDynamicIsland/0.3");
        return c;
    }

    public void Start(IslandContext ctx)
    {
        _ctx = ctx;
        _sub = ctx.Bus.Subscribe<MediaUpdated>(m => OnMedia(m.Info));
    }

    private void OnMedia(MediaInfo info)
    {
        if (!_ctx.Settings.LyricsEnabled || !info.HasSession || string.IsNullOrWhiteSpace(info.Title)) return;
        string key = info.Key.Length > 0 ? info.Key : info.Title + "|" + info.Artist;
        if (key == _lastKey) return;
        _lastKey = key;
        lock (_cache)
            if (_cache.TryGetValue(key, out var hit)) { _ctx.Bus.Publish(new LyricsLoaded(key, hit)); return; }
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        _ = FetchAsync(key, info.Title, info.Artist, info.Duration, cts.Token);
    }

    private async Task FetchAsync(string key, string title, string artist, TimeSpan duration, CancellationToken ct)
    {
        IReadOnlyList<LrcLine>? lines = null;
        try
        {
            var (a, t) = Lyrics.SearchTerms(title, artist);
            lines = await SearchAsync(t, a, duration, ct);
            if (lines == null && a.Length > 0) lines = await SearchAsync(t, "", duration, ct);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex) { Logger.Error("Lyrics lookup failed", ex); }
        lock (_cache) { if (_cache.Count > 100) _cache.Clear(); _cache[key] = lines; }
        if (!ct.IsCancellationRequested) _ctx.Bus.Publish(new LyricsLoaded(key, lines));
    }

    private static async Task<IReadOnlyList<LrcLine>?> SearchAsync(string track, string artist, TimeSpan duration, CancellationToken ct)
    {
        if (track.Length == 0) return null;
        string q = "api/search?track_name=" + Uri.EscapeDataString(track) + (artist.Length > 0 ? "&artist_name=" + Uri.EscapeDataString(artist) : "");
        using var resp = await Http.GetAsync(q, ct);
        if (!resp.IsSuccessStatusCode) return null;
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
        string? best = null; double bestDiff = double.MaxValue;
        foreach (var el in doc.RootElement.EnumerateArray())
        {
            if (!el.TryGetProperty("syncedLyrics", out var sl) || sl.ValueKind != JsonValueKind.String) continue;
            double d = el.TryGetProperty("duration", out var du) && du.TryGetDouble(out var dv) ? dv : 0;
            double diff = duration > TimeSpan.Zero && d > 0 ? Math.Abs(d - duration.TotalSeconds) : 0;
            if (duration > TimeSpan.Zero && d > 0 && diff > 8) continue;     // a different version of the song
            if (diff < bestDiff) { bestDiff = diff; best = sl.GetString(); }
        }
        var lines = Lyrics.Parse(best);
        return lines.Count > 0 ? lines : null;
    }

    public void Dispose() { _sub?.Dispose(); _cts?.Cancel(); }
}

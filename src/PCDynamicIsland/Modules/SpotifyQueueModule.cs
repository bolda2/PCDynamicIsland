using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>The next song in your Spotify queue (empty title = none / not connected).</summary>
public sealed record UpNextChanged(string Title, string Artist);
public sealed record SpotifyConnectRequested;

/// <summary>
/// "Up next" from Spotify's own Web API: you create a free app on developer.spotify.com, add the redirect address shown in Settings and
/// paste its Client ID; Connect opens Spotify's sign-in in your browser (PKCE: no secret is stored). Only the refresh token is kept,
/// encrypted for your Windows account. The queue is read once when the song changes (two scopes: read playback state).
/// </summary>
public sealed class SpotifyQueueModule : IIslandModule
{
    public string Name => "Spotify up next";
    public const int Port = 47835;
    public static string RedirectUri => $"http://127.0.0.1:{Port}/callback";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    private IslandContext _ctx = null!;
    private string _access = "", _trackKey = "";
    private DateTime _accessUntil = DateTime.MinValue;
    private CancellationTokenSource? _fetchCts;
    private int _connecting;

    public string Status { get; private set; } = "Not connected";
    public bool Connected => _ctx.Settings.SpotifyRefreshToken.Length > 0 && _ctx.Settings.SpotifyClientId.Trim().Length > 0;

    public void Start(IslandContext ctx)
    {
        _ctx = ctx;
        Status = Connected ? "Connected" : "Not connected";
        ctx.Bus.Subscribe<MediaUpdated>(m => OnMedia(m.Info));
        ctx.Bus.Subscribe<SpotifyConnectRequested>(r => { _ = ConnectAsync(); });
    }

    private void OnMedia(MediaInfo i)
    {
        if (!_ctx.Settings.SpotifyUpNext || !Connected || !i.HasSession || i.Source != MediaSource.Spotify) return;
        if (i.Key == _trackKey) return;
        _trackKey = i.Key;
        _fetchCts?.Cancel();
        var cts = _fetchCts = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            try { await Task.Delay(1500, cts.Token); await FetchAsync(cts.Token); }       // Spotify's queue settles a moment after the change
            catch (OperationCanceledException) { }
            catch (Exception ex) { Logger.Info("Up next: " + ex.GetType().Name); }
        });
    }

    private async Task FetchAsync(CancellationToken ct)
    {
        if (!await EnsureTokenAsync(ct)) return;
        using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.spotify.com/v1/me/player/queue");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _access);
        using var resp = await Http.SendAsync(req, ct);
        if (resp.StatusCode == HttpStatusCode.Unauthorized) { _accessUntil = DateTime.MinValue; return; }
        if (!resp.IsSuccessStatusCode) { Logger.Info($"Up next: HTTP {(int)resp.StatusCode}"); return; }
        var next = SpotifyQueue.ParseNext(await resp.Content.ReadAsStringAsync(ct));
        _ctx.Bus.Publish(new UpNextChanged(next?.Title ?? "", next?.Artist ?? ""));
    }

    private async Task<bool> EnsureTokenAsync(CancellationToken ct)
    {
        if (_access.Length > 0 && DateTime.UtcNow < _accessUntil) return true;
        var s = _ctx.Settings;
        string refresh = s.SpotifyRefreshToken;
        if (refresh.Length == 0) return false;
        var form = new FormUrlEncodedContent(new Dictionary<string, string>
            { ["grant_type"] = "refresh_token", ["refresh_token"] = refresh, ["client_id"] = s.SpotifyClientId.Trim() });
        using var resp = await Http.PostAsync("https://accounts.spotify.com/api/token", form, ct);
        string body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            if (resp.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized) { s.SpotifyRefreshToken = ""; s.Commit(); Status = "Signed out by Spotify - connect again"; }
            return false;
        }
        Take(body);
        return _access.Length > 0;
    }

    private void Take(string tokenJson)
    {
        var t = SpotifyQueue.ParseToken(tokenJson);
        if (t == null) return;
        _access = t.Value.Access;
        _accessUntil = DateTime.UtcNow.AddSeconds(Math.Max(60, t.Value.ExpiresIn - 60));
        if (t.Value.Refresh.Length > 0) { _ctx.Settings.SpotifyRefreshToken = t.Value.Refresh; _ctx.Settings.Commit(); }
    }

    /// <summary>Sign-in in your browser; a one-off listener on 127.0.0.1 takes Spotify's answer (three minutes at most).</summary>
    public async Task ConnectAsync()
    {
        string clientId = _ctx.Settings.SpotifyClientId.Trim();
        if (clientId.Length < 16 || Interlocked.Exchange(ref _connecting, 1) == 1) { if (clientId.Length < 16) Status = "Paste your app's Client ID first"; return; }
        TcpListener? listener = null;
        try
        {
            string verifier = SpotifyQueue.Base64Url(RandomNumberGenerator.GetBytes(48));
            string challenge = SpotifyQueue.Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
            string state = SpotifyQueue.Base64Url(RandomNumberGenerator.GetBytes(16));
            listener = new TcpListener(IPAddress.Loopback, Port);
            listener.Start();
            string url = "https://accounts.spotify.com/authorize?response_type=code&client_id=" + Uri.EscapeDataString(clientId)
                + "&scope=" + Uri.EscapeDataString("user-read-playback-state user-read-currently-playing")
                + "&redirect_uri=" + Uri.EscapeDataString(RedirectUri) + "&code_challenge_method=S256&code_challenge=" + challenge + "&state=" + state;
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
            Status = "Waiting for Spotify in your browser…";

            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            using var client = await listener.AcceptTcpClientAsync(cts.Token);
            using var stream = client.GetStream();
            var reader = new StreamReader(stream, Encoding.ASCII);
            string line = await reader.ReadLineAsync(cts.Token) ?? "";
            var (code, gotState, error) = SpotifyQueue.ParseCallback(line);
            string page = code.Length > 0 && gotState == state ? "Connected - you can close this tab and go back to the island." : "Spotify didn't connect" + (error.Length > 0 ? ": " + error : "") + ". Try again from the island's Settings.";
            byte[] html = Encoding.UTF8.GetBytes($"<!doctype html><meta charset=utf-8><title>PC Dynamic Island</title><body style='font:16px Segoe UI;background:#111;color:#eee;padding:40px'>{WebUtility.HtmlEncode(page)}</body>");
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {html.Length}\r\nConnection: close\r\n\r\n"), cts.Token);
            await stream.WriteAsync(html, cts.Token);
            if (code.Length == 0 || gotState != state) { Status = "Not connected" + (error.Length > 0 ? $" ({error})" : ""); return; }

            var form = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = RedirectUri, ["client_id"] = clientId, ["code_verifier"] = verifier,
            });
            using var resp = await Http.PostAsync("https://accounts.spotify.com/api/token", form);
            string body = await resp.Content.ReadAsStringAsync();
            if (!resp.IsSuccessStatusCode) { Status = $"Spotify refused the sign-in ({(int)resp.StatusCode}) - check the redirect address in your app"; return; }
            Take(body);
            Status = Connected ? "Connected" : "Not connected";
            Logger.Info("Spotify up next: connected");
            _trackKey = "";
        }
        catch (OperationCanceledException) { Status = "Sign-in timed out - try again"; }
        catch (SocketException) { Status = $"Port {Port} is busy - close what uses it and try again"; }
        catch (Exception ex) { Status = "Spotify sign-in failed"; Logger.Error("Spotify connect failed", ex); }
        finally { listener?.Stop(); Interlocked.Exchange(ref _connecting, 0); }
    }

    public void Disconnect()
    {
        _ctx.Settings.SpotifyRefreshToken = ""; _ctx.Settings.Commit();
        _access = ""; _accessUntil = DateTime.MinValue; Status = "Not connected";
        _ctx.Bus.Publish(new UpNextChanged("", ""));
    }

    public void Dispose() { _fetchCts?.Cancel(); }
}

/// <summary>Spotify answers, parsed (pure, testable).</summary>
public static class SpotifyQueue
{
    public static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>The first song in "queue" (title, artists joined with ", "); null when the queue is empty.</summary>
    public static (string Title, string Artist)? ParseNext(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("queue", out var q) || q.ValueKind != JsonValueKind.Array || q.GetArrayLength() == 0) return null;
            var first = q[0];
            string title = first.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
            var artists = new List<string>();
            if (first.TryGetProperty("artists", out var a) && a.ValueKind == JsonValueKind.Array)
                foreach (var x in a.EnumerateArray()) if (x.TryGetProperty("name", out var an) && an.GetString() is { Length: > 0 } s) artists.Add(s);
            if (artists.Count == 0 && first.TryGetProperty("show", out var show) && show.TryGetProperty("name", out var sn)) artists.Add(sn.GetString() ?? "");   // podcasts
            return title.Length == 0 ? null : (title, string.Join(", ", artists));
        }
        catch (JsonException) { return null; }
    }

    public static (string Access, string Refresh, int ExpiresIn)? ParseToken(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            string access = r.TryGetProperty("access_token", out var a) ? a.GetString() ?? "" : "";
            if (access.Length == 0) return null;
            return (access, r.TryGetProperty("refresh_token", out var rf) ? rf.GetString() ?? "" : "", r.TryGetProperty("expires_in", out var e) && e.TryGetInt32(out int ei) ? ei : 3600);
        }
        catch (JsonException) { return null; }
    }

    /// <summary>"GET /callback?code=X&amp;state=Y HTTP/1.1" -> (code, state, error).</summary>
    public static (string Code, string State, string Error) ParseCallback(string requestLine)
    {
        var parts = requestLine.Split(' ');
        if (parts.Length < 2 || !parts[1].StartsWith("/callback", StringComparison.Ordinal)) return ("", "", "");
        int q = parts[1].IndexOf('?');
        string code = "", state = "", error = "";
        if (q >= 0)
            foreach (var kv in parts[1][(q + 1)..].Split('&'))
            {
                int eq = kv.IndexOf('=');
                if (eq <= 0) continue;
                string k = kv[..eq], v = Uri.UnescapeDataString(kv[(eq + 1)..].Replace('+', ' '));
                if (k == "code") code = v; else if (k == "state") state = v; else if (k == "error") error = v;
            }
        return (code, state, error);
    }
}

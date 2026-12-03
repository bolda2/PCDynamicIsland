using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>Voice channel state (null = not in a call) and a status line for Settings.</summary>
public sealed record DiscordVoiceChanged(VoiceRoom? Room, string Status);
/// <summary>Settings > Discord > Connect: ask Discord to authorize again.</summary>
public sealed record DiscordConnectRequested;

/// <summary>
/// Who is talking in your Discord voice channel, with mute / deafen. Talks only to the Discord app on this PC through its local RPC
/// pipe, using your own Discord application (Client ID + secret you enter in Settings). Discord asks you once to authorize it;
/// the tokens are stored encrypted (DPAPI). If Discord isn't running the module waits quietly and retries.
/// </summary>
public sealed class DiscordVoiceModule : IIslandModule
{
    public string Name => "Discord voice";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private IslandContext _ctx = null!;
    private CancellationTokenSource? _cts;
    private NamedPipeClientStream? _pipe;
    private readonly SemaphoreSlim _write = new(1, 1);
    private VoiceRoom? _room;
    private bool _selfMute, _selfDeaf, _authorizeAsked;
    private string _key = "";
    public string Status { get; private set; } = "Off";
    public VoiceRoom? Room => _room;

    public void Start(IslandContext ctx)
    {
        _ctx = ctx;
        ctx.Settings.Changed += Apply;
        ctx.Bus.Subscribe<DiscordConnectRequested>(_ => Reconnect());
        Apply();
    }

    private void Apply()
    {
        var s = _ctx.Settings;
        string key = s.DiscordEnabled ? s.DiscordClientId + "|" + (s.DiscordSecretProtected.Length > 0) : "";
        if (key == _key) return;
        _key = key;
        _cts?.Cancel(); _cts = null;
        _authorizeAsked = false;
        if (!s.DiscordEnabled) { SetStatus("Off"); Publish(null); return; }
        if (!DiscordRpc.IsValidClientId(s.DiscordClientId) || s.DiscordSecretProtected.Length == 0)
        { SetStatus("Enter your Discord application's Client ID and secret"); return; }
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _ = Task.Run(() => Loop(ct));
    }

    /// <summary>Settings button: ask Discord to authorize again (e.g. after declining the first prompt).</summary>
    public void Reconnect() { _authorizeAsked = false; _key = ""; Apply(); }

    public Task MuteAsync() => SendAsync(DiscordRpc.SetVoice(!_selfMute, null));
    public Task DeafenAsync() => SendAsync(DiscordRpc.SetVoice(null, !_selfDeaf));

    private async Task Loop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (!await ConnectAsync(ct)) { SetStatus("Waiting for Discord…"); await Task.Delay(TimeSpan.FromSeconds(20), ct); continue; }
                await SendAsync(DiscordRpc.Handshake(_ctx.Settings.DiscordClientId), DiscordRpc.OpHandshake);
                await ReadLoop(ct);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { Logger.Info("Discord RPC: " + ex.GetType().Name + " " + ex.Message); }
            finally { try { _pipe?.Dispose(); } catch { } _pipe = null; if (_room != null) { _room = null; Publish(null); } }
            try { await Task.Delay(TimeSpan.FromSeconds(10), ct); } catch (OperationCanceledException) { break; }
        }
    }

    private async Task<bool> ConnectAsync(CancellationToken ct)
    {
        for (int i = 0; i < 10; i++)
        {
            var p = new NamedPipeClientStream(".", $"discord-ipc-{i}", PipeDirection.InOut, PipeOptions.Asynchronous);
            try { await p.ConnectAsync(400, ct); _pipe = p; return true; }
            catch (Exception ex) when (ex is TimeoutException or IOException) { p.Dispose(); }
        }
        return false;
    }

    private async Task ReadLoop(CancellationToken ct)
    {
        var header = new byte[8];
        while (!ct.IsCancellationRequested && _pipe is { IsConnected: true } pipe)
        {
            await pipe.ReadExactlyAsync(header, ct);
            var (op, len) = DiscordRpc.Header(header);
            if (len is < 0 or > 4_000_000) throw new IOException("bad frame");
            var body = new byte[len];
            await pipe.ReadExactlyAsync(body, ct);
            if (op == DiscordRpc.OpClose) { SetStatus("Discord closed the connection (check the Client ID)"); return; }
            if (op != DiscordRpc.OpFrame) continue;
            using var doc = JsonDocument.Parse(body);
            await Handle(doc.RootElement);
        }
    }

    private async Task Handle(JsonElement m)
    {
        string cmd = Str(m, "cmd"), evt = Str(m, "evt");
        var data = m.TryGetProperty("data", out var d) ? d : default;
        if (evt == "ERROR")
        {
            string msg = data.ValueKind == JsonValueKind.Object ? Str(data, "message") : "";
            Logger.Info($"Discord RPC error ({cmd}): {msg}");
            if (cmd == "AUTHENTICATE") { Store(null); await StartAuth(); }
            else if (cmd == "AUTHORIZE") SetStatus("Not authorized in Discord - press Connect to try again");
            return;
        }
        switch (cmd)
        {
            case "DISPATCH" when evt == "READY":
                await StartAuth();
                break;
            case "AUTHORIZE":
                await ExchangeAsync(Str(data, "code"), null);
                break;
            case "AUTHENTICATE":
                SetStatus("Connected" + (data.TryGetProperty("user", out var u) ? " as " + Str(u, "username") : ""));
                await SendAsync(DiscordRpc.Command("GET_VOICE_SETTINGS"));
                await SendAsync(DiscordRpc.Subscribe("VOICE_CHANNEL_SELECT"));
                await SendAsync(DiscordRpc.Subscribe("VOICE_SETTINGS_UPDATE"));
                await SendAsync(DiscordRpc.Command("GET_SELECTED_VOICE_CHANNEL"));
                break;
            case "GET_VOICE_SETTINGS":
                _selfMute = Bool(data, "mute"); _selfDeaf = Bool(data, "deaf");
                if (_room != null) { _room = _room with { SelfMuted = _selfMute, SelfDeafened = _selfDeaf }; Publish(_room); }
                break;
            case "GET_SELECTED_VOICE_CHANNEL":
            {
                var old = _room;
                _room = DiscordRpc.Room(data, _selfMute, _selfDeaf);
                if (old != null && old.ChannelId != _room?.ChannelId) await ChannelSubs(old.ChannelId, false);
                if (_room != null && old?.ChannelId != _room.ChannelId) await ChannelSubs(_room.ChannelId, true);
                Publish(_room);
                break;
            }
            case "DISPATCH" when evt == "VOICE_CHANNEL_SELECT":
                await SendAsync(DiscordRpc.Command("GET_SELECTED_VOICE_CHANNEL"));
                break;
            case "DISPATCH" when evt == "VOICE_SETTINGS_UPDATE":
                _selfMute = Bool(data, "mute"); _selfDeaf = Bool(data, "deaf");
                if (_room != null) { _room = DiscordRpc.Apply(_room, evt, data); Publish(_room); }
                break;
            case "DISPATCH" when evt is "SPEAKING_START" or "SPEAKING_STOP" or "VOICE_STATE_CREATE" or "VOICE_STATE_UPDATE" or "VOICE_STATE_DELETE":
                if (_room != null) { _room = DiscordRpc.Apply(_room, evt, data); Publish(_room); }
                break;
        }
    }

    private async Task ChannelSubs(string channelId, bool on)
    {
        foreach (var e in new[] { "SPEAKING_START", "SPEAKING_STOP", "VOICE_STATE_CREATE", "VOICE_STATE_UPDATE", "VOICE_STATE_DELETE" })
            await SendAsync(on ? DiscordRpc.Subscribe(e, channelId) : DiscordRpc.Unsubscribe(e, channelId));
    }

    /// <summary>Valid token -> AUTHENTICATE; expired -> refresh; none -> ask Discord to authorize (once per session, or on Connect).</summary>
    private async Task StartAuth()
    {
        var s = _ctx.Settings;
        string token = s.DiscordAccessToken;
        if (token.Length > 0 && s.DiscordTokenExpiryUtc > DateTime.UtcNow.AddMinutes(5)) { await SendAsync(DiscordRpc.Authenticate(token)); return; }
        string refresh = s.DiscordRefreshToken;
        if (refresh.Length > 0 && await ExchangeAsync(null, refresh)) return;
        if (_authorizeAsked) { SetStatus("Press Connect in Settings to authorize in Discord"); return; }
        _authorizeAsked = true;
        SetStatus("Approve PC Dynamic Island in the Discord window");
        await SendAsync(DiscordRpc.Authorize(s.DiscordClientId));
    }

    private async Task<bool> ExchangeAsync(string? code, string? refresh)
    {
        var s = _ctx.Settings;
        try
        {
            using var resp = await Http.PostAsync("https://discord.com/api/oauth2/token",
                new FormUrlEncodedContent(DiscordRpc.TokenForm(s.DiscordClientId, s.DiscordSecret, code, refresh)));
            string json = await resp.Content.ReadAsStringAsync();
            if (!resp.IsSuccessStatusCode || DiscordRpc.ParseToken(json) is not { } t)
            {
                Logger.Info($"Discord token exchange failed: {(int)resp.StatusCode}");
                Store(null);
                SetStatus(code != null ? "Discord refused the code - check the secret and that http://localhost is a redirect" : "Discord session expired - press Connect");
                return false;
            }
            Store(t);
            await SendAsync(DiscordRpc.Authenticate(t.Access));
            return true;
        }
        catch (Exception ex) { Logger.Info("Discord token exchange: " + ex.GetType().Name); SetStatus("Couldn't reach Discord"); return false; }
    }

    private void Store((string Access, string Refresh, int ExpiresIn)? t)
    {
        _ctx.Dispatcher.Invoke(() =>
        {
            var s = _ctx.Settings;
            s.DiscordAccessToken = t?.Access ?? "";
            if (t == null || t.Value.Refresh.Length > 0) s.DiscordRefreshToken = t?.Refresh ?? "";
            s.DiscordTokenExpiryUtc = t == null ? default : DateTime.UtcNow.AddSeconds(t.Value.ExpiresIn);
            s.Save();          // Save, not Commit: no Changed event, the connection keeps running
        });
    }

    private async Task SendAsync(string json, int op = DiscordRpc.OpFrame)
    {
        var pipe = _pipe;
        if (pipe is not { IsConnected: true }) return;
        await _write.WaitAsync();
        try { await pipe.WriteAsync(DiscordRpc.Frame(op, json)); await pipe.FlushAsync(); }
        catch (IOException) { }
        finally { _write.Release(); }
    }

    private void SetStatus(string s) { if (Status == s) return; Status = s; Logger.Info("Discord: " + s); _ctx.Bus.Publish(new DiscordVoiceChanged(_room, s)); }
    private void Publish(VoiceRoom? r) => _ctx.Bus.Publish(new DiscordVoiceChanged(r, Status));

    private static string Str(JsonElement e, string p) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    private static bool Bool(JsonElement e, string p) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.True;

    public void Dispose() { _cts?.Cancel(); try { _pipe?.Dispose(); } catch { } }
}

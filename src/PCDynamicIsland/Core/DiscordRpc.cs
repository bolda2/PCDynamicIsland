using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PCDynamicIsland.Core;

public sealed record VoiceMember(string Id, string Name, string AvatarUrl, bool Speaking, bool Muted, bool Deafened);

/// <summary>The voice channel you are in: who is there, who is talking, and your own mute / deafen state.</summary>
public sealed record VoiceRoom(string ChannelId, string Name, IReadOnlyList<VoiceMember> Members, bool SelfMuted, bool SelfDeafened)
{
    public IEnumerable<VoiceMember> Speakers => Members.Where(m => m.Speaking);
}

/// <summary>
/// Discord's local RPC protocol (the named pipe \\.\pipe\discord-ipc-N the Discord app opens): 8-byte header (opcode, length; little
/// endian) + UTF-8 JSON. Opcodes: 0 handshake, 1 frame, 2 close. Only voice scopes are requested; nothing is sent anywhere but the
/// local Discord app and Discord's own OAuth endpoint. Pure logic (framing, messages, voice-state bookkeeping).
/// </summary>
public static class DiscordRpc
{
    public const int OpHandshake = 0, OpFrame = 1, OpClose = 2;
    public static readonly string[] Scopes = { "rpc", "rpc.voice.read", "rpc.voice.write" };
    public const string RedirectUri = "http://localhost";

    public static byte[] Frame(int op, string json)
    {
        var body = Encoding.UTF8.GetBytes(json);
        var b = new byte[8 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(0), op);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(4), body.Length);
        body.CopyTo(b, 8);
        return b;
    }

    public static (int Op, int Length) Header(ReadOnlySpan<byte> h) =>
        (BinaryPrimitives.ReadInt32LittleEndian(h), BinaryPrimitives.ReadInt32LittleEndian(h[4..]));

    public static bool IsValidClientId(string id) => id.Length is >= 15 and <= 22 && id.All(char.IsDigit);

    public static string Handshake(string clientId) => new JsonObject { ["v"] = 1, ["client_id"] = clientId }.ToJsonString();

    public static string Command(string cmd, JsonObject? args = null, string? evt = null)
    {
        var o = new JsonObject { ["cmd"] = cmd, ["nonce"] = Guid.NewGuid().ToString("N"), ["args"] = args ?? new JsonObject() };
        if (evt != null) o["evt"] = evt;
        return o.ToJsonString();
    }

    public static string Authorize(string clientId) =>
        Command("AUTHORIZE", new JsonObject { ["client_id"] = clientId, ["scopes"] = new JsonArray(Scopes.Select(s => (JsonNode)s!).ToArray()) });

    public static string Authenticate(string token) => Command("AUTHENTICATE", new JsonObject { ["access_token"] = token });
    public static string Subscribe(string evt, string? channelId = null) =>
        Command("SUBSCRIBE", channelId == null ? null : new JsonObject { ["channel_id"] = channelId }, evt);
    public static string Unsubscribe(string evt, string channelId) => Command("UNSUBSCRIBE", new JsonObject { ["channel_id"] = channelId }, evt);
    public static string SetVoice(bool? mute, bool? deaf)
    {
        var a = new JsonObject();
        if (mute != null) a["mute"] = mute.Value;
        if (deaf != null) a["deaf"] = deaf.Value;
        return Command("SET_VOICE_SETTINGS", a);
    }

    /// <summary>Form body for exchanging the AUTHORIZE code (or a refresh token) at https://discord.com/api/oauth2/token.</summary>
    public static Dictionary<string, string> TokenForm(string clientId, string secret, string? code, string? refresh) => refresh != null
        ? new() { ["client_id"] = clientId, ["client_secret"] = secret, ["grant_type"] = "refresh_token", ["refresh_token"] = refresh }
        : new() { ["client_id"] = clientId, ["client_secret"] = secret, ["grant_type"] = "authorization_code", ["code"] = code ?? "", ["redirect_uri"] = RedirectUri };

    public static (string Access, string Refresh, int ExpiresIn)? ParseToken(string json)
    {
        try
        {
            using var d = JsonDocument.Parse(json);
            var r = d.RootElement;
            if (!r.TryGetProperty("access_token", out var a)) return null;
            return (a.GetString() ?? "", r.TryGetProperty("refresh_token", out var f) ? f.GetString() ?? "" : "",
                r.TryGetProperty("expires_in", out var e) && e.TryGetInt32(out var s) ? s : 604800);
        }
        catch (JsonException) { return null; }
    }

    public static string AvatarUrl(string userId, string hash)
    {
        if (!userId.All(char.IsDigit) || userId.Length == 0) return "";
        if (hash.Length > 0 && hash.All(c => char.IsLetterOrDigit(c) || c == '_'))
            return $"https://cdn.discordapp.com/avatars/{userId}/{hash}.png?size=64";
        return ulong.TryParse(userId, out var id) ? $"https://cdn.discordapp.com/embed/avatars/{(id >> 22) % 6}.png" : "";
    }

    /// <summary>One entry of "voice_states" (GET_SELECTED_VOICE_CHANNEL) or the data of VOICE_STATE_CREATE / UPDATE.</summary>
    public static VoiceMember? Member(JsonElement vs, bool speaking = false)
    {
        if (!vs.TryGetProperty("user", out var u)) return null;
        string id = S(u, "id");
        if (id.Length == 0) return null;
        string name = S(vs, "nick") is { Length: > 0 } nick ? nick : S(u, "global_name") is { Length: > 0 } g ? g : S(u, "username");
        bool muted = B(vs, "mute"), deaf = false;
        if (vs.TryGetProperty("voice_state", out var st)) { muted |= B(st, "mute") || B(st, "self_mute"); deaf = B(st, "deaf") || B(st, "self_deaf"); }
        return new VoiceMember(id, name, AvatarUrl(id, S(u, "avatar")), speaking, muted || deaf, deaf);
    }

    /// <summary>The room from GET_SELECTED_VOICE_CHANNEL's data; null = not in a voice channel.</summary>
    public static VoiceRoom? Room(JsonElement data, bool selfMuted, bool selfDeaf)
    {
        if (data.ValueKind != JsonValueKind.Object || S(data, "id").Length == 0) return null;
        var members = new List<VoiceMember>();
        if (data.TryGetProperty("voice_states", out var vs) && vs.ValueKind == JsonValueKind.Array)
            foreach (var v in vs.EnumerateArray()) if (Member(v) is { } m) members.Add(m);
        return new VoiceRoom(S(data, "id"), S(data, "name"), members, selfMuted, selfDeaf);
    }

    /// <summary>Applies one RPC event to the room (speaking, joins / leaves / state changes, own voice settings).</summary>
    public static VoiceRoom Apply(VoiceRoom room, string evt, JsonElement data)
    {
        var list = room.Members.ToList();
        int Idx(string id) => list.FindIndex(m => m.Id == id);
        switch (evt)
        {
            case "SPEAKING_START":
            case "SPEAKING_STOP":
            {
                int i = Idx(S(data, "user_id"));
                if (i >= 0) list[i] = list[i] with { Speaking = evt == "SPEAKING_START" };
                break;
            }
            case "VOICE_STATE_CREATE":
            case "VOICE_STATE_UPDATE":
                if (Member(data) is { } m)
                {
                    int i = Idx(m.Id);
                    if (i >= 0) list[i] = m with { Speaking = list[i].Speaking }; else list.Add(m);
                }
                break;
            case "VOICE_STATE_DELETE":
                if (data.TryGetProperty("user", out var u)) list.RemoveAll(x => x.Id == S(u, "id"));
                break;
            case "VOICE_SETTINGS_UPDATE":
                return room with { SelfMuted = B(data, "mute"), SelfDeafened = B(data, "deaf") };
        }
        return room with { Members = list };
    }

    private static string S(JsonElement e, string p) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    private static bool B(JsonElement e, string p) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.True;
}

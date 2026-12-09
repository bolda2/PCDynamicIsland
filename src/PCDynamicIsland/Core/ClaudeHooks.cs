using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PCDynamicIsland.Core;

/// <summary>What a Claude Code hook told: it finished a turn, or it is waiting for you.</summary>
public sealed record ClaudeNote(string Event, string Kind, string Project, string Message, string Session)
{
    public bool Waiting => Event == "Notification";
}

/// <summary>
/// The island's two hooks in Claude Code's settings file (<c>%USERPROFILE%\.claude\settings.json</c>): "Stop" (a turn ended) and
/// "Notification" (permission or input needed). They only tell the island; they print nothing, run in the background and always
/// succeed, so Claude Code behaves as before. Adding and removing leaves everything else in the file as it was. Pure.
/// </summary>
public static class ClaudeHooks
{
    public const string Argument = "--claude-hook";
    private const string WaitingKinds = "permission_prompt|elicitation_dialog|agent_needs_input";

    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The hook's input (JSON on standard input), or null when it isn't one the island understands.</summary>
    public static ClaudeNote? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            string Get(string name) => r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            string ev = Get("hook_event_name");
            if (ev is not ("Stop" or "Notification")) return null;
            // a Stop that another Stop hook asked to continue from is not the end of the turn
            if (ev == "Stop" && r.TryGetProperty("stop_hook_active", out var active) && active.ValueKind == JsonValueKind.True) return null;
            string cwd = Get("cwd").Replace('\\', '/').TrimEnd('/');
            string project = cwd.Length == 0 ? "" : cwd[(cwd.LastIndexOf('/') + 1)..];
            string message = ev == "Stop" ? Get("last_assistant_message") : Get("message");
            return new ClaudeNote(ev, Get("notification_type"), project, FirstLine(message), Get("session_id"));
        }
        catch (JsonException) { return null; }
    }

    /// <summary>The first line with words, without markdown marks, short enough for a card.</summary>
    public static string FirstLine(string text)
    {
        foreach (var raw in text.Split('\n'))
        {
            string line = raw.Trim().TrimStart('#', '>', '-', '*', ' ').Replace("**", "").Replace("`", "").Trim();
            if (line.Length < 2 || line.StartsWith("---", StringComparison.Ordinal)) continue;
            return line.Length > 140 ? line[..139] + "…" : line;
        }
        return "";
    }

    private static JsonObject Entry(string exe, string? matcher)
    {
        var hook = new JsonObject
        {
            ["type"] = "command",
            ["command"] = exe.Replace('\\', '/'),
            ["args"] = new JsonArray(Argument),
            ["async"] = true,
        };
        var entry = new JsonObject();
        if (matcher != null) entry["matcher"] = matcher;
        entry["hooks"] = new JsonArray(hook);
        return entry;
    }

    private static bool Ours(JsonNode? hook) =>
        hook is JsonObject o
        && ((o["args"] is JsonArray args && args.Any(a => a?.GetValueKind() == JsonValueKind.String && a.GetValue<string>() == Argument))
            || (o["command"]?.GetValueKind() == JsonValueKind.String && o["command"]!.GetValue<string>().Contains(Argument, StringComparison.Ordinal)));

    /// <summary>The settings as an object; null when the file holds something else (then nothing is written).</summary>
    private static JsonObject? Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new JsonObject();
        try { return JsonNode.Parse(json, null, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject; }
        catch (JsonException) { return null; }
    }

    public static bool Connected(string? json)
    {
        var root = Read(json);
        if (root?["hooks"] is not JsonObject hooks) return false;
        return new[] { "Stop", "Notification" }.All(ev => hooks[ev] is JsonArray list
            && list.Any(e => e is JsonObject o && o["hooks"] is JsonArray inner && inner.Any(Ours)));
    }

    /// <summary>The settings with the island's hooks added (older ones of ours replaced), or null when the file can't be read safely.</summary>
    public static string? Connect(string? json, string exe)
    {
        var root = Read(json);
        if (root == null || (root["hooks"] != null && root["hooks"] is not JsonObject)) return null;
        var hooks = root["hooks"] as JsonObject;
        if (hooks == null) root["hooks"] = hooks = new JsonObject();
        foreach (var (ev, matcher) in new[] { ("Stop", (string?)null), ("Notification", WaitingKinds) })
        {
            if (hooks[ev] != null && hooks[ev] is not JsonArray) return null;
            var list = hooks[ev] as JsonArray;
            if (list == null) hooks[ev] = list = new JsonArray();
            Strip(list);
            list.Add(Entry(exe, matcher));
        }
        return root.ToJsonString(Pretty);
    }

    /// <summary>The settings without the island's hooks, or null when the file can't be read safely.</summary>
    public static string? Disconnect(string? json)
    {
        var root = Read(json);
        if (root == null) return null;
        if (root["hooks"] is JsonObject hooks)
        {
            foreach (var ev in hooks.Select(p => p.Key).ToList())
            {
                if (hooks[ev] is not JsonArray list) continue;
                bool had = Strip(list);
                if (had && list.Count == 0) hooks.Remove(ev);
            }
            if (hooks.Count == 0) root.Remove("hooks");
        }
        return root.ToJsonString(Pretty);
    }

    /// <summary>Takes our hooks out of one event's list; an entry left with no hooks goes too. True when something was ours.</summary>
    private static bool Strip(JsonArray list)
    {
        bool any = false;
        for (int i = list.Count - 1; i >= 0; i--)
        {
            if (list[i] is not JsonObject entry || entry["hooks"] is not JsonArray inner) continue;
            for (int j = inner.Count - 1; j >= 0; j--)
                if (Ours(inner[j])) { inner.RemoveAt(j); any = true; }
            if (inner.Count == 0) list.RemoveAt(i);
        }
        return any;
    }
}

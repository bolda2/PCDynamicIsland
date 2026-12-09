using System;
using System.Collections.Generic;
using System.Text.Json;

namespace PCDynamicIsland.Core;

/// <summary>
/// The newest stretch of one match's play-by-play, kept between reads: which plays are new (or were changed: a shot that became a goal keeps its
/// id) and the last ~160 plays for the replay of a goal. ESPN may slip a late play in anywhere near the end, so freshness is told by id and
/// content, never by position. Pure.
/// </summary>
public sealed class PlayWindow
{
    public const int Keep = 160;
    private readonly List<JsonElement> _plays = new();
    private readonly Dictionary<string, int> _at = new();
    private readonly Dictionary<string, string> _sig = new();

    /// <summary>How many plays the feed reported last time (-1 before the first look).</summary>
    public int Count { get; set; } = -1;
    public IReadOnlyList<JsonElement> Plays => _plays;
    /// <summary>The score on the newest play seen twice in a row below what was announced (a goal taken back): how many reads agreed.</summary>
    public int Reverts { get; set; }

    /// <summary>Takes in the plays of a fetched page (oldest first). Returns the ones that are new or changed since they were last seen, oldest
    /// first; <paramref name="quiet"/> takes them in without reporting them (history on the first look).</summary>
    public List<JsonElement> Absorb(IEnumerable<JsonElement> items, bool quiet = false)
    {
        var fresh = new List<JsonElement>();
        foreach (var p in items)
        {
            string id = Id(p);
            if (id.Length == 0) continue;
            string sig = Signature(p);
            if (_sig.TryGetValue(id, out var was) && was == sig) continue;
            _sig[id] = sig;
            if (_at.TryGetValue(id, out int i)) _plays[i] = p; else { _at[id] = _plays.Count; _plays.Add(p); }
            if (!quiet) fresh.Add(p);
        }
        if (_plays.Count > Keep + 40) Trim();
        return fresh;
    }

    private void Trim()
    {
        _plays.RemoveRange(0, _plays.Count - Keep);
        _at.Clear();
        for (int i = 0; i < _plays.Count; i++) _at[Id(_plays[i])] = i;
        var drop = new List<string>();
        foreach (var k in _sig.Keys) if (!_at.ContainsKey(k)) drop.Add(k);
        foreach (var k in drop) _sig.Remove(k);
    }

    public static string Id(JsonElement p) => p.ValueKind == JsonValueKind.Object && p.TryGetProperty("id", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    /// <summary>What makes a play "the same": its kind, whether it scored, and the running score it carries.</summary>
    private static string Signature(JsonElement p)
    {
        string type = p.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.Object && t.TryGetProperty("type", out var tt) && tt.ValueKind == JsonValueKind.String ? tt.GetString() ?? "" : "";
        bool scoring = p.TryGetProperty("scoringPlay", out var s) && s.ValueKind == JsonValueKind.True;
        string h = p.TryGetProperty("homeScore", out var hs) ? hs.ToString() : "", a = p.TryGetProperty("awayScore", out var asc) ? asc.ToString() : "";
        return $"{type}|{scoring}|{h}-{a}";
    }
}

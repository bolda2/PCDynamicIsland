using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>
/// The quick road to a goal. ESPN's play-by-play carries a goal some seconds before its scoreboard does (8 to 24 s on live Champions League
/// matches), so the live matches of the followed leagues have their newest plays read every 2 s (my team) or 5 s (the rest), and a goal
/// that is there is announced at once, scorer and all. The scoreboard stays the referee: it never announces that goal a second time, and a
/// goal it never confirms (taken back before it got there) is withdrawn.
/// </summary>
public sealed partial class FootballModule
{
    private sealed class Tail
    {
        public readonly PlayWindow Window = new();
        public bool Busy;
        public DateTime Due;
        public double Backoff;            // seconds to wait after a read that failed or found nothing (a competition without a play-by-play): 0 when all is well
        public int Fails;
    }

    private Timer? _fast;
    private readonly GoalLedger _ledger = new();                              // who has been told about which goal (guarded by _state)
    private readonly Dictionary<string, Tail> _tails = new();

    public static readonly TimeSpan FastMine = TimeSpan.FromSeconds(2), FastOther = TimeSpan.FromSeconds(5);
    private const int PageSize = 100, MaxWatched = 6;
    /// <summary>A read of the newest plays asks for a small page (25 plays): the page of 100 it used to ask for was fetched every 2 to 5 s per match.</summary>
    private const int PollPage = 25;

    /// <summary>The newest plays kept for a match being watched (oldest first), or null when it isn't: a goal's replay can start from these
    /// without asking ESPN again.</summary>
    public List<JsonElement>? CachedPlays(string matchId)
    {
        lock (_state) return _tails.TryGetValue(matchId, out var t) && t.Window.Plays.Count > 0 ? t.Window.Plays.ToList() : null;
    }

    // ------------------------------------------------------------------ the reading
    private void FastTick()
    {
        if (_disposed) return;
        bool any = false;
        try
        {
            var set = _ctx.Settings;
            if (!set.FootballEnabled || !set.FootballFastGoals) return;
            List<FootballMatch> inPlay;
            lock (_state) inPlay = _last.Values.Where(m => m.State == "in" && set.FootballLeagues.Contains(m.LeagueId)).ToList();
            var now = DateTime.UtcNow;
            var watch = inPlay.Where(m => !m.HalfTime && !m.Shootout).OrderByDescending(m => Football.IsFollowed(m, set.FootballTeams)).ThenBy(m => m.Id).Take(MaxWatched).ToList();
            foreach (var m in watch)
            {
                any = true;
                Tail t;
                lock (_state)
                {
                    if (!_tails.TryGetValue(m.Id, out t!)) _tails[m.Id] = t = new Tail();
                    if (t.Busy || t.Due > now) continue;
                    t.Busy = true;
                }
                _ = FastReadAsync(m, t, Football.IsFollowed(m, set.FootballTeams));
            }
            // matches that are over let their play-by-play go
            lock (_state)
                foreach (var id in _tails.Where(kv => !kv.Value.Busy && inPlay.All(m => m.Id != kv.Key)).Select(kv => kv.Key).ToList()) _tails.Remove(id);
        }
        catch (Exception ex) { Logger.Error("Fast goals tick failed", ex); }
        finally { if (!_disposed) _fast?.Change(any ? TimeSpan.FromMilliseconds(500) : TimeSpan.FromSeconds(10), Timeout.InfiniteTimeSpan); }
    }

    private static string PlaysUrl(string leagueId, string eventId) =>
        $"https://sports.core.api.espn.com/v2/sports/soccer/leagues/{Uri.EscapeDataString(leagueId)}/events/{eventId}/competitions/{eventId}/plays";

    private static async Task<(int Count, List<JsonElement> Items)> PlaysPageAsync(string url, int page, int size, CancellationToken ct)
    {
        string json = await Http.GetStringAsync($"{url}?limit={size}&page={page}&_={DateTime.UtcNow.Ticks / TimeSpan.TicksPerSecond}", ct);
        using var doc = JsonDocument.Parse(json);
        int count = doc.RootElement.TryGetProperty("count", out var c) && c.TryGetInt32(out int n) ? n : 0;
        var items = doc.RootElement.TryGetProperty("items", out var arr) && arr.ValueKind == JsonValueKind.Array
            ? arr.EnumerateArray().Select(e => e.Clone()).ToList() : new List<JsonElement>();
        return (count, items);
    }

    private async Task FastReadAsync(FootballMatch m, Tail t, bool mine)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            string url = PlaysUrl(m.LeagueId, m.Id);
            var w = t.Window;
            if (w.Count < 0)
            {
                // first look: what is there is history. Remember where it ends and keep the newest plays, so a goal soon after has its build-up
                int count = (await PlaysPageAsync(url, 1, 1, cts.Token)).Count;
                if (count <= 0) { lock (_state) t.Backoff = Math.Min(60, Math.Max(15, t.Backoff * 2)); return; }      // not published (yet)
                int last = Math.Max(1, (count + PageSize - 1) / PageSize);
                for (int pg = Math.Max(1, last - 1); pg <= last; pg++) w.Absorb((await PlaysPageAsync(url, pg, PageSize, cts.Token)).Items, quiet: true);
                w.Count = count;
                return;
            }
            int page = Math.Max(1, (w.Count + PollPage - 1) / PollPage);
            var first = await PlaysPageAsync(url, page, PollPage, cts.Token);
            int seen = first.Count;
            if (seen == 0 && first.Items.Count == 0) { lock (_state) { t.Backoff = Math.Min(60, Math.Max(15, t.Backoff * 2)); } return; }     // no play-by-play for this match
            lock (_state) { t.Backoff = 0; t.Fails = 0; }
            var fresh = w.Absorb(first.Items);
            for (int next = page + 1; (next - 1) * PollPage < seen && next <= page + 4; next++)
            {
                var more = await PlaysPageAsync(url, next, PollPage, cts.Token);
                seen = Math.Max(seen, more.Count);
                fresh.AddRange(w.Absorb(more.Items));
            }
            w.Count = seen;
            if (fresh.Count > 0) Announce(m, t, fresh);
        }
        catch (Exception ex)
        {
            // a feed that fails is asked less and less often, and only the first failure is written down
            bool first = false;
            lock (_state) { first = ++t.Fails == 1; t.Backoff = Math.Min(60, Math.Max(10, t.Backoff * 2)); }
            if (first) Logger.Info($"Fast goals {m.LeagueId}/{m.Id}: {ex.GetType().Name}");
        }
        finally { lock (_state) { t.Busy = false; t.Due = DateTime.UtcNow + TimeSpan.FromSeconds(Math.Max(t.Backoff, (mine ? FastMine : FastOther).TotalSeconds * (Quiet ? (mine ? 1.5 : 4) : 1))); } }
    }

    /// <summary>A goal among the new plays that the scoreboard hasn't shown yet is announced now; a goal taken back (the feed's own score fell
    /// below what was announced, twice running) is withdrawn the way the scoreboard's VAR is.</summary>
    private void Announce(FootballMatch m, Tail t, List<JsonElement> fresh)
    {
        List<MatchChange> changes;
        lock (_state)
        {
            if (!_last.TryGetValue(m.Id, out var board)) return;
            changes = _ledger.FromPlays(board, t.Window, fresh, DateTime.UtcNow, Logger.Info);
        }
        if (changes.Count == 0) return;
        RefreshShown(m.LeagueId, m.Id);
        foreach (var c in changes) _ctx.Bus.Publish(new FootballAlert(c));
        _ctx.Bus.Publish(new FootballUpdated(_byLeague, LastError));
    }

    /// <summary>Puts a match's up-to-date version (scoreboard plus whatever the play-by-play is ahead by) into the list the island shows.</summary>
    private void RefreshShown(string leagueId, string matchId)
    {
        lock (_state)
        {
            if (!_byLeague.TryGetValue(leagueId, out var list) || !_last.TryGetValue(matchId, out var board)) return;
            var upd = list.Select(x => x.Id == matchId ? _ledger.Overlaid(board) : x).ToList();
            _byLeague = new Dictionary<string, IReadOnlyList<FootballMatch>>(_byLeague) { [leagueId] = upd };
        }
    }
}

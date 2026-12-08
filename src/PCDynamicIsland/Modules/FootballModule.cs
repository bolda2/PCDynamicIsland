using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>Latest matches of every followed league (after each poll).</summary>
public sealed record FootballUpdated(IReadOnlyDictionary<string, IReadOnlyList<FootballMatch>> ByLeague, string Error);
/// <summary>Something happened in a live match of a followed league (goal, red card, kick-off, half-time, full-time).</summary>
public sealed record FootballAlert(MatchChange Change);
/// <summary>A match of a followed league kicks off within the pre-match window (sent once per match), with the starting XIs if published.</summary>
public sealed record FootballPrematch(FootballMatch Match, TeamLineup? Home, TeamLineup? Away);
/// <summary>The starting XIs of one of my teams were just published (about an hour before kick-off).</summary>
public sealed record FootballLineups(FootballMatch Match, TeamLineup Home, TeamLineup Away);

/// <summary>
/// Live football from ESPN's public scoreboard feed (no account, no key). Only the selected leagues are requested, each on its own clock:
/// every 6 s while one of its matches is live, every 20 s around kick-off, every 10 minutes otherwise (see <see cref="NextPoll"/>). Standings are fetched on demand and cached 30 min.
/// </summary>
public sealed class FootballModule : IIslandModule
{
    public string Name => "Football (live scores)";
    private static readonly HttpClient Http = CreateClient();
    private IslandContext _ctx = null!;
    private Timer? _timer;
    private int _busy;
    private bool _disposed;
    private string _appliedKey = "";
    private readonly Dictionary<string, FootballMatch> _last = new();
    private volatile IReadOnlyDictionary<string, IReadOnlyList<FootballMatch>> _byLeague = new Dictionary<string, IReadOnlyList<FootballMatch>>();
    private readonly Dictionary<string, (DateTime At, List<TableRow> Rows)> _tables = new();
    private readonly HashSet<string> _preSent = new();
    private readonly Dictionary<string, DateTime> _xiChecked = new();
    private readonly HashSet<string> _xiSent = new();

    public IReadOnlyDictionary<string, IReadOnlyList<FootballMatch>> ByLeague => _byLeague;
    public string LastError { get; private set; } = "";
    public bool Loaded { get; private set; }

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(12), BaseAddress = new Uri("https://site.api.espn.com/") };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("PCDynamicIsland/0.5");
        return c;
    }

    public void Start(IslandContext ctx)
    {
        _ctx = ctx;
        ctx.Settings.Changed += Apply;
        Apply();
    }

    private void Apply()
    {
        if (_disposed) return;
        var s = _ctx.Settings;
        string key = s.FootballEnabled ? string.Join(",", s.FootballLeagues) : "";
        if (key == _appliedKey) return;
        _appliedKey = key;
        _timer?.Dispose(); _timer = null;
        lock (_last) _last.Clear();
        lock (_due) _due.Clear();
        _byLeague = new Dictionary<string, IReadOnlyList<FootballMatch>>(); Loaded = false;
        if (key.Length == 0) return;
        _timer = new Timer(_ => _ = PollAsync(), null, TimeSpan.FromSeconds(4), Timeout.InfiniteTimeSpan);
    }

    /// <summary>Refresh now (e.g. when the scoreboard card is opened).</summary>
    public void Poke() { if (_timer != null) _ = PollAsync(all: true); }

    /// <summary>When each league is due again: every 6 s while one of its matches is live, every 20 s around kick-off, every
    /// 10 minutes otherwise. Only the leagues that are due are asked, all at once, so a quiet or slow league never holds up a live one.</summary>
    private readonly Dictionary<string, DateTime> _due = new();
    public static readonly TimeSpan LiveEvery = TimeSpan.FromSeconds(6), SoonEvery = TimeSpan.FromSeconds(20), IdleEvery = TimeSpan.FromMinutes(10);

    private async Task PollAsync(bool all = false)
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            var leagues = _ctx.Settings.FootballLeagues.ToArray();
            var start = DateTime.UtcNow;
            string[] due;
            lock (_due) due = leagues.Where(id => all || !_due.TryGetValue(id, out var at) || at <= start.AddMilliseconds(300)).ToArray();
            int window = Math.Clamp(_ctx.Settings.FootballPrematchMinutes, 1, 120);
            var fetched = await Task.WhenAll(due.Select(async id =>
            {
                try
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                    // a fresh query every time, so no cache between here and ESPN hands back an older score
                    string json = await Http.GetStringAsync($"apis/site/v2/sports/soccer/{Uri.EscapeDataString(id)}/scoreboard?_={DateTime.UtcNow.Ticks / TimeSpan.TicksPerSecond}", cts.Token);
                    return (Id: id, List: Football.ParseScoreboard(json, id), Error: (Exception?)null);
                }
                catch (Exception ex) { return (Id: id, List: (List<FootballMatch>?)null, Error: (Exception?)ex); }
            }));
            var result = new Dictionary<string, IReadOnlyList<FootballMatch>>(_byLeague.Where(kv => leagues.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value));
            var changes = new List<MatchChange>();
            var pre = new List<FootballMatch>();
            string err = "";
            var now = DateTime.UtcNow;
            foreach (var (id, list, error) in fetched)
            {
                if (list == null)
                {
                    err = "Couldn't reach the scores service";
                    Logger.Info($"Football {id} failed: {error?.GetType().Name}");
                    // a live league is retried quickly, the others later
                    bool wasLive = result.TryGetValue(id, out var prev) && prev.Any(m => m.Live);
                    lock (_due) _due[id] = now + (wasLive ? LiveEvery : TimeSpan.FromMinutes(1));
                    continue;
                }
                result[id] = list;
                lock (_last)
                    foreach (var m in list)
                    {
                        _last.TryGetValue(m.Id, out var old);
                        changes.AddRange(Football.Diff(old, m));
                        _last[m.Id] = m;
                    }
                lock (_due) _due[id] = now + NextPoll(list, now, window);
                // my teams: look for the line-ups from 75 minutes before kick-off (checked every 3 minutes until they appear)
                foreach (var m in list.Where(m => m.State == "pre" && Football.IsFollowed(m, _ctx.Settings.FootballTeams)))
                {
                    double mins = (m.StartUtc - now).TotalMinutes;
                    if (mins is <= 20 or > 75 || _xiSent.Contains(m.Id)) continue;
                    if (_xiChecked.TryGetValue(m.Id, out var at) && (now - at).TotalMinutes < 3) continue;
                    _xiChecked[m.Id] = now;
                    if (await LineupAsync(m.LeagueId, m.Id) is { } xi && _xiSent.Add(m.Id)) _ctx.Bus.Publish(new FootballLineups(m, xi.Home, xi.Away));
                }
                if (_ctx.Settings.FootballPrematch)
                    lock (_preSent)
                        foreach (var m in list)
                        {
                            double mins = (m.StartUtc - now).TotalMinutes;
                            if (m.State == "pre" && mins > 0.5 && mins <= window + 0.5 && _preSent.Add(m.Id)) pre.Add(m);
                        }
            }
            // the goal first: alerts go out before anything else is published
            foreach (var c in changes) _ctx.Bus.Publish(new FootballAlert(c));
            _byLeague = result; Loaded = true; LastError = result.Count == 0 ? err : "";
            _ctx.Bus.Publish(new FootballUpdated(result, LastError));
            foreach (var m in pre)
            {
                var xi = await LineupAsync(m.LeagueId, m.Id);
                _ctx.Bus.Publish(new FootballPrematch(m, xi?.Home, xi?.Away));
            }
        }
        catch (Exception ex) { Logger.Error("Football poll failed", ex); }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
            if (!_disposed) _timer?.Change(UntilNext(), Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>How soon a league is asked again, from its matches.</summary>
    public static TimeSpan NextPoll(IReadOnlyList<FootballMatch> list, DateTime nowUtc, int prematchWindowMinutes)
    {
        if (list.Any(m => m.Live)) return LiveEvery;
        // from a little before the pre-match window (so the countdown fires on time) and right at kick-off
        if (list.Any(m => m.State == "pre" && (m.StartUtc - nowUtc).TotalMinutes < prematchWindowMinutes + 15)) return SoonEvery;
        return IdleEvery;
    }

    private TimeSpan UntilNext()
    {
        var now = DateTime.UtcNow;
        DateTime next;
        lock (_due) next = _due.Count == 0 ? now + IdleEvery : _due.Values.Min();
        var wait = next - now;
        return wait < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : wait > IdleEvery ? IdleEvery : wait;
    }

    /// <summary>Starting XIs of one match (ESPN match summary); null when not published yet or unreachable.</summary>
    public async Task<(TeamLineup Home, TeamLineup Away)?> LineupAsync(string leagueId, string eventId)
    {
        if (!eventId.All(char.IsDigit) || eventId.Length == 0) return null;
        try
        {
            string json = await Http.GetStringAsync($"apis/site/v2/sports/soccer/{Uri.EscapeDataString(leagueId)}/summary?event={eventId}");
            return Football.ParseLineups(json);
        }
        catch (Exception ex) { Logger.Error($"Line-ups {leagueId}/{eventId} failed", ex); return null; }
    }

    /// <summary>A team's fixtures in one competition (<paramref name="coming"/>: the season still to play; else the matches played).</summary>
    public async Task<List<TeamFixture>> TeamScheduleAsync(string leagueId, string teamId, bool coming)
    {
        if (!teamId.All(char.IsDigit) || teamId.Length == 0) return new List<TeamFixture>();
        try
        {
            string json = await Http.GetStringAsync($"apis/site/v2/sports/soccer/{Uri.EscapeDataString(leagueId)}/teams/{teamId}/schedule{(coming ? "?fixture=true" : "")}");
            return TeamCenter.ParseSchedule(json, leagueId);
        }
        catch (Exception ex) { Logger.Info($"Team schedule {leagueId}/{teamId}: {ex.GetType().Name}"); return new List<TeamFixture>(); }
    }

    /// <summary>The last stretch of a match's play-by-play (every pass, cross and shot with its place on the pitch): its two newest pages,
    /// oldest first; null when unreachable.</summary>
    public async Task<List<System.Text.Json.JsonElement>?> RecentPlaysAsync(string leagueId, string eventId)
    {
        if (!eventId.All(char.IsDigit) || eventId.Length == 0) return null;
        string url = $"https://sports.core.api.espn.com/v2/sports/soccer/leagues/{Uri.EscapeDataString(leagueId)}/events/{eventId}/competitions/{eventId}/plays";
        try
        {
            const int size = 200;
            int count;
            using (var head = System.Text.Json.JsonDocument.Parse(await Http.GetStringAsync(url + "?limit=1")))
                count = head.RootElement.TryGetProperty("count", out var c) && c.TryGetInt32(out int n) ? n : 0;
            if (count == 0) return null;
            int lastPage = (count + size - 1) / size;
            var res = new List<System.Text.Json.JsonElement>();
            for (int page = Math.Max(1, lastPage - 1); page <= lastPage; page++)
            {
                using var doc = System.Text.Json.JsonDocument.Parse(await Http.GetStringAsync($"{url}?limit={size}&page={page}"));
                if (doc.RootElement.TryGetProperty("items", out var items) && items.ValueKind == System.Text.Json.JsonValueKind.Array)
                    res.AddRange(items.EnumerateArray().Select(e => e.Clone()));
            }
            return res;
        }
        catch (Exception ex) { Logger.Info($"Play-by-play {leagueId}/{eventId}: {ex.GetType().Name}"); return null; }
    }

    /// <summary>Just the newest plays of a live match (about fifty), oldest first; null when unreachable.</summary>
    public async Task<List<System.Text.Json.JsonElement>?> LatestPlaysAsync(string leagueId, string eventId)
    {
        if (!eventId.All(char.IsDigit) || eventId.Length == 0) return null;
        string url = $"https://sports.core.api.espn.com/v2/sports/soccer/leagues/{Uri.EscapeDataString(leagueId)}/events/{eventId}/competitions/{eventId}/plays";
        try
        {
            const int size = 50;
            int count;
            using (var head = System.Text.Json.JsonDocument.Parse(await Http.GetStringAsync(url + "?limit=1")))
                count = head.RootElement.TryGetProperty("count", out var c) && c.TryGetInt32(out int n) ? n : 0;
            if (count == 0) return null;
            int last = (count + size - 1) / size;
            var res = new List<System.Text.Json.JsonElement>();
            for (int page = count % size is > 0 and < 12 ? Math.Max(1, last - 1) : last; page <= last; page++)
            {
                using var doc = System.Text.Json.JsonDocument.Parse(await Http.GetStringAsync($"{url}?limit={size}&page={page}"));
                if (doc.RootElement.TryGetProperty("items", out var items) && items.ValueKind == System.Text.Json.JsonValueKind.Array)
                    res.AddRange(items.EnumerateArray().Select(e => e.Clone()));
            }
            return res;
        }
        catch (Exception ex) { Logger.Info($"Latest plays {leagueId}/{eventId}: {ex.GetType().Name}"); return null; }
    }

    /// <summary>The raw match summary (form, headlines, stats), or null.</summary>
    public async Task<string?> SummaryJsonAsync(string leagueId, string eventId)
    {
        if (!eventId.All(char.IsDigit) || eventId.Length == 0) return null;
        try { return await Http.GetStringAsync($"apis/site/v2/sports/soccer/{Uri.EscapeDataString(leagueId)}/summary?event={eventId}"); }
        catch (Exception ex) { Logger.Info($"Summary {leagueId}/{eventId}: {ex.GetType().Name}"); return null; }
    }

    /// <summary>Full-time stats of one match (possession, shots, corners, fouls); empty when unavailable.</summary>
    public async Task<List<MatchStat>> StatsAsync(string leagueId, string eventId)
    {
        if (!eventId.All(char.IsDigit) || eventId.Length == 0) return new List<MatchStat>();
        try
        {
            string json = await Http.GetStringAsync($"apis/site/v2/sports/soccer/{Uri.EscapeDataString(leagueId)}/summary?event={eventId}");
            return Football.ParseStats(json);
        }
        catch (Exception ex) { Logger.Error($"Stats {leagueId}/{eventId} failed", ex); return new List<MatchStat>(); }
    }

    private readonly Dictionary<string, (DateTime At, List<FootballMatch> Games)> _seasons = new();

    /// <summary>Every match of the season running now in a competition (played and to come), cached 20 minutes; null when unreachable.</summary>
    public async Task<List<FootballMatch>?> SeasonAsync(string leagueId)
    {
        lock (_seasons) if (_seasons.TryGetValue(leagueId, out var c) && (DateTime.UtcNow - c.At).TotalMinutes < 20) return c.Games;
        try
        {
            var start = LeagueRace.SeasonStart(DateTime.UtcNow);
            var games = new List<FootballMatch>();
            foreach (int year in LeagueRace.Years(DateTime.UtcNow))
            {
                string json = await Http.GetStringAsync($"apis/site/v2/sports/soccer/{Uri.EscapeDataString(leagueId)}/scoreboard?dates={year}&limit=1000");
                games.AddRange(Football.ParseScoreboard(json, leagueId).Where(m => m.StartUtc >= start && m.StartUtc < start.AddYears(1)));
            }
            // the year's answer stops where the feed's calendar does: the coming rounds can need next year's too
            if (!games.Any(g => g.State == "pre") && DateTime.UtcNow.Month >= 7)
            {
                string json = await Http.GetStringAsync($"apis/site/v2/sports/soccer/{Uri.EscapeDataString(leagueId)}/scoreboard?dates={start.Year + 1}&limit=1000");
                games.AddRange(Football.ParseScoreboard(json, leagueId).Where(m => m.StartUtc < start.AddYears(1)));
            }
            games = games.GroupBy(g => g.Id).Select(g => g.First()).OrderBy(g => g.StartUtc).ToList();
            lock (_seasons) _seasons[leagueId] = (DateTime.UtcNow, games);
            return games;
        }
        catch (Exception ex) { Logger.Info($"Season {leagueId}: {ex.GetType().Name}"); return null; }
    }

    /// <summary>The cached league table (no network), or null: for things that mustn't wait, like a goal card.</summary>
    public List<TableRow>? CachedTable(string leagueId) { lock (_tables) return _tables.TryGetValue(leagueId, out var t) ? t.Rows : null; }

    /// <summary>League table (cached 30 min); null while unavailable.</summary>
    public async Task<List<TableRow>?> TableAsync(string leagueId)
    {
        lock (_tables) if (_tables.TryGetValue(leagueId, out var t) && (DateTime.UtcNow - t.At).TotalMinutes < 30) return t.Rows;
        try
        {
            string json = await Http.GetStringAsync($"apis/v2/sports/soccer/{Uri.EscapeDataString(leagueId)}/standings");
            var rows = Football.ParseStandings(json);
            lock (_tables) _tables[leagueId] = (DateTime.UtcNow, rows);
            return rows;
        }
        catch (Exception ex) { Logger.Error($"Standings {leagueId} failed", ex); return null; }
    }

    public void Dispose() { _disposed = true; _timer?.Dispose(); }
}

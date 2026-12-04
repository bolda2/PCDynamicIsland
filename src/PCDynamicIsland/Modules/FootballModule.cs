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
/// Live football from ESPN's public scoreboard feed (no account, no key). Only the selected leagues are requested: every 20 s while a match
/// of those leagues is live or kicks off within 15 minutes, every 10 minutes otherwise. Standings are fetched on demand and cached 30 min.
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
        _byLeague = new Dictionary<string, IReadOnlyList<FootballMatch>>(); Loaded = false;
        if (key.Length == 0) return;
        _timer = new Timer(_ => _ = PollAsync(), null, TimeSpan.FromSeconds(4), Timeout.InfiniteTimeSpan);
    }

    /// <summary>Refresh now (e.g. when the scoreboard card is opened).</summary>
    public void Poke() { if (_timer != null) _ = PollAsync(); }

    private async Task PollAsync()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        bool hot = false;
        try
        {
            var leagues = _ctx.Settings.FootballLeagues.ToArray();
            var result = new Dictionary<string, IReadOnlyList<FootballMatch>>();
            var changes = new List<MatchChange>();
            var pre = new List<FootballMatch>();
            int window = Math.Clamp(_ctx.Settings.FootballPrematchMinutes, 1, 120);
            string err = "";
            foreach (var id in leagues)
            {
                try
                {
                    string json = await Http.GetStringAsync($"apis/site/v2/sports/soccer/{Uri.EscapeDataString(id)}/scoreboard");
                    var list = Football.ParseScoreboard(json, id);
                    result[id] = list;
                    lock (_last)
                        foreach (var m in list)
                        {
                            _last.TryGetValue(m.Id, out var old);
                            changes.AddRange(Football.Diff(old, m));
                            _last[m.Id] = m;
                        }
                    var now = DateTime.UtcNow;
                    // poll every 30 s from a little before the pre-match window, so the countdown fires on time
                    if (list.Any(m => m.Live || (m.State == "pre" && (m.StartUtc - now).TotalMinutes < window + 15))) hot = true;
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
                catch (Exception ex) { err = "Couldn't reach the scores service"; Logger.Error($"Football {id} failed", ex); }
            }
            _byLeague = result; Loaded = true; LastError = result.Count == 0 ? err : "";
            _ctx.Bus.Publish(new FootballUpdated(result, LastError));
            foreach (var c in changes) _ctx.Bus.Publish(new FootballAlert(c));
            foreach (var m in pre)
            {
                var xi = await LineupAsync(m.LeagueId, m.Id);
                _ctx.Bus.Publish(new FootballPrematch(m, xi?.Home, xi?.Away));
            }
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
            if (!_disposed) _timer?.Change(hot ? TimeSpan.FromSeconds(20) : TimeSpan.FromMinutes(10), Timeout.InfiniteTimeSpan);
        }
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

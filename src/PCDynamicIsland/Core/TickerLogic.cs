using System;
using System.Collections.Generic;
using System.Linq;

namespace PCDynamicIsland.Core;

/// <summary>One match on the edge ticker.</summary>
public sealed record TickerItem(string Id, string Home, string Away, string HomeTag, string AwayTag, int HomeScore, int AwayScore, string Status, bool Live, bool Mine, bool HasScore,
    string HomeId = "", string AwayId = "", uint HomeArgb = 0xFF808080, uint AwayArgb = 0xFF808080);

/// <summary>What the edge ticker shows: the live matches (yours first, as in the island), and with "always" also today's kick-offs to come and
/// what finished in the last hours. Nothing at all when no match is on and it isn't asked to always show. Pure.</summary>
public static class TickerLogic
{
    public const int MaxItems = 8;

    public static List<TickerItem> Build(IReadOnlyList<FootballMatch> all, IReadOnlyList<string> leagueOrder, string myTeams, bool always, DateTime nowUtc, TimeSpan sincePoll)
    {
        var list = LiveTicker.Lineup(all, leagueOrder, myTeams);
        if (list.Count == 0 && !always) return new List<TickerItem>();
        if (always)
        {
            var today = nowUtc.ToLocalTime().Date;
            list.AddRange(all.Where(m => m.State == "pre" && m.StartUtc > nowUtc && m.StartUtc.ToLocalTime().Date == today).OrderBy(m => m.StartUtc));
            list.AddRange(all.Where(m => m.Finished && (nowUtc - m.StartUtc).TotalHours < 5).OrderByDescending(m => m.StartUtc));
        }
        return list.Take(MaxItems).Select(m => new TickerItem(m.Id, m.Home, m.Away, m.HomeTag, m.AwayTag, m.HomeScore, m.AwayScore,
            m.Live ? LiveTicker.Clock(m, sincePoll) : m.Finished ? "FT" : Formatters.Time(m.StartUtc.ToLocalTime()), m.Live, Football.IsFollowed(m, myTeams), m.State != "pre", m.HomeId, m.AwayId, m.HomeArgb, m.AwayArgb)).ToList();
    }

    /// <summary>The names, or the three-letter tags when the names would not fit on the line.</summary>
    public static (string Home, string Away) Names(TickerItem t, int maxChars) =>
        t.Home.Length + t.Away.Length + 8 <= maxChars ? (t.Home, t.Away) : (t.HomeTag.Length > 0 ? t.HomeTag : t.Home, t.AwayTag.Length > 0 ? t.AwayTag : t.Away);

    /// <summary>The page after <paramref name="current"/>, wrapping round; 0 when there are none.</summary>
    public static int Next(int current, int count) => count <= 0 ? 0 : (current + 1) % count;
}

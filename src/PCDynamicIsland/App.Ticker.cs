using System;
using System.Linq;
using PCDynamicIsland.Core;
using PCDynamicIsland.Views;

namespace PCDynamicIsland;

public partial class App
{
    private TickerWindow? _ticker;

    /// <summary>The edge ticker (a setting): up while a match is on (or always, if asked), down in a fullscreen app, while a game is played, and
    /// when the island is hidden. Follows every poll of the scores.</summary>
    private void UpdateTicker()
    {
        try
        {
            bool on = _s.TickerEnabled && _s.FootballEnabled && !_studio && !_userHidden && !_gameLite && _fs?.IsFullscreen != true;
            if (!on) { _ticker?.HideTicker(); return; }
            var items = TickerLogic.Build(AllMatches().ToList(), _s.FootballLeagues, _s.FootballTeams, _s.TickerAlways, DateTime.UtcNow, DateTime.UtcNow - _fbPolledAt);
            if (items.Count == 0) { _ticker?.HideTicker(); return; }
            if (_ticker == null)
            {
                _ticker = new TickerWindow();
                _ticker.MatchClicked += _ => _mgr.Show(BuildCard(IslandKind.Football), true);
            }
            _ticker.PageEvery = TimeSpan.FromSeconds(Math.Clamp(_s.TickerSeconds, 2, 20));
            _ticker.Configure(!_s.TickerTop, _s.TickerHalf, IslandPlacement.Horizontal(_s.EffectivePosition), _island.ScreenWorkPx());
            _ticker.SetItems(items);
        }
        catch (Exception ex) { Logger.Error("Ticker update failed", ex); }
    }

    /// <summary>Preview (<c>--widget ticker-edge</c>): the strip with made-up matches, a goal after a few seconds.</summary>
    private void DemoTicker()
    {
        _studio = true;
        _island.SetShown(true);
        var items = new System.Collections.Generic.List<TickerItem>
        {
            new("1", "Al Ahly", "Zamalek", "AHL", "ZAM", 1, 0, "67'", true, true, true, "", "", 0xFFD32F2F, 0xFFF5F5F5),
            new("2", "Liverpool", "Real Madrid", "LIV", "RMA", 2, 2, "HT", true, false, true, "364", "86", 0xFFC8102E, 0xFFFFFFFF),
            new("3", "Barcelona", "Atletico Madrid", "BAR", "ATM", 0, 0, "21:00", false, false, false, "83", "1068", 0xFFA50044, 0xFFCB3524),
        };
        _ticker ??= new TickerWindow();
        _ticker.PageEvery = TimeSpan.FromSeconds(2.5);
        _ticker.Configure(!_s.TickerTop, _s.TickerHalf, IslandPlacement.Horizontal(_s.EffectivePosition), _island.ScreenWorkPx());
        _ticker.SetItems(items);
        After(6, () => _ticker?.Flash("2", "GOAL"));
    }
}

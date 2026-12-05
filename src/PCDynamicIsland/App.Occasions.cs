using System;
using System.Linq;
using System.Windows.Media;
using PCDynamicIsland.Core;

namespace PCDynamicIsland;

/// <summary>Occasions: once a day the first card that opens carries the season's moment; big days also get a short greeting card.</summary>
public sealed partial class App
{
    private bool _occasionWired;

    private void CheckOccasion()
    {
        if (!_occasionWired)
        {
            _occasionWired = true;
            _island.OccasionPlayed += o => { _s.OccasionShown = Occasions.DayKey(o, DateTime.Now); _s.Commit(); };
        }
        if (!_s.Occasions || _studio) { _island.PendingOccasion = Occasion.None; return; }
        var now = DateTime.Now;
        bool ucl = AllMatches().Any(m => m.Live && m.LeagueId.StartsWith("uefa.champions", StringComparison.Ordinal));
        var o = Occasions.For(now, ucl);
        if (o == Occasion.None) return;
        string key = Occasions.DayKey(o, now);
        if (_s.OccasionShown == key || _island.PendingOccasion == o) return;
        _island.PendingOccasion = o;
        if (Occasions.Greeting(o) is { } g)
        {
            uint c = Occasions.Argb(o);
            _mgr.Submit(new IslandRequest(IslandKind.Notification, 2, "occasion:" + key, 7, g.Title, g.Subtitle, Glyph: o == Occasion.NewYear ? "\uE734" : "\uE708",
                Tint: Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c), Motion: "pop"));
        }
    }

    /// <summary>Tray / terminal "occasion" (or "occasion-ramadan"...): plays a moment now, for trying them out.</summary>
    private void DemoOccasion(string cmd)
    {
        var o = cmd.Length > 9 && Enum.TryParse<Occasion>(cmd[9..], true, out var parsed) ? parsed : Occasions.For(DateTime.Now, true);
        if (o == Occasion.None) o = Occasion.Winter;
        _island.PendingOccasion = o;
        var g = Occasions.Greeting(o);
        _mgr.Show(new IslandRequest(IslandKind.Notification, 2, "occasion:demo:" + o + DateTime.Now.Ticks, 6, g?.Title ?? (o == Occasion.ChampionsNight ? "Champions League night" : o.ToString()), g?.Subtitle ?? "Today's moment", Glyph: "\uE708"), false);
    }
}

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

    /// <summary>Rain, a storm or dust: the island takes the weather's live look while it lasts, and says when it starts, is coming or stops.</summary>
    private void OnSky(SkyChanged c)
    {
        _island.SetSky(_s.SkyWatch ? c.Now.State : Sky.Clear);
        if (!_s.SkyWatch || WeatherWatch.Alert(c.Before, c.Now) is not { } a) return;
        bool big = a.Key is "storm" or "dust";
        var fx = c.Now.State switch { Sky.Storm => FxKind.Storm, Sky.Rain => FxKind.Rain, Sky.Dust => FxKind.Fog, _ => c.Now.RainInMinutes != null ? FxKind.Rain : FxKind.Cloud };
        uint col = c.Now.State == Sky.Dust ? 0xFFE0A860u : 0xFF5AC8FAu;
        _mgr.Submit(new IslandRequest(IslandKind.Weather, big ? 3 : 2, "sky:" + a.Key + ":" + DateTime.Now.ToString("yyyyMMddHH", System.Globalization.CultureInfo.InvariantCulture), big ? 12 : 8,
            a.Title, a.Subtitle, Glyph: "☁", EmojiGlyph: true, IconKey: c.Now.State switch { Sky.Storm => "wx:storm", Sky.Dust => "wx:fog", Sky.Rain => "wx:rain", _ => c.Now.RainInMinutes != null ? "wx:rain" : "wx:cloud" },
            Fx: new FxSpec(fx), Tint: Color.FromRgb((byte)(col >> 16), (byte)(col >> 8), (byte)col)));
    }

    /// <summary>Terminal "sky-rain" / "sky-storm" / "sky-dust" / "sky-clear": shows a look now, for trying it.</summary>
    private void DemoSky(string cmd)
    {
        var s = Enum.TryParse<Sky>(cmd.Length > 4 ? cmd[4..] : "", true, out var parsed) ? parsed : Sky.Rain;
        var before = new SkyNow(Sky.Clear, 0, null, 20, 10, 0, "Demo", DateTime.UtcNow);
        OnSky(new SkyChanged(before, before with { State = s, Dust = s == Sky.Dust ? 640 : 20, Gusts = s == Sky.Dust ? 55 : 10, RainNow = s is Sky.Rain or Sky.Storm ? 1.2 : 0 }));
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

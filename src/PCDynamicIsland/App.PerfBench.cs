using System;
using System.Diagnostics;
using PCDynamicIsland.Core;

namespace PCDynamicIsland;

/// <summary>
/// Benchmarks for the island's own cost, run on a copy with its own data folder (<c>--widget perf-idle | perf-music | perf-game</c>): the island
/// left on the screen as it sits all day, with nothing real read. perf-music plays a made-up song with a moving spectrum (the common case:
/// the visualizer and the veins run for as long as music plays); perf-game does the same and then enters the game's light mode.
/// </summary>
public sealed partial class App
{
    /// <summary>Preview (<c>--widget weather-hot | weather-cold | weather-rain | weather-mild</c>): the weather card with made-up readings.</summary>
    private void DemoWeather(string what)
    {
        _studio = true;
        _island.SetShown(true);
        var (t, feels, hum, code, cond, tonight, max) = what switch
        {
            "weather-cold" => (9.0, 5.0, 71, 3, "Overcast", 6.0, 13.0),
            "weather-rain" => (17.0, 15.0, 88, 61, "Light rain", 12.0, 19.0),
            "weather-mild" => (24.0, 24.0, 45, 0, "Clear", 14.0, 27.0),
            _ => (36.0, 41.0, 58, 0, "Clear", 24.0, 38.0),
        };
        var snap = new WeatherSnapshot(t, cond, code >= 61 ? "\uD83C\uDF27" : "\u2600", "Cairo", DateTime.UtcNow, true, code, feels, hum, 12, tonight, max);
        var sky = what == "weather-rain" ? new SkyNow(Sky.Rain, 0, 25, null, null, code, "Cairo", DateTime.UtcNow) : null;
        var advice = WeatherAdvice.For(snap, sky, false, _s.WeatherTipArabic);
        After(0.5, () => _mgr.Show(WidgetCards.Weather(snap, "", false, true, advice), false));
    }

    private void DemoPerf(string what)
    {
        _studio = true;                                          // nothing real (media, network chip) overwrites the made-up song
        _island.SetShown(true);
        _island.SetPrivacy(false, false, "", "");
        _mgr.Show(null, false);
        if (what != "perf-idle")
        {
            var art = ReelArt();
            var clock = Stopwatch.StartNew();
            _island.BandsProvider = n => CalmBands(clock.Elapsed.TotalSeconds, n);
            _island.PeakProvider = () => CalmBands(clock.Elapsed.TotalSeconds, 4)[0];
            MediaInfo Song() => new() { HasSession = true, IsPlaying = true, Title = "Neon Nights", Artist = "Studio Session", Status = "Playing",
                Duration = TimeSpan.FromSeconds(214), BasePosition = TimeSpan.FromSeconds(31), SnapshotUtc = DateTime.UtcNow, Art = art, CanPlayPause = true, Key = "perf" };
            _island.UpdateMedia(Song(), force: true);
        }
        if (what == "perf-game") SetGameLite(true);
        if (what == "perf-player") After(0.8, () => _mgr.Show(null, true));                  // the music card open: its corners and edges
        Logger.Info("Benchmark scene: " + what);
    }
}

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

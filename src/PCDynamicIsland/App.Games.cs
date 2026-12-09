using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using PCDynamicIsland.Core;
using PCDynamicIsland.Modules;
using PCDynamicIsland.Views;

namespace PCDynamicIsland;

/// <summary>The game wheel, and the list of installed games (which also tells the mouse guard what a game is).</summary>
public sealed partial class App
{
    private List<InstalledGame> _library = new();
    private DateTime _libraryAt = DateTime.MinValue;
    private Task? _scan;
    private GameWheelWindow? _wheelWin;
    private static string PlayedPath => Path.Combine(Logger.Dir, "played.json");

    private IReadOnlyList<InstalledGame> Library => _library;

    private void InitGames()
    {
        _island.GameWheelHotkey += OpenGameWheel;
        _island.GameClicked += StartGameFromIsland;
        _island.AllGamesClicked += OpenGameWheel;
        After(6, () => _ = ScanGamesAsync());
    }

    /// <summary>The first six (the ones you started last come first) with their pictures, for the row in the island.</summary>
    private async void ShowGamesInIsland()
    {
        try
        {
            var tiles = new List<GameTile>();
            foreach (var g in GameLibrary.Order(_library, Played()).Take(6))
            {
                var cover = g.Art.Length > 0 ? await Task.Run(() => GameScanner.Cover(g.Art, 96)) : null;
                tiles.Add(new GameTile(g.Name, cover ?? GameScanner.Icon(g.Exe, 64), cover != null));
            }
            _island.SetGames(tiles);
        }
        catch (Exception ex) { Logger.Info("Games in the island: " + ex.GetType().Name); }
    }

    private void StartGame(InstalledGame g)
    {
        // a trial run (like PCDI_DATA_DIR, set only by test scripts) never really starts a game
        if (Environment.GetEnvironmentVariable("PCDI_NO_LAUNCH") == "1") { Logger.Info($"Would start {g.Name}"); return; }
        Logger.Info($"Starting {g.Name}");
        Launch(g.Launch, g.Arguments);
        var played = Played();
        played[g.Name] = DateTime.UtcNow;
        WriteText(PlayedPath, JsonSerializer.Serialize(played));
        ShowGamesInIsland();
    }

    private void StartGameFromIsland(string name)
    {
        if (_library.FirstOrDefault(g => g.Name == name) is not { } game) return;
        StartGame(game);
        _mgr.Show(new IslandRequest(IslandKind.Launcher, 2, "game:start:" + name, 5, "بفتح " + name, "ثواني…", Glyph: "\uE7FC", Rtl: true,
            Tint: System.Windows.Media.Color.FromRgb(0xF2, 0xCE, 0x6B)), false);
    }

    private Task ScanGamesAsync()
    {
        if (_scan is { IsCompleted: false }) return _scan;
        return _scan = Run();
        async Task Run()
        {
            var found = await Task.Run(GameScanner.Scan);
            _library = found;
            _libraryAt = DateTime.UtcNow;
            _frontPid = 0;                      // ask again whether the window in front is a game
            Logger.Info($"Games found: {found.Count}");
            ShowGamesInIsland();
        }
    }

    private static Dictionary<string, DateTime> Played()
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, DateTime>>(ReadText(PlayedPath) ?? "{}") ?? new(); }
        catch (JsonException) { return new(); }
    }

    private async void OpenGameWheel()
    {
        if (_wheelWin != null) { _wheelWin.Close(); return; }
        if (_libraryAt == DateTime.MinValue) await ScanGamesAsync();
        else if (DateTime.UtcNow - _libraryAt > TimeSpan.FromMinutes(10)) _ = ScanGamesAsync();     // freshen for next time
        if (_wheelWin != null) return;
        try
        {
            var played = Played();
            var window = new GameWheelWindow(GameLibrary.Order(_library, played), played);
            window.Picked += StartGame;
            window.Closed += (s, _) => { if (ReferenceEquals(s, _wheelWin)) _wheelWin = null; };
            _wheelWin = window;
            window.Open();
        }
        catch (Exception ex) { Logger.Error("Game wheel failed", ex); _wheelWin = null; }
    }

    /// <summary><c>--widget wheel-demo</c>: the wheel with made-up games (nothing starts).</summary>
    private void DemoWheel()
    {
        _wheelWin?.Close();
        var names = new[] { "VALORANT", "EA SPORTS FC 27", "Counter-Strike 2", "Rocket League", "Red Dead Redemption 2", "Elden Ring", "Minecraft", "Fortnite", "Cyberpunk 2077", "Apex Legends", "PUBG", "GTA V" };
        var window = new GameWheelWindow(names.Select(n => new InstalledGame(n, "Demo", "", "", "", "", "")).ToList());
        window.Closed += (s, _) => { if (ReferenceEquals(s, _wheelWin)) _wheelWin = null; };
        _wheelWin = window;
        window.Open();
    }
}

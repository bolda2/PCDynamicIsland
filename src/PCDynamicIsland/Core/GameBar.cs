using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace PCDynamicIsland.Core;

/// <summary>What the in-game bar shows each second. Null = not measured (that part is left out, never a made-up number).</summary>
public sealed record GameBarStats(int? Fps, double? CpuLoad, double? GpuLoad, double? CpuTemp, double? GpuTemp, double? Ping,
    IReadOnlyList<string> Speakers, DateTime Local);

/// <summary>A short message that slides into the bar for a few seconds (a goal, the mouse running low, a part running hot).</summary>
public sealed record GameBarFlash(string Glyph, string Text, uint Argb, double Seconds = 6);

/// <summary>Where the bar sits on the game's screen.</summary>
public enum GameBarCorner { TopLeft, TopCenter, TopRight, BottomLeft, BottomRight }

/// <summary>The in-game bar: when it shows, its colours and texts, and the frame rate from present timestamps. Pure logic.</summary>
public static class GameBarLogic
{
    public static readonly string[] CornerNames = { "Top left", "Top centre", "Top right", "Bottom left", "Bottom right" };

    /// <summary>Fullscreen apps that are not games: no bar over a film, a browser, slides or the desktop.</summary>
    private static readonly HashSet<string> NotGames = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "brave", "firefox", "opera", "opera_gx", "vivaldi", "arc", "explorer", "applicationframehost", "searchhost",
        "startmenuexperiencehost", "shellexperiencehost", "lockapp", "powerpnt", "acrord32", "acrobat", "sumatrapdf", "photos", "microsoft.photos",
        "snippingtool", "screenclippinghost", "mstsc", "vmconnect", "obs64", "teams", "ms-teams", "zoom", "discord", "spotify", "whatsapp",
        "telegram", "code", "devenv", "windowsterminal", "wt", "cmd", "powershell", "pcdynamicisland", "steamwebhelper", "epicgameslauncher",
        "vlc", "iptvsmarterspro", "netflix", "primevideo", "disneyplus", "potplayer", "potplayermini64", "mpc-hc64", "mpc-be64", "kmplayer",
        "wmplayer", "video.ui", "microsoft.media.player", "mpv", "stremio", "plex", "kodi",
        // launchers, tools and shells that go fullscreen-sized but aren't games
        "claude", "chatgpt", "shellhost", "riotclientservices", "riot client", "riotclientux", "riotclientuxrender", "malwarebytes", "mbamtray",
        "steam", "battle.net", "eadesktop", "eaapp", "origin", "ubisoftconnect", "upc", "galaxyclient", "rockstarlauncher", "xboxpcapp",
        "gamebar", "gamebarftserver", "nvidia app", "nvcontainer", "radeonsoftware", "amdrsserv", "msedgewebview2", "textinputhost",
        "lockapp", "logonui", "screensaver", "lghub", "lghub_agent", "discordptb", "discordcanary", "obs32", "streamlabs obs", "pcdynamicisland",
    };

    /// <summary>
    /// The bar shows over the game in front: a known game that fills the screen (borderless or exclusive), or any other app whose own
    /// window fills its screen without a title bar and isn't a browser, player, launcher or tool. A game left running in the background
    /// doesn't put the bar over whatever is in front.
    /// </summary>
    public static bool ShouldShow(bool enabled, bool frontFillsScreen, bool exclusiveFullscreen, string foregroundProcess)
    {
        if (!enabled) return false;
        string p = AppThemes.Normalize(foregroundProcess);
        if (p.Length == 0 || NotGames.Contains(p)) return false;
        if (Awareness.IsGame(p)) return frontFillsScreen || exclusiveFullscreen;
        return frontFillsScreen;
    }

    /// <summary>The card after a game whose exclusive fullscreen kept the bar from showing (Windows lets nothing draw over it).</summary>
    public static (string Title, string Subtitle) ExclusiveTip(string game) =>
        ($"The in-game bar couldn't show over {game}",
         "It runs in exclusive Fullscreen, where Windows lets nothing on top. Set its display mode to Windowed Fullscreen (Borderless) and the bar shows.");

    // calm by default: numbers in soft white, colour only when something needs a look (low fps, heat, lag)
    public const uint Value = 0xEBFFFFFF, Good = 0xFF6EE7B7, Warn = 0xFFFFC94A, Bad = 0xFFFF6B7A, Speak = 0xFFA5B4FC, Label = 0x6BFFFFFF;

    /// <summary>Soft white from 60 fps, amber from 30, red below.</summary>
    public static uint FpsColor(int fps) => fps >= 60 ? Value : fps >= 30 ? Warn : Bad;

    /// <summary>Amber from 80° (GPU 78°), red from 90° (GPU 85°).</summary>
    public static uint TempColor(double t, bool gpu) => t >= (gpu ? 85 : 90) ? Bad : t >= (gpu ? 78 : 80) ? Warn : Value;

    public static uint LoadColor(double pct) => Value;

    /// <summary>The ping dot: green while it's fine, amber from 60 ms, red from 120 ms.</summary>
    public static uint PingColor(double ms) => ms < 60 ? Good : ms < 120 ? Warn : Bad;

    /// <summary>"Omar", "Omar, Ali", "Omar, Ali +2" (Discord names, the first part only when long).</summary>
    public static string SpeakersText(IReadOnlyList<string> names)
    {
        var n = names.Where(x => !string.IsNullOrWhiteSpace(x)).Select(Short).ToList();
        if (n.Count == 0) return "";
        return n.Count <= 2 ? string.Join(", ", n) : $"{n[0]}, {n[1]} +{n.Count - 2}";
    }

    private static string Short(string name)
    {
        name = name.Trim();
        return name.Length <= 12 ? name : name[..11] + "…";
    }

    public static string Pct(double v) => Math.Round(v).ToString(CultureInfo.InvariantCulture) + "%";
    public static string Deg(double v) => Math.Round(v).ToString(CultureInfo.InvariantCulture) + "°";

    /// <summary>
    /// Frames per second from one process's present timestamps (any clock, <paramref name="freq"/> ticks per second): the presents in the
    /// last second before the newest one, so late delivery of the trace doesn't make the number jump. Null when the newest is older than
    /// two seconds before <paramref name="now"/> (the game stopped drawing, or isn't the one in front).
    /// </summary>
    public static int? FpsFrom(IReadOnlyList<long> stamps, long now, long freq)
    {
        if (stamps.Count == 0 || freq <= 0) return null;
        long newest = stamps[^1];
        if (now - newest > freq * 2) return null;
        long from = newest - freq;
        int n = 0;
        for (int i = stamps.Count - 1; i >= 0 && stamps[i] > from; i--) n++;
        return n;
    }

    /// <summary>The process whose frames count: the one in front when it draws, else the busiest one (a launcher window in front of the
    /// game's own process).</summary>
    public static int? PickProcess(IReadOnlyDictionary<int, int> fpsByPid, int foregroundPid)
    {
        if (fpsByPid.TryGetValue(foregroundPid, out int f) && f > 0) return foregroundPid;
        int best = -1, bestFps = 0;
        foreach (var (pid, fps) in fpsByPid) if (fps > bestFps) { best = pid; bestFps = fps; }
        return best >= 0 ? best : null;
    }

    /// <summary>The bar's top-left corner (pixels) on a monitor for a bar of the given size.</summary>
    public static (int X, int Y) Place(GameBarCorner corner, int monLeft, int monTop, int monRight, int monBottom, int w, int h, int margin)
    {
        int x = corner switch
        {
            GameBarCorner.TopLeft or GameBarCorner.BottomLeft => monLeft + margin,
            GameBarCorner.TopCenter => monLeft + (monRight - monLeft - w) / 2,
            _ => monRight - margin - w,
        };
        int y = corner is GameBarCorner.BottomLeft or GameBarCorner.BottomRight ? monBottom - margin - h : monTop + margin;
        return (x, y);
    }

    /// <summary>The flash for a football moment while you play: "GOAL · LIV 2–1 CHE · Salah 67'".</summary>
    public static GameBarFlash? Football(MatchChange c)
    {
        var m = c.Match;
        string score = $"{m.HomeTag} {m.HomeScore}–{m.AwayScore} {m.AwayTag}";
        string who = c.Goal is { Scorer.Length: > 0 } g ? $" · {Lineup.ShortName(g.Scorer)} {g.Minute}" : "";
        uint team = c.Goal?.ForHome == false ? m.AwayArgb : m.HomeArgb;
        return c.Kind switch
        {
            "goal" => new GameBarFlash("⚽", $"GOAL · {score}{who}", team | 0xFF000000, 7),
            "var" => new GameBarFlash("📺", $"Goal disallowed · {score}", 0xFFAF52DE, 6),
            "red" => new GameBarFlash("🟥", $"Red card · {score}" + (c.Card is { Player.Length: > 0 } rc ? $" · {Lineup.ShortName(rc.Player)} {rc.Minute}" : ""), Bad, 6),
            "fulltime" => new GameBarFlash("🏁", $"Full time · {score}", 0xFFFFFFFF, 6),
            "kickoff" => new GameBarFlash("⏱", $"Kick-off · {m.HomeTag} v {m.AwayTag}", 0xFFFFFFFF, 4),
            _ => null,
        };
    }
}

/// <summary>CPU busy share between two GetSystemTimes samples, for the bar.</summary>
public sealed class CpuMeter
{
    private CpuTimes? _prev;
    public double? Sample(CpuTimes now)
    {
        var p = _prev; _prev = now;
        return p == null ? null : SystemStatsCalculator.CpuPercent(p, now);
    }
}

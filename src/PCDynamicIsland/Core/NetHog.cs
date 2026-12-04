using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace PCDynamicIsland.Core;

public enum HogKind { App, WindowsUpdate, HomeNetwork, Internet }

/// <summary>Why the ping jumped: an app on this PC (that may be paused), Windows Update, another device at home, or the internet / server.</summary>
public sealed record HogVerdict(HogKind Kind, string Process, string Name, double BytesPerSec, bool CanPause, string WhyNot, IReadOnlyList<int> Pids,
    double? Ping = null, double? Usual = null, double? Router = null);

/// <summary>
/// Notices a ping spike during a game: the current ping is at least twice the usual one (and 40 ms more, and over 60 ms) twice in a row.
/// "Usual" is the median of the recent normal samples, so a spike never becomes the new normal. Pure logic.
/// </summary>
public sealed class PingSpikeDetector
{
    private readonly List<double> _normal = new();
    private int _high;
    public double? Usual => _normal.Count >= 3 ? Median(_normal) : null;

    public bool Add(double? ping)
    {
        if (ping is not { } p) return false;
        var usual = Usual;
        bool high = usual is { } u && p >= Math.Max(u * 2, u + 40) && p >= 60;
        if (!high) { _normal.Add(p); if (_normal.Count > 24) _normal.RemoveAt(0); _high = 0; return false; }
        return ++_high == 2;          // fires once per spike, on its second sample
    }

    public void Reset() { _normal.Clear(); _high = 0; }

    private static double Median(List<double> v) { var s = v.OrderBy(x => x).ToList(); return s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2; }
}

/// <summary>Who is using the connection, from per-process I/O rates, Windows Update's service processes and the network card's total. Pure logic.</summary>
public static class NetHog
{
    /// <summary>Apps that download in the background and are safe to freeze for a while (they carry on afterwards).</summary>
    private static readonly Dictionary<string, string> Pausable = new(StringComparer.OrdinalIgnoreCase)
    {
        ["steam"] = "Steam", ["epicgameslauncher"] = "Epic Games", ["eadesktop"] = "EA app", ["battle.net"] = "Battle.net", ["upc"] = "Ubisoft Connect",
        ["galaxyclient"] = "GOG Galaxy", ["riotclientservices"] = "Riot Client", ["qbittorrent"] = "qBittorrent", ["utorrent"] = "uTorrent",
        ["bittorrent"] = "BitTorrent", ["idman"] = "IDM", ["onedrive"] = "OneDrive", ["dropbox"] = "Dropbox", ["googledrivefs"] = "Google Drive",
        ["megasync"] = "MEGA", ["xboxpcapp"] = "Xbox app", ["gamingservices"] = "Xbox downloads", ["fdm"] = "Free Download Manager",
    };

    /// <summary>Apps that use the internet but aren't frozen (you may be listening / watching / talking in them).</summary>
    private static readonly Dictionary<string, string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["chrome"] = "Chrome", ["msedge"] = "Edge", ["brave"] = "Brave", ["opera"] = "Opera", ["firefox"] = "Firefox", ["discord"] = "Discord",
        ["spotify"] = "Spotify", ["whatsapp"] = "WhatsApp", ["telegram"] = "Telegram", ["teams"] = "Teams", ["ms-teams"] = "Teams", ["obs64"] = "OBS",
    };

    /// <summary>Busy with the disk, not the network: never blamed.</summary>
    private static readonly HashSet<string> DiskOnly = new(StringComparer.OrdinalIgnoreCase)
    {
        "system", "registry", "memcompression", "idle", "searchindexer", "searchprotocolhost", "searchfilterhost", "dwm", "audiodg", "csrss",
        "pcdynamicisland", "tiworker", "trustedinstaller", "compattelrunner", "mrt", "msmpeng", "mpdefendercoreservice", "nissrv", "sysmain",
    };

    /// <summary>Process name from Windows' data-usage attribution: an exe path ("\device\...\steam.exe") or a package family name.</summary>
    public static string ProcessFromAttribution(string id, string name)
    {
        if (id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return System.IO.Path.GetFileNameWithoutExtension(id.Replace('\\', '/').Split('/').Last());
        if (name.Length > 0) return name;
        int u = id.IndexOf('_'); string pkg = u > 0 ? id[..u] : id;
        return pkg.Split('.').Last();
    }

    /// <summary>Only apps known to use the internet (the disk-activity fallback must not blame an app that just writes files).</summary>
    public static bool KnownNetworkApp(string process) => Pausable.ContainsKey(process) || Known.ContainsKey(process);

    public static string Friendly(string process) =>
        Pausable.TryGetValue(process, out var n) || Known.TryGetValue(process, out n) ? n
        : string.Equals(process, "svchost", StringComparison.OrdinalIgnoreCase) ? "A Windows service" : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(process);

    /// <summary>The launcher the game itself needs is never frozen (Steam for a Steam game, Riot Client for VALORANT...).</summary>
    public static bool NeededByGame(string process, string gameProcess, string gamePath)
    {
        string p = process.ToLowerInvariant(), g = gameProcess.ToLowerInvariant(), path = gamePath.ToLowerInvariant();
        return p switch
        {
            "steam" => path.Contains("steamapps"),
            "epicgameslauncher" => path.Contains("epic games"),
            "eadesktop" => path.Contains("ea games") || g.StartsWith("fc2") || g.StartsWith("eafc"),
            "riotclientservices" => g.Contains("valorant") || g.Contains("league"),
            "upc" => path.Contains("ubisoft"),
            "battle.net" => path.Contains("battle.net") || path.Contains("blizzard"),
            "xboxpcapp" or "gamingservices" => path.Contains("windowsapps") || path.Contains("xboxgames"),
            _ => false,
        };
    }

    /// <summary>
    /// The verdict. <paramref name="rates"/>: bytes/s of I/O per process (pid, name). <paramref name="nicBytesPerSec"/>: everything the
    /// network card moved. With real traffic on this PC the busiest internet-ish process (Windows Update's services counted together) is
    /// blamed; without, the router's answer time tells "your home network" from "the internet / the game server".
    /// </summary>
    public static HogVerdict Decide(IEnumerable<(int Pid, string Name, double Rate)> rates, ISet<int> windowsUpdatePids, string gameProcess, string gamePath,
        double nicBytesPerSec, double? routerPingMs, double? ping, double? usual)
    {
        const double Busy = 600_000;          // ~0.6 MB/s: a real download
        var list = rates.Where(r => r.Rate > 0 && !DiskOnly.Contains(r.Name) && !string.Equals(r.Name, gameProcess, StringComparison.OrdinalIgnoreCase)).ToList();
        if (nicBytesPerSec >= Busy)
        {
            // Windows Update's services, or (from Windows' own data usage, which has no process ids) Windows' service host
            bool IsWu((int Pid, string Name, double Rate) r) => windowsUpdatePids.Contains(r.Pid) || string.Equals(r.Name, "svchost", StringComparison.OrdinalIgnoreCase);
            double wu = list.Where(IsWu).Sum(r => r.Rate);
            var apps = list.Where(r => !IsWu(r))
                .GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                .Select(g => (Name: g.Key, Rate: g.Sum(x => x.Rate), Pids: g.Select(x => x.Pid).ToList()))
                .OrderByDescending(a => Pausable.ContainsKey(a.Name) || Known.ContainsKey(a.Name) ? a.Rate * 3 : a.Rate)   // prefer apps known to download
                .ToList();
            var top = apps.FirstOrDefault();
            if (wu >= Busy / 2 && (top.Name == null || wu >= top.Rate))
                return new HogVerdict(HogKind.WindowsUpdate, "windowsupdate", "Windows Update", nicBytesPerSec, false,
                    "Windows Update can only be paused from its settings page", windowsUpdatePids.ToList(), ping, usual, routerPingMs);
            if (top.Name != null && top.Rate >= Busy / 2)
            {
                bool pausable = Pausable.ContainsKey(top.Name), needed = NeededByGame(top.Name, gameProcess, gamePath);
                string why = needed ? "the game needs it running" : pausable ? "" : "you may be using it";
                return new HogVerdict(HogKind.App, top.Name, Friendly(top.Name), nicBytesPerSec, pausable && !needed, why, top.Pids, ping, usual, routerPingMs);
            }
        }
        bool homeSlow = routerPingMs is null or >= 30;
        return new HogVerdict(homeSlow ? HogKind.HomeNetwork : HogKind.Internet, "", homeSlow ? "Your home network" : "The internet", nicBytesPerSec, false, "",
            Array.Empty<int>(), ping, usual, routerPingMs);
    }

    public static string Speed(double bytesPerSec) =>
        bytesPerSec >= 1_000_000 ? $"{bytesPerSec / 1_000_000:0.0} MB/s" : $"{Math.Max(1, bytesPerSec / 1000):0} KB/s";

    /// <summary>Title and line of the card for a verdict.</summary>
    public static (string Title, string Sub) Describe(HogVerdict v)
    {
        string ping = v.Ping is { } p ? v.Usual is { } u ? $"Ping {Math.Round(p)} ms (usually {Math.Round(u)})" : $"Ping {Math.Round(p)} ms" : "Your ping jumped";
        return v.Kind switch
        {
            HogKind.App => ($"{v.Name} is downloading · {Speed(v.BytesPerSec)}", $"{ping} - that's why"),
            HogKind.WindowsUpdate => ($"Windows Update is downloading · {Speed(v.BytesPerSec)}", $"{ping} - that's why"),
            HogKind.HomeNetwork => ($"{ping} - not from this PC",
                v.Router is { } r ? $"Nothing here is downloading, but your router answers slowly ({Math.Round(r)} ms): another device at home is probably busy"
                                  : "Nothing here is downloading, but your router doesn't answer: Wi-Fi or another device at home"),
            _ => ($"{ping} - from the internet or the game server", v.Router is { } r2 ? $"This PC and your router are fine (router {Math.Round(r2)} ms)" : "Nothing on this PC is using the connection"),
        };
    }

    /// <summary>A new alert for the same cause waits a few minutes; a different cause may alert right away.</summary>
    public static bool ShouldAlert(HogVerdict v, string? lastKey, DateTime lastAt, DateTime nowUtc) =>
        Key(v) != lastKey || (nowUtc - lastAt).TotalMinutes >= 4;

    public static string Key(HogVerdict v) => v.Kind + ":" + v.Process;
}

/// <summary>
/// Turns Windows' per-app data usage (cumulative totals, written in batches every ~15 s) into "who is pulling right now": each poll
/// adds the growth per app, and the recent rate is the growth over the last <see cref="Window"/>. Pure logic.
/// </summary>
public sealed class UsageRateTracker
{
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(45);
    private readonly Dictionary<string, double> _total = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(DateTime At, string App, double Bytes)> _growth = new();
    private bool _primed;

    /// <summary>One poll: each app's total since a fixed start. The first poll only sets the baseline.</summary>
    public void Add(IEnumerable<(string App, double Bytes)> totals, DateTime nowUtc)
    {
        var now = totals.GroupBy(t => t.App, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Sum(x => x.Bytes), StringComparer.OrdinalIgnoreCase);
        if (_primed)
            foreach (var (app, bytes) in now)
            {
                double before = _total.TryGetValue(app, out var b) ? b : 0;
                if (bytes > before) _growth.Add((nowUtc, app, bytes - before));
            }
        foreach (var (app, bytes) in now) _total[app] = Math.Max(bytes, _total.TryGetValue(app, out var b) ? b : 0);
        _primed = true;
        _growth.RemoveAll(g => nowUtc - g.At > Window);
    }

    /// <summary>Bytes per second of each app over the last <see cref="Window"/>.</summary>
    public List<(string App, double Rate)> Rates(DateTime nowUtc) =>
        _growth.Where(g => nowUtc - g.At <= Window).GroupBy(g => g.App, StringComparer.OrdinalIgnoreCase)
            .Select(g => (g.Key, g.Sum(x => x.Bytes) / Window.TotalSeconds)).OrderByDescending(x => x.Item2).ToList();
}


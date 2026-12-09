using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PCDynamicIsland.Core;

/// <summary>An installed game. <paramref name="Launch"/> is what is started (a store link or a program), <paramref name="Folder"/> where
/// it lives, <paramref name="Art"/> a cover picture file ("" = use the program's icon, <paramref name="Exe"/>).</summary>
public sealed record InstalledGame(string Name, string Store, string Launch, string Arguments, string Folder, string Exe, string Art);

/// <summary>Reads what the game stores write down about installed games. Pure.</summary>
public static class GameLibrary
{
    private static readonly Regex VdfPath = new(@"""path""\s+""((?:[^""\\]|\\.)*)""", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex VdfValue = new(@"^\s*""(?<k>[^""]+)""\s+""(?<v>(?:[^""\\]|\\.)*)""\s*$", RegexOptions.Multiline | RegexOptions.Compiled);

    /// <summary>The library folders listed in Steam's libraryfolders.vdf.</summary>
    public static List<string> SteamLibraries(string vdf) =>
        VdfPath.Matches(vdf).Select(m => m.Groups[1].Value.Replace(@"\\", @"\")).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The id, name and folder name of one appmanifest file, or null for what isn't a game (tools, runtimes) or isn't installed.</summary>
    public static (string Id, string Name, string Dir)? SteamManifest(string acf)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in VdfValue.Matches(acf.Replace("\r", "")))
            values.TryAdd(m.Groups["k"].Value, m.Groups["v"].Value.Replace(@"\\", @"\").Replace("\\\"", "\""));
        if (!values.TryGetValue("appid", out var id) || !values.TryGetValue("name", out var name) || !values.TryGetValue("installdir", out var dir)) return null;
        if (values.TryGetValue("StateFlags", out var flags) && int.TryParse(flags, out var f) && (f & 4) == 0) return null;   // not fully installed
        return IsTool(id, name) || name.Length == 0 || dir.Length == 0 ? null : (id, name, dir);
    }

    private static bool IsTool(string id, string name) =>
        id is "228980" or "1070560" or "1391110" or "1493710" or "1628350" or "431960" or "250820"        // redistributables, runtimes, Wallpaper Engine, SteamVR
        || name.Contains("Redistributable", StringComparison.OrdinalIgnoreCase) || name.Contains("Proton", StringComparison.Ordinal)
        || name.Contains("Steam Linux Runtime", StringComparison.OrdinalIgnoreCase) || name.Contains("Dedicated Server", StringComparison.OrdinalIgnoreCase);

    /// <summary>One Epic Games Launcher manifest (*.item), or null for add-ons and tools.</summary>
    public static InstalledGame? EpicManifest(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            string Get(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            string app = Get("AppName"), name = Get("DisplayName"), folder = Get("InstallLocation"), exe = Get("LaunchExecutable");
            if (app.Length == 0 || name.Length == 0 || folder.Length == 0) return null;
            if (Get("MainGameAppName") is { Length: > 0 } main && main != app) return null;                 // an add-on of another game
            if (r.TryGetProperty("AppCategories", out var cats) && cats.ValueKind == JsonValueKind.Array && cats.GetArrayLength() > 0
                && !cats.EnumerateArray().Any(c => c.GetString() == "games")) return null;
            string ns = Get("CatalogNamespace"), item = Get("CatalogItemId");
            string id = ns.Length > 0 && item.Length > 0 ? $"{ns}%3A{item}%3A{app}" : app;
            return new InstalledGame(name, "Epic", $"com.epicgames.launcher://apps/{id}?action=launch&silent=true", "", folder,
                exe.Length > 0 ? Join(folder, exe) : "", "");
        }
        catch (JsonException) { return null; }
    }

    /// <summary>The install folder written in a Riot product_settings.yaml.</summary>
    public static string RiotFolder(string yaml)
    {
        var m = Regex.Match(yaml, @"^product_install_full_path:\s*""?([^""\r\n]+)""?\s*$", RegexOptions.Multiline);
        return m.Success ? m.Groups[1].Value.Trim().Replace('/', '\\') : "";
    }

    public static string RiotName(string product) => product switch
    {
        "valorant" => "VALORANT", "league_of_legends" => "League of Legends", "bacon" => "Legends of Runeterra", "lion" => "2XKO", _ => "",
    };

    private static string Join(string folder, string file) => folder.TrimEnd('\\', '/') + "\\" + file.Replace('/', '\\').TrimStart('\\');

    /// <summary>The program lives inside an installed game's folder.</summary>
    public static bool Owns(IReadOnlyList<InstalledGame> games, string exe)
    {
        string path = exe.Replace('/', '\\');
        return games.Any(g => g.Folder.TrimEnd('\\', '/').Length > 3 && path.StartsWith(g.Folder.Replace('/', '\\').TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The ones you started from the wheel last come first, then by name; the same game from two places shows once.</summary>
    public static List<InstalledGame> Order(IEnumerable<InstalledGame> games, IReadOnlyDictionary<string, DateTime> played) =>
        games.GroupBy(g => g.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
            .OrderByDescending(g => played.TryGetValue(g.Name, out var at) ? at : DateTime.MinValue)
            .ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
}

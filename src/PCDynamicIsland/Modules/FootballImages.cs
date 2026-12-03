using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>
/// Downloads and caches the pictures of the match cards: scorer photos (Wikipedia, else ESPN shirt picture) and team crests.
/// Memory cache per session plus a disk cache (%LOCALAPPDATA%\PCDynamicIsland\img, 30 days). Images are decoded small and frozen,
/// so they can be handed to the UI thread. Failures just return null (the card keeps its initials / colour block).
/// </summary>
public static class FootballImages
{
    private static readonly HttpClient Http = CreateClient();
    private static readonly ConcurrentDictionary<string, Task<BitmapSource?>> Mem = new();
    private static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCDynamicIsland", "img");

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("PCDynamicIsland/0.4 (Windows desktop widget)");
        return c;
    }

    /// <summary>Scorer picture: Wikipedia photo, else the ESPN shirt with their number.</summary>
    public static Task<BitmapSource?> PlayerAsync(GoalInfo g, FootballMatch m) =>
        g.Scorer.Length == 0 ? Task.FromResult<BitmapSource?>(null) : Mem.GetOrAdd("p:" + g.Scorer + ":" + g.AthleteId, _ => LoadPlayer(g, m));

    public static Task<BitmapSource?> LogoAsync(string teamId)
    {
        string url = FootballMatch.LogoUrl(teamId);
        return url.Length == 0 ? Task.FromResult<BitmapSource?>(null) : Mem.GetOrAdd("l:" + teamId, _ => Fetch(url, 64));
    }

    /// <summary>Any trusted picture (Discord avatars, crests, photos), cached like the others.</summary>
    public static Task<BitmapSource?> ImageAsync(string url, int decodeWidth) =>
        url.Length == 0 ? Task.FromResult<BitmapSource?>(null) : Mem.GetOrAdd("u:" + url, _ => Fetch(url, decodeWidth));

    private static async Task<BitmapSource?> LoadPlayer(GoalInfo g, FootballMatch m)
    {
        try
        {
            string json = await Http.GetStringAsync(PhotoLookup.WikiSearchUrl(g.Scorer)).ConfigureAwait(false);
            if (PhotoLookup.ParseWikiThumb(json, g.Scorer) is { } thumb && await Fetch(thumb, 160).ConfigureAwait(false) is { } photo) return photo;
        }
        catch (Exception ex) { Logger.Info("Player photo lookup failed: " + ex.GetType().Name); }
        string jersey = PhotoLookup.JerseyUrl(m.LeagueId, m.Id, g.AthleteId);
        return jersey.Length > 0 ? await Fetch(jersey, 128).ConfigureAwait(false) : null;
    }

    private static async Task<BitmapSource?> Fetch(string url, int decodeWidth)
    {
        if (!PhotoLookup.IsTrustedImage(url)) return null;
        try
        {
            string file = Path.Combine(Dir, Hash(url) + ".img");
            byte[]? bytes = null;
            if (File.Exists(file) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(file)).TotalDays < 30) bytes = await File.ReadAllBytesAsync(file).ConfigureAwait(false);
            if (bytes == null)
            {
                using var resp = await Http.GetAsync(url).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) return null;
                if (resp.Content.Headers.ContentLength is > 4_000_000) return null;
                bytes = await resp.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                if (bytes.Length > 4_000_000) return null;
                Directory.CreateDirectory(Dir);
                await File.WriteAllBytesAsync(file, bytes).ConfigureAwait(false);
            }
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = decodeWidth;
            bmp.StreamSource = new MemoryStream(bytes);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch (Exception ex) { Logger.Info("Image fetch failed: " + ex.GetType().Name); return null; }
    }

    private static string Hash(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)))[..24];
}

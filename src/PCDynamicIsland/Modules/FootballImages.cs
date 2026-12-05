using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>
/// Downloads and caches the pictures of the match cards: scorer photos (Wikipedia, cropped around the face with Windows' own face
/// detector; else the ESPN shirt picture) and team crests (trimmed of their empty margins so every crest fills its badge the same way).
/// Memory cache per session plus a disk cache (%LOCALAPPDATA%\PCDynamicIsland\img, 30 days). Images are decoded sharp enough for a
/// 2.5x screen and frozen, so they can be handed to the UI thread. Failures just return null (the card keeps its initials / colours).
/// </summary>
public static class FootballImages
{
    private const int CrestPx = 192, PhotoPx = 256;
    private static readonly HttpClient Http = CreateClient();
    private static readonly ConcurrentDictionary<string, Task<BitmapSource?>> Mem = new();
    private static readonly ConditionalWeakTable<ImageSource, object> DarkCrests = new();
    private static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCDynamicIsland", "img");

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("PCDynamicIsland/1.8 (+https://github.com/bolda2/PCDynamicIsland)");
        return c;
    }

    /// <summary>True for a crest with a lot of dark ink (navy, black): it needs a light badge to show on the black island.</summary>
    public static bool IsDarkCrest(ImageSource img) => DarkCrests.TryGetValue(img, out _);

    /// <summary>Scorer picture, square and centred on the face: Wikipedia photo, else the ESPN shirt with their number.</summary>
    public static Task<BitmapSource?> PlayerAsync(GoalInfo g, FootballMatch m) =>
        g.Scorer.Length == 0 ? Task.FromResult<BitmapSource?>(null) : Mem.GetOrAdd("p2:" + g.Scorer + ":" + g.AthleteId, _ => LoadPlayer(g, m));

    public static Task<BitmapSource?> LogoAsync(string teamId)
    {
        string url = FootballMatch.LogoUrl(teamId);
        return url.Length == 0 ? Task.FromResult<BitmapSource?>(null) : Mem.GetOrAdd("l2:" + teamId, _ => LoadCrest(url));
    }

    /// <summary>Any trusted picture (Discord avatars, crests, photos), cached like the others.</summary>
    public static Task<BitmapSource?> ImageAsync(string url, int decodeWidth) =>
        url.Length == 0 ? Task.FromResult<BitmapSource?>(null) : Mem.GetOrAdd("u:" + url, _ => Fetch(url, decodeWidth));

    private static async Task<BitmapSource?> LoadPlayer(GoalInfo g, FootballMatch m)
    {
        try
        {
            string json = await WikiSearch(g.Scorer).ConfigureAwait(false);
            if (PhotoLookup.ParseWikiThumb(json, g.Scorer) is { } thumb && await Bytes(thumb).ConfigureAwait(false) is { } raw
                && await FaceCrop(raw).ConfigureAwait(false) is { } photo) return photo;
        }
        catch (Exception ex) { Logger.Info("Player photo lookup failed: " + ex.GetType().Name); }
        string jersey = PhotoLookup.JerseyUrl(m.LeagueId, m.Id, g.AthleteId);
        return jersey.Length > 0 ? await Fetch(jersey, 160).ConfigureAwait(false) : null;
    }

    /// <summary>The Wikipedia search answer for a player, kept on disk for 30 days (Wikipedia limits how often an app may ask).</summary>
    private static async Task<string> WikiSearch(string player)
    {
        string url = PhotoLookup.WikiSearchUrl(player);
        string file = Path.Combine(Dir, Hash(url) + ".json");
        try
        {
            if (File.Exists(file) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(file)).TotalDays < 30) return await File.ReadAllTextAsync(file).ConfigureAwait(false);
        }
        catch (IOException) { }
        string json = await Http.GetStringAsync(url).ConfigureAwait(false);
        try { Directory.CreateDirectory(Dir); await File.WriteAllTextAsync(file, json).ConfigureAwait(false); } catch (IOException) { }
        return json;
    }

    /// <summary>Finds the face (Windows.Media.FaceAnalysis, on this PC, nothing uploaded) and cuts a square around it.</summary>
    internal static async Task<BitmapSource?> FaceCrop(byte[] bytes)
    {
        var full = Decode(bytes, 0);
        if (full == null || full.PixelWidth < 8 || full.PixelHeight < 8) return null;
        (double, double, double, double)? face = null;
        try { face = await FindFace(bytes).ConfigureAwait(false); }
        catch (Exception ex) { Logger.Info("Face detection unavailable: " + ex.GetType().Name); }
        var (x, y, s) = ImageCrop.FaceSquare(full.PixelWidth, full.PixelHeight, face);
        if (s <= 0) return null;
        BitmapSource cut = new CroppedBitmap(full, new Int32Rect(x, y, s, s));
        if (s > PhotoPx) cut = new TransformedBitmap(cut, new ScaleTransform(PhotoPx / (double)s, PhotoPx / (double)s));
        var done = new WriteableBitmap(new FormatConvertedBitmap(cut, PixelFormats.Pbgra32, null, 0));
        done.Freeze();
        return done;
    }

    /// <summary>The biggest face in the picture, in its pixel coordinates; null when there is none.</summary>
    private static async Task<(double, double, double, double)?> FindFace(byte[] bytes)
    {
        if (!Windows.Media.FaceAnalysis.FaceDetector.IsSupported) return null;
        using var ras = new Windows.Storage.Streams.InMemoryRandomAccessStream();
        using (var w = new Windows.Storage.Streams.DataWriter(ras.GetOutputStreamAt(0)))
        {
            w.WriteBytes(bytes);
            await w.StoreAsync();
            await w.FlushAsync();
            w.DetachStream();
        }
        var dec = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(ras);
        // decoders only hand out colour formats; the detector wants grey
        using var colour = await dec.GetSoftwareBitmapAsync(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied);
        using var sb = Windows.Graphics.Imaging.SoftwareBitmap.Convert(colour, Windows.Graphics.Imaging.BitmapPixelFormat.Gray8);
        var det = await Windows.Media.FaceAnalysis.FaceDetector.CreateAsync();
        var faces = await det.DetectFacesAsync(sb);
        var best = faces.OrderByDescending(f => f.FaceBox.Width * f.FaceBox.Height).FirstOrDefault();
        if (best == null) return null;
        var b = best.FaceBox;
        return (b.X, b.Y, b.Width, b.Height);
    }

    /// <summary>A crest: decoded sharp, its transparent margins trimmed, centred on a square canvas.</summary>
    private static async Task<BitmapSource?> LoadCrest(string url)
    {
        if (await Bytes(url).ConfigureAwait(false) is not { } raw) return null;
        try
        {
            var src = Decode(raw, 0);
            if (src == null) return null;
            if (src.PixelWidth > 512) src = new TransformedBitmap(src, new ScaleTransform(512.0 / src.PixelWidth, 512.0 / src.PixelWidth));
            var px = new FormatConvertedBitmap(src, PixelFormats.Pbgra32, null, 0);
            int w = px.PixelWidth, h = px.PixelHeight, stride = w * 4;
            var buf = new byte[stride * h];
            px.CopyPixels(buf, stride, 0);
            var box = ImageCrop.OpaqueBounds(buf, w, h, stride) ?? (0, 0, w, h);
            double dark = ImageCrop.DarkShare(buf, w, h, stride);
            // the trimmed crest, scaled to fit a square canvas with a hair of margin (antialiased edges stay whole); plain pixel work,
            // so it is safe on this background thread
            double k = CrestPx * 0.96 / Math.Max(box.W, box.H);
            BitmapSource fit = new CroppedBitmap(px, new Int32Rect(box.X, box.Y, box.W, box.H));
            fit = new FormatConvertedBitmap(new TransformedBitmap(fit, new ScaleTransform(k, k)), PixelFormats.Pbgra32, null, 0);
            int fw = Math.Min(CrestPx, fit.PixelWidth), fh = Math.Min(CrestPx, fit.PixelHeight);
            var part = new byte[fit.PixelWidth * 4 * fit.PixelHeight];
            fit.CopyPixels(part, fit.PixelWidth * 4, 0);
            var canvas = new byte[CrestPx * 4 * CrestPx];
            int ox = (CrestPx - fw) / 2, oy = (CrestPx - fh) / 2;
            for (int row = 0; row < fh; row++)
                Buffer.BlockCopy(part, row * fit.PixelWidth * 4, canvas, ((oy + row) * CrestPx + ox) * 4, fw * 4);
            var rtb = BitmapSource.Create(CrestPx, CrestPx, 96, 96, PixelFormats.Pbgra32, null, canvas, CrestPx * 4);
            rtb.Freeze();
            if (dark > 0.3) DarkCrests.AddOrUpdate(rtb, true);
            return rtb;
        }
        catch (Exception ex) { Logger.Info("Crest decode failed: " + ex.GetType().Name); return null; }
    }

    private static async Task<BitmapSource?> Fetch(string url, int decodeWidth)
    {
        var bytes = await Bytes(url).ConfigureAwait(false);
        if (bytes == null) return null;
        try { return Decode(bytes, decodeWidth); }
        catch (Exception ex) { Logger.Info("Image decode failed: " + ex.GetType().Name); return null; }
    }

    /// <summary>The file, from the disk cache or the web (trusted hosts only, at most 4 MB).</summary>
    private static async Task<byte[]?> Bytes(string url)
    {
        if (!PhotoLookup.IsTrustedImage(url)) return null;
        try
        {
            string file = Path.Combine(Dir, Hash(url) + ".img");
            if (File.Exists(file) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(file)).TotalDays < 30) return await File.ReadAllBytesAsync(file).ConfigureAwait(false);
            using var resp = await Http.GetAsync(url).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            if (resp.Content.Headers.ContentLength is > 4_000_000) return null;
            var bytes = await resp.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
            if (bytes.Length > 4_000_000) return null;
            Directory.CreateDirectory(Dir);
            await File.WriteAllBytesAsync(file, bytes).ConfigureAwait(false);
            return bytes;
        }
        catch (Exception ex) { Logger.Info("Image fetch failed: " + ex.GetType().Name); return null; }
    }

    private static BitmapSource? Decode(byte[] bytes, int decodeWidth)
    {
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        // EXIF rotation is left alone so the picture matches what the face detector saw
        bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        if (decodeWidth > 0) bmp.DecodePixelWidth = decodeWidth;
        bmp.StreamSource = new MemoryStream(bytes);
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }

    private static string Hash(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)))[..24];
}

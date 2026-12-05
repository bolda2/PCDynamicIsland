using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PCDynamicIsland.Core;

/// <summary>Semantic version: major.minor.patch with optional pre-release tag ("1.2.0-beta.1"). A leading "v" and build metadata are ignored.</summary>
public readonly record struct SemVer(int Major, int Minor, int Patch, string Pre) : IComparable<SemVer>
{
    private static readonly Regex Rx = new(@"^\s*v?(\d+)(?:\.(\d+))?(?:\.(\d+))?(?:\.\d+)?(?:-([0-9A-Za-z.\-]+))?(?:\+[0-9A-Za-z.\-]+)?\s*$", RegexOptions.Compiled);

    public static bool TryParse(string? text, out SemVer v)
    {
        v = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var m = Rx.Match(text);
        if (!m.Success) return false;
        static int N(Group g) => g.Success ? int.Parse(g.Value, CultureInfo.InvariantCulture) : 0;
        try { v = new SemVer(N(m.Groups[1]), N(m.Groups[2]), N(m.Groups[3]), m.Groups[4].Success ? m.Groups[4].Value : ""); }
        catch (OverflowException) { return false; }
        return true;
    }

    public bool IsPrerelease => Pre.Length > 0;

    public int CompareTo(SemVer o)
    {
        int c = Major.CompareTo(o.Major); if (c != 0) return c;
        c = Minor.CompareTo(o.Minor); if (c != 0) return c;
        c = Patch.CompareTo(o.Patch); if (c != 0) return c;
        if (Pre.Length == 0 && o.Pre.Length == 0) return 0;
        if (Pre.Length == 0) return 1;           // 1.0.0 > 1.0.0-beta
        if (o.Pre.Length == 0) return -1;
        var a = Pre.Split('.'); var b = o.Pre.Split('.');
        for (int i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            bool an = int.TryParse(a[i], out int ai), bn = int.TryParse(b[i], out int bi);
            int r = an && bn ? ai.CompareTo(bi) : an ? -1 : bn ? 1 : string.CompareOrdinal(a[i], b[i]);
            if (r != 0) return r;
        }
        return a.Length.CompareTo(b.Length);
    }

    public override string ToString() => $"{Major}.{Minor}.{Patch}{(Pre.Length > 0 ? "-" + Pre : "")}";
}

/// <summary>ZipApiUrl: the asset's API address, used (with a token) to download from a private repository.</summary>
public sealed record ReleaseInfo(string Tag, SemVer Version, string Notes, string PageUrl, string ZipUrl, string ZipName, string Sha256, string Sha256Url, bool Prerelease, string ZipApiUrl = "",
    IReadOnlyList<UpdatePack>? Packs = null, long ZipSize = 0);

/// <summary>
/// A small update package: only the app's own files (about 1 MB), for an install whose bundled .NET runtime has the fingerprint
/// <paramref name="Base"/>. Laid over the installed folder it gives the full new version without downloading the 70 MB runtime again.
/// </summary>
public sealed record UpdatePack(string Name, string Url, string ApiUrl, string Sha256, string Sha256Url, string Base, long Size);

/// <summary>GitHub Releases parsing + download safety rules. Pure; the network call lives in UpdateModule.</summary>
public static class UpdateLogic
{
    private static readonly string[] TrustedHosts = { "github.com", "api.github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com", "github-releases.githubusercontent.com" };
    private static readonly Regex RepoRx = new(@"^[A-Za-z0-9][A-Za-z0-9\-_.]{0,99}/[A-Za-z0-9\-_.]{1,100}$", RegexOptions.Compiled);
    private static readonly Regex Sha256Rx = new(@"\b[0-9a-fA-F]{64}\b", RegexOptions.Compiled);

    public static bool IsValidRepo(string? repo) => repo != null && RepoRx.IsMatch(repo.Trim()) && !repo.Contains("..");

    public static string LatestUrl(string repo, bool includePrereleases) =>
        includePrereleases ? $"https://api.github.com/repos/{repo.Trim()}/releases?per_page=10" : $"https://api.github.com/repos/{repo.Trim()}/releases/latest";

    /// <summary>Downloads are only accepted over HTTPS from GitHub's own hosts.</summary>
    public static bool IsTrustedUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps
        && TrustedHosts.Any(h => u.Host.Equals(h, StringComparison.OrdinalIgnoreCase) || u.Host.EndsWith("." + h, StringComparison.OrdinalIgnoreCase));

    /// <summary>First 64-hex-digit token of a ".sha256" file ("hash  filename" or just the hash), lower-cased; null when absent.</summary>
    public static string? ParseSha256(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var m = Sha256Rx.Match(text);
        return m.Success ? m.Value.ToLowerInvariant() : null;
    }

    /// <summary>Accepts one release object or an array (newest first). Drafts are skipped; pre-releases only when asked.</summary>
    public static ReleaseInfo? ParseLatest(string json, bool includePrereleases)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var items = root.ValueKind == JsonValueKind.Array ? root.EnumerateArray().ToList() : new List<JsonElement> { root };
            ReleaseInfo? best = null;
            foreach (var r in items)
            {
                if (r.ValueKind != JsonValueKind.Object) continue;
                if (Bool(r, "draft")) continue;
                bool pre = Bool(r, "prerelease");
                if (pre && !includePrereleases) continue;
                string tag = Str(r, "tag_name");
                if (!SemVer.TryParse(tag, out var ver)) continue;
                if (best != null && ver.CompareTo(best.Version) <= 0) continue;
                var info = Build(r, tag, ver, pre);
                if (info != null) best = info;
            }
            return best;
        }
        catch (JsonException) { return null; }
    }

    private static ReleaseInfo? Build(JsonElement r, string tag, SemVer ver, bool pre)
    {
        if (!r.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;
        var list = assets.EnumerateArray().Where(a => a.ValueKind == JsonValueKind.Object).ToList();
        var all = list.Where(a => Str(a, "name").EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && IsTrustedUrl(Str(a, "browser_download_url"))).ToList();
        // small app-only packages ("...-update-...-b<fingerprint>.zip") are listed apart; the full ZIP is never one of them
        var packs = new List<UpdatePack>();
        foreach (var a in all)
        {
            var pm = PackRx.Match(Str(a, "name"));
            if (!pm.Success) continue;
            string pn = Str(a, "name");
            string psha = Str(a, "digest") is var pd && pd.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? ParseSha256(pd[7..]) ?? "" : "";
            string pshaUrl = list.Where(x => Str(x, "name").Equals(pn + ".sha256", StringComparison.OrdinalIgnoreCase) && IsTrustedUrl(Str(x, "browser_download_url")))
                .Select(x => Str(x, "browser_download_url")).FirstOrDefault() ?? "";
            string papi = Str(a, "url");
            packs.Add(new UpdatePack(pn, Str(a, "browser_download_url"), IsTrustedUrl(papi) ? papi : "", psha, pshaUrl, pm.Groups[1].Value.ToLowerInvariant(), Long(a, "size")));
        }
        var zips = all.Where(a => !PackRx.IsMatch(Str(a, "name"))).ToList();
        static bool IsSource(JsonElement a) => Str(a, "name").Contains("source", StringComparison.OrdinalIgnoreCase);
        int zi = zips.FindIndex(a => Str(a, "name").Contains("win-x64", StringComparison.OrdinalIgnoreCase) && !IsSource(a));
        if (zi < 0) zi = zips.FindIndex(a => !IsSource(a));
        if (zi < 0) return null;
        var zip = zips[zi];
        string zipName = Str(zip, "name");
        string sha = "";
        string digest = Str(zip, "digest");                       // "sha256:<hex>" (GitHub adds this to newer assets)
        if (digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) sha = ParseSha256(digest[7..]) ?? "";
        string shaUrl = list.Where(a => Str(a, "name").Equals(zipName + ".sha256", StringComparison.OrdinalIgnoreCase) && IsTrustedUrl(Str(a, "browser_download_url")))
                            .Select(a => Str(a, "browser_download_url")).FirstOrDefault() ?? "";
        string notes = Str(r, "body");
        if (notes.Length > 1500) notes = notes[..1500];
        string api = Str(zip, "url");
        return new ReleaseInfo(tag, ver, notes, Str(r, "html_url"), Str(zip, "browser_download_url"), zipName, sha, shaUrl, pre, IsTrustedUrl(api) ? api : "", packs, Long(zip, "size"));
    }

    public static bool IsNewer(ReleaseInfo? r, string currentVersion) =>
        r != null && SemVer.TryParse(currentVersion, out var cur) && r.Version.CompareTo(cur) > 0;

    /// <summary>"Is a check due?" Never checks more often than once per hour, whatever the settings say.</summary>
    public static bool IsCheckDue(DateTime? lastCheckUtc, DateTime nowUtc, int intervalHours) =>
        lastCheckUtc == null || nowUtc - lastCheckUtc.Value >= TimeSpan.FromHours(Math.Max(1, intervalHours));

    /// <summary>Quote for a PowerShell single-quoted string ('' escapes a quote). Control characters are rejected by the caller.</summary>
    public static string PsQuote(string s) => "'" + s.Replace("'", "''") + "'";

    /// <summary>
    /// PowerShell script that waits for the running app to exit, unpacks the downloaded ZIP over the install folder and restarts the app.
    /// It is written next to the ZIP and started by the app after the user clicked "Install". Returns null for unsafe inputs.
    /// </summary>
    public static string? BuildUpdateScript(int pid, string zipPath, string installDir, string exeName, string logPath)
    {
        foreach (var p in new[] { zipPath, installDir, exeName, logPath })
            if (string.IsNullOrWhiteSpace(p) || p.Any(char.IsControl)) return null;
        if (exeName.Contains('\\') || exeName.Contains('/')) return null;
        var sb = new StringBuilder();
        sb.AppendLine("$ErrorActionPreference = 'Stop'");
        sb.AppendLine($"$zip = {PsQuote(zipPath)}; $dir = {PsQuote(installDir)}; $exe = {PsQuote(exeName)}; $log = {PsQuote(logPath)}");
        sb.AppendLine("try {");
        sb.AppendLine($"  try {{ Wait-Process -Id {pid} -Timeout 60 -ErrorAction SilentlyContinue }} catch {{ }}");
        sb.AppendLine("  $stage = Join-Path ([IO.Path]::GetTempPath()) ('pcdi-update-' + [Guid]::NewGuid().ToString('N'))");
        sb.AppendLine("  Expand-Archive -LiteralPath $zip -DestinationPath $stage -Force");
        sb.AppendLine("  $src = $stage; if (-not (Test-Path (Join-Path $src $exe))) { $sub = Get-ChildItem $stage -Directory | Where-Object { Test-Path (Join-Path $_.FullName $exe) } | Select-Object -First 1; if ($sub) { $src = $sub.FullName } }");
        sb.AppendLine("  if (-not (Test-Path (Join-Path $src $exe))) { throw 'The update package does not contain ' + $exe }");
        sb.AppendLine("  Copy-Item -Path (Join-Path $src '*') -Destination $dir -Recurse -Force");
        sb.AppendLine("  Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue");
        sb.AppendLine("  Remove-Item -LiteralPath $zip -Force -ErrorAction SilentlyContinue");
        sb.AppendLine("  Start-Process -FilePath (Join-Path $dir $exe)");
        sb.AppendLine("  Add-Content -LiteralPath $log -Value ((Get-Date -Format s) + ' update installed')");
        sb.AppendLine("} catch {");
        sb.AppendLine("  Add-Content -LiteralPath $log -Value ((Get-Date -Format s) + ' update FAILED: ' + $_.Exception.Message)");
        sb.AppendLine("  Start-Process -FilePath (Join-Path $dir $exe)");
        sb.AppendLine("}");
        return sb.ToString();
    }

    private static string Str(JsonElement e, string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    private static long Long(JsonElement e, string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long l) ? l : 0;

    private static readonly Regex PackRx = new(@"-update-.*-b([0-9a-fA-F]{10})\.zip$", RegexOptions.Compiled);

    /// <summary>The fingerprint of a bundled runtime: .NET and Windows Desktop versions and the Windows SDK projection's file versions,
    /// hashed (the release workflow computes the same from its build).</summary>
    public static string RuntimeFingerprint(string netCore, string desktop, string sdkNet, string winRt)
    {
        var bytes = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes($"{netCore}|{desktop}|{sdkNet}|{winRt}"));
        return Convert.ToHexString(bytes)[..10].ToLowerInvariant();
    }

    /// <summary>The small package that fits this install's runtime, or null (then the full ZIP).</summary>
    public static UpdatePack? PackFor(ReleaseInfo r, string? localFingerprint) =>
        string.IsNullOrEmpty(localFingerprint) ? null
            : r.Packs?.FirstOrDefault(p => p.Base == localFingerprint && IsTrustedUrl(p.Url) && (p.Sha256.Length > 0 || IsTrustedUrl(p.Sha256Url)));

    private static bool Bool(JsonElement e, string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;
}

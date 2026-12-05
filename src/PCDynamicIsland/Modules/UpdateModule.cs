using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>
/// Opt-in updater. Contacts api.github.com ONLY when <c>UpdateRepo</c> ("owner/repo") is configured. Checks for a newer GitHub release
/// (manual or, if enabled, on start and every N hours), and installs it only when ALL of these hold: the ZIP and its checksum are on
/// GitHub's HTTPS hosts, a SHA-256 is published for the ZIP and matches the download, the install folder is writable and not an MSIX
/// package. Otherwise it opens the release page instead. Installing = a PowerShell script waits for this process to exit, unpacks the ZIP
/// over the install folder and restarts the app. Never run against a real release yet.
/// </summary>
public sealed class UpdateModule : IIslandModule
{
    public string Name => "Updates";
    private static readonly HttpClient Http = CreateClient();
    /// <summary>Downloads: no overall time limit (stalls are caught per read), a 30 s connect limit, fresh connections every few minutes.</summary>
    private static readonly HttpClient Download = CreateClient(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(30), PooledConnectionLifetime = TimeSpan.FromMinutes(5) }, Timeout.InfiniteTimeSpan);
    private IslandContext _ctx = null!;
    private CancellationTokenSource? _cts = new();
    private int _busy;

    public ReleaseInfo? Latest { get; private set; }
    public string LastError { get; private set; } = "";
    /// <summary>Non-empty while a check / download is running.</summary>
    public string Busy { get; private set; } = "";
    public static string CurrentVersion { get; } = NormalizeVersion(Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0");

    private static HttpClient CreateClient(HttpMessageHandler? handler = null, TimeSpan? timeout = null)
    {
        var c = handler == null ? new HttpClient() : new HttpClient(handler);
        c.Timeout = timeout ?? TimeSpan.FromMinutes(2);
        c.DefaultRequestHeaders.UserAgent.ParseAdd("PCDynamicIsland-updater");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return c;
    }

    /// <summary>"0.2.0+abc123" -> "0.2.0".</summary>
    public static string NormalizeVersion(string v) { int i = v.IndexOf('+'); return (i >= 0 ? v[..i] : v).Trim(); }

    /// <summary>Why a self-update is impossible here (null = possible). <paramref name="writable"/> tests write access to the folder.</summary>
    public static string? SelfUpdateBlocker(string installDir, Func<string, bool> writable)
    {
        if (installDir.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase)) return "Installed as an MSIX package - update through the package or the release page";
        if (!writable(installDir)) return "The install folder is not writable - download the release manually";
        return null;
    }

    public void Start(IslandContext ctx)
    {
        _ctx = ctx;
        var s = ctx.Settings;
        if (s.UpdateCheckOnStart && UpdateLogic.IsValidRepo(s.UpdateRepo))
            _ = Task.Run(async () => { try { await Task.Delay(TimeSpan.FromSeconds(20), _cts!.Token); await CheckAsync(false); } catch (OperationCanceledException) { } });
        // automatic checks keep running: every 20 minutes the interval is re-evaluated (never more than once per hour, see IsCheckDue)
        _periodic = new Timer(_ =>
        {
            var st = _ctx.Settings;
            if (st.UpdateCheckOnStart && UpdateLogic.IsValidRepo(st.UpdateRepo) && UpdateLogic.IsCheckDue(st.UpdateLastCheckUtc, DateTime.UtcNow, st.UpdateCheckIntervalHours))
                _ = CheckAsync(false);
        }, null, TimeSpan.FromMinutes(20), TimeSpan.FromMinutes(20));
    }

    private Timer? _periodic;

    /// <summary>A GitHub request; the token (private repository) is only ever sent to api.github.com.</summary>
    private HttpRequestMessage Req(string url, bool binary = false)
    {
        var m = new HttpRequestMessage(HttpMethod.Get, url);
        string token = _ctx.Settings.UpdateToken.Trim();
        if (token.Length > 0 && Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase))
            m.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        if (binary) m.Headers.Accept.ParseAdd("application/octet-stream");
        return m;
    }

    public async Task CheckAsync(bool manual)
    {
        var s = _ctx.Settings;
        if (!UpdateLogic.IsValidRepo(s.UpdateRepo))
        {
            if (manual) _ctx.Bus.Publish(new UpdateStatusChanged(false, "", "", "", "Set a GitHub repository (owner/repo) in Settings > Updates first"));
            return;
        }
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            Busy = "Checking for updates\u2026"; _ctx.Bus.Publish(new UpdateProgress(Busy));
            using var lresp = await Http.SendAsync(Req(UpdateLogic.LatestUrl(s.UpdateRepo, s.UpdateIncludePrereleases)), _cts?.Token ?? default).ConfigureAwait(false);
            if (lresp.StatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.Unauthorized)
                throw new InvalidOperationException(s.UpdateToken.Length == 0 ? "private repository: add a GitHub token in Settings" : "no release yet, or the token cannot read the repository");
            lresp.EnsureSuccessStatusCode();
            string json = await lresp.Content.ReadAsStringAsync().ConfigureAwait(false);
            s.UpdateLastCheckUtc = DateTime.UtcNow; s.Commit();
            var rel = UpdateLogic.ParseLatest(json, s.UpdateIncludePrereleases);
            bool newer = UpdateLogic.IsNewer(rel, CurrentVersion);
            Latest = newer ? rel : null; LastError = "";
            if (newer && !manual && s.UpdateAutoInstall && Latest != null)
            {
                // said once per version (a slow download resumes over several checks)
                if (_announced != Latest.Tag) { _announced = Latest.Tag; _ctx.Bus.Publish(new NotificationPosted("Updating", $"Getting {Latest.Tag} - the island restarts by itself when it's ready", "update", 4)); }
                Interlocked.Exchange(ref _busy, 0);
                await Task.Delay(TimeSpan.FromSeconds(4)).ConfigureAwait(false);
                await InstallAsync().ConfigureAwait(false);
                return;
            }
            if (newer || manual) _ctx.Bus.Publish(new UpdateStatusChanged(newer, rel?.Tag ?? "", rel?.Notes ?? "", rel?.PageUrl ?? "", ""));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LastError = ex is HttpRequestException ? "Could not reach GitHub" : ex is InvalidOperationException ? "Updates: " + ex.Message : "Update check failed";
            Logger.Info($"Update check failed: {ex.GetType().Name}: {ex.Message}" + (ex.InnerException != null ? $" ({ex.InnerException.GetType().Name}: {ex.InnerException.Message})" : "") + (ex is HttpRequestException hre && hre.StatusCode is { } sc ? $" [HTTP {(int)sc}]" : ""));
            if (manual) _ctx.Bus.Publish(new UpdateStatusChanged(false, "", "", "", LastError));
            else if (ex is HttpRequestException or TaskCanceledException) RetrySoon();
        }
        finally { Busy = ""; Interlocked.Exchange(ref _busy, 0); _ctx.Bus.Publish(new UpdateProgress("")); }
    }

    public void OpenReleasePage()
    {
        var url = Latest?.PageUrl;
        if (UpdateLogic.IsTrustedUrl(url)) { try { Process.Start(new ProcessStartInfo(url!) { UseShellExecute = true })?.Dispose(); } catch (Exception ex) { Logger.Error("Open release page failed", ex); } }
    }

    /// <summary>Download, verify and hand over to the install script. Falls back to the release page whenever a safety condition is not met.</summary>
    public async Task InstallAsync()
    {
        var r = Latest;
        if (r == null) return;
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            string? blocker = SelfUpdateBlocker(AppContext.BaseDirectory, CanWrite);
            if (blocker != null || !UpdateLogic.IsTrustedUrl(r.ZipUrl) || !r.ZipName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            { Fail(blocker ?? "No trusted ZIP in this release"); OpenReleasePage(); return; }

            // the small app-only package when it fits this install's runtime (about 1 MB), else the full ZIP
            var pack = UpdateLogic.PackFor(r, LocalFingerprint());
            string zipName = pack?.Name ?? r.ZipName, zipUrl = pack?.Url ?? r.ZipUrl, apiUrl = pack?.ApiUrl ?? r.ZipApiUrl;
            string sha = pack?.Sha256 ?? r.Sha256, shaUrl = pack?.Sha256Url ?? r.Sha256Url;
            Logger.Info(pack != null ? $"Update {r.Tag}: small package {pack.Name} ({pack.Size / 1024} KB)" : $"Update {r.Tag}: full package {r.ZipName} ({r.ZipSize / (1024 * 1024)} MB)");

            string? expected = string.IsNullOrEmpty(sha) ? null : sha.ToLowerInvariant();
            if (expected == null && UpdateLogic.IsTrustedUrl(shaUrl))
                expected = UpdateLogic.ParseSha256(await Http.GetStringAsync(shaUrl, _cts?.Token ?? default).ConfigureAwait(false));
            if (expected == null) { Fail("This release has no SHA-256 checksum - not installing automatically"); OpenReleasePage(); return; }

            string dir = Path.Combine(Path.GetTempPath(), "PCDynamicIsland-update");
            Directory.CreateDirectory(dir);
            string zip = Path.Combine(dir, Path.GetFileName(zipName));
            Busy = "Downloading update\u2026"; _ctx.Bus.Publish(new UpdateProgress(Busy));
            bool viaApi = _ctx.Settings.UpdateToken.Trim().Length > 0 && apiUrl.Length > 0;   // private repository: download through the API with the token
            if (!await DownloadAsync(viaApi ? apiUrl : zipUrl, viaApi, zip, _cts?.Token ?? default).ConfigureAwait(false))
            { Fail("Download didn't finish - it carries on from where it stopped in a few minutes"); RetrySoon(); return; }
            Busy = "Verifying update\u2026"; _ctx.Bus.Publish(new UpdateProgress(Busy));
            string actual;
            await using (var fs = File.OpenRead(zip)) actual = Convert.ToHexString(await SHA256.HashDataAsync(fs).ConfigureAwait(false)).ToLowerInvariant();
            if (!string.Equals(actual, expected, StringComparison.Ordinal)) { try { File.Delete(zip); } catch { } Fail("Checksum mismatch - update discarded"); return; }

            string exe = Path.GetFileName(Environment.ProcessPath ?? "PCDynamicIsland.exe");
            string log = Path.Combine(Logger.Dir, "update.log");
            string? script = UpdateLogic.BuildUpdateScript(Environment.ProcessId, zip, AppContext.BaseDirectory.TrimEnd('\\', '/'), exe, log);
            if (script == null) { Fail("Update script rejected unsafe paths"); return; }
            string ps1 = Path.Combine(dir, "apply-update.ps1");
            await File.WriteAllTextAsync(ps1, script).ConfigureAwait(false);
            Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{ps1}\"") { UseShellExecute = false, CreateNoWindow = true })?.Dispose();
            Logger.Info("Update " + r.Tag + " staged; exiting for install");
            _ctx.Bus.Publish(new UpdateInstalling(r.Tag));
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Logger.Error("Update install failed", ex); Fail("Update failed - see the log"); }
        finally { Busy = ""; Interlocked.Exchange(ref _busy, 0); _ctx.Bus.Publish(new UpdateProgress("")); }
    }

    /// <summary>
    /// Downloads in a resumable way: the bytes go to a ".part" file that survives failures and restarts; every attempt asks GitHub only
    /// for what is still missing (HTTP Range). No overall time limit (a slow line just takes longer); a connection that sends nothing
    /// for a minute is dropped and tried again, up to eight times per check.
    /// </summary>
    private async Task<bool> DownloadAsync(string url, bool viaApi, string dest, CancellationToken ct)
    {
        string part = dest + ".part";
        if (File.Exists(dest)) File.Delete(dest);
        for (int attempt = 1; attempt <= 8; attempt++)
        {
            long have = File.Exists(part) ? new FileInfo(part).Length : 0;
            try
            {
                using var req = Req(url, binary: viaApi);
                if (have > 0) req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(have, null);
                using var resp = await Download.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if (resp.StatusCode == System.Net.HttpStatusCode.RequestedRangeNotSatisfiable && have > 0) { File.Move(part, dest, true); return true; }
                resp.EnsureSuccessStatusCode();
                bool resumed = have > 0 && resp.StatusCode == System.Net.HttpStatusCode.PartialContent;
                if (!resumed) have = 0;                                   // the server sent the whole file again
                long? total = resp.Content.Headers.ContentLength is long cl ? cl + have : null;
                if (total > 300L * 1024 * 1024) { Logger.Info("Update package is unexpectedly large"); return false; }
                await using (var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
                await using (var dst = new FileStream(part, resumed ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    var buf = new byte[81920];
                    int lastPct = -1;
                    while (true)
                    {
                        using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        stall.CancelAfter(TimeSpan.FromSeconds(60));          // nothing for a minute: drop and resume
                        int n = await src.ReadAsync(buf, stall.Token).ConfigureAwait(false);
                        if (n == 0) break;
                        await dst.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                        have += n;
                        if (total is long t && t > 0 && (int)(have * 100 / t) is var pct && pct != lastPct)
                        {
                            lastPct = pct;
                            Busy = $"Downloading update {pct}%"; _ctx.Bus.Publish(new UpdateProgress(Busy));
                        }
                    }
                }
                if (total is long tt && have < tt) throw new IOException($"Download ended early ({have} of {tt} bytes)");
                File.Move(part, dest, true);
                return true;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or IOException or OperationCanceledException)
            {
                Logger.Info($"Update download attempt {attempt} stopped at {have / 1024} KB: {ex.GetType().Name}: {ex.Message}");
                try { await Task.Delay(TimeSpan.FromSeconds(Math.Min(30, 3 * attempt)), ct).ConfigureAwait(false); } catch (OperationCanceledException) { return false; }
            }
        }
        return false;
    }

    /// <summary>Fingerprint of the .NET runtime bundled in the install folder (null when it isn't a self-contained install).</summary>
    public static string? LocalFingerprint()
    {
        try
        {
            string dir = AppContext.BaseDirectory;
            string rc = Path.Combine(dir, "PCDynamicIsland.runtimeconfig.json");
            string sdk = Path.Combine(dir, "Microsoft.Windows.SDK.NET.dll"), wrt = Path.Combine(dir, "WinRT.Runtime.dll");
            if (!File.Exists(rc) || !File.Exists(sdk) || !File.Exists(wrt)) return null;
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(rc));
            if (!doc.RootElement.TryGetProperty("runtimeOptions", out var ro) || !ro.TryGetProperty("includedFrameworks", out var fws)) return null;
            string nc = "", wd = "";
            foreach (var f in fws.EnumerateArray())
            {
                string name = f.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "", ver = f.TryGetProperty("version", out var v) ? v.GetString() ?? "" : "";
                if (name == "Microsoft.NETCore.App") nc = ver; else if (name == "Microsoft.WindowsDesktop.App") wd = ver;
            }
            if (nc.Length == 0 || wd.Length == 0) return null;
            return UpdateLogic.RuntimeFingerprint(nc, wd, FileVersionInfo.GetVersionInfo(sdk).FileVersion ?? "", FileVersionInfo.GetVersionInfo(wrt).FileVersion ?? "");
        }
        catch { return null; }
    }

    private int _retries;
    private string _announced = "";

    /// <summary>GitHub didn't answer (it comes and goes on some lines): try again in two minutes, a few times, rather than in an hour.</summary>
    private void RetrySoon()
    {
        if (Interlocked.Increment(ref _retries) > 6) return;
        _ = Task.Run(async () =>
        {
            try { await Task.Delay(TimeSpan.FromMinutes(2), _cts?.Token ?? default).ConfigureAwait(false); await CheckAsync(false).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        });
    }

    private void Fail(string message) { LastError = message; _ctx.Bus.Publish(new UpdateStatusChanged(Latest != null, Latest?.Tag ?? "", Latest?.Notes ?? "", Latest?.PageUrl ?? "", message)); }

    private static bool CanWrite(string dir)
    {
        try { string f = Path.Combine(dir, ".write-test-" + Guid.NewGuid().ToString("N")); File.WriteAllText(f, ""); File.Delete(f); return true; }
        catch { return false; }
    }

    public void Dispose() { _periodic?.Dispose(); _cts?.Cancel(); _cts?.Dispose(); _cts = null; }
}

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
    private IslandContext _ctx = null!;
    private CancellationTokenSource? _cts = new();
    private int _busy;

    public ReleaseInfo? Latest { get; private set; }
    public string LastError { get; private set; } = "";
    /// <summary>Non-empty while a check / download is running.</summary>
    public string Busy { get; private set; } = "";
    public static string CurrentVersion { get; } = NormalizeVersion(Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0");

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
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
                _ctx.Bus.Publish(new NotificationPosted("Updating", $"Installing {Latest.Tag} - the island restarts in a moment", "update", 4));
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
            Logger.Info("Update check failed: " + ex.GetType().Name);
            if (manual) _ctx.Bus.Publish(new UpdateStatusChanged(false, "", "", "", LastError));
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

            string? expected = string.IsNullOrEmpty(r.Sha256) ? null : r.Sha256.ToLowerInvariant();
            if (expected == null && UpdateLogic.IsTrustedUrl(r.Sha256Url))
                expected = UpdateLogic.ParseSha256(await Http.GetStringAsync(r.Sha256Url, _cts?.Token ?? default).ConfigureAwait(false));
            if (expected == null) { Fail("This release has no SHA-256 checksum - not installing automatically"); OpenReleasePage(); return; }

            string dir = Path.Combine(Path.GetTempPath(), "PCDynamicIsland-update");
            Directory.CreateDirectory(dir);
            string zip = Path.Combine(dir, Path.GetFileName(r.ZipName));
            Busy = "Downloading update\u2026"; _ctx.Bus.Publish(new UpdateProgress(Busy));
            bool viaApi = _ctx.Settings.UpdateToken.Trim().Length > 0 && r.ZipApiUrl.Length > 0;   // private repository: download through the API with the token
            using (var resp = await Http.SendAsync(Req(viaApi ? r.ZipApiUrl : r.ZipUrl, binary: viaApi), HttpCompletionOption.ResponseHeadersRead, _cts?.Token ?? default).ConfigureAwait(false))
            {
                resp.EnsureSuccessStatusCode();
                if (resp.Content.Headers.ContentLength is > 300L * 1024 * 1024) { Fail("Update package is unexpectedly large"); return; }
                await using var src = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false);
                await using var dst = File.Create(zip);
                await src.CopyToAsync(dst).ConfigureAwait(false);
            }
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

    private void Fail(string message) { LastError = message; _ctx.Bus.Publish(new UpdateStatusChanged(Latest != null, Latest?.Tag ?? "", Latest?.Notes ?? "", Latest?.PageUrl ?? "", message)); }

    private static bool CanWrite(string dir)
    {
        try { string f = Path.Combine(dir, ".write-test-" + Guid.NewGuid().ToString("N")); File.WriteAllText(f, ""); File.Delete(f); return true; }
        catch { return false; }
    }

    public void Dispose() { _periodic?.Dispose(); _cts?.Cancel(); _cts?.Dispose(); _cts = null; }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>
/// A language model already installed on this PC through Ollama: started only when you ask for something it can do, and stopped again
/// after a few quiet minutes if the island started it. Text goes to 127.0.0.1 only; nothing leaves the PC. Never used while a game runs.
/// </summary>
public sealed class LocalAi : IDisposable
{
    private static readonly HttpClient Http = new() { BaseAddress = new Uri("http://127.0.0.1:11434/"), Timeout = TimeSpan.FromMinutes(4) };
    private Process? _ours;
    private Timer? _idle;
    private readonly SemaphoreSlim _one = new(1, 1);

    private static string ExePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Ollama", "ollama.exe");

    /// <summary>Ollama is installed and has at least one model downloaded.</summary>
    public static bool Available => File.Exists(ExePath)
        && Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ollama", "models", "manifests"));

    /// <summary>The model's answer, or null when it can't be reached. One question at a time.</summary>
    public async Task<string?> AskAsync(string system, string question, CancellationToken ct = default)
    {
        await _one.WaitAsync(ct);
        try
        {
            _idle?.Dispose(); _idle = null;
            if (!await EnsureAsync(ct)) return null;
            string? model = await ModelAsync(ct);
            if (model == null) return null;
            var body = JsonSerializer.Serialize(new
            {
                model, stream = false, think = false, keep_alive = "3m",
                options = new { temperature = 0.2, num_ctx = 8192, num_predict = 600 },
                messages = new[] { new { role = "system", content = system }, new { role = "user", content = question } },
            });
            using var res = await Http.PostAsync("api/chat", new StringContent(body, Encoding.UTF8, "application/json"), ct);
            if (!res.IsSuccessStatusCode) { Logger.Info("Local model: " + (int)res.StatusCode); return null; }
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
            string text = doc.RootElement.GetProperty("message").GetProperty("content").GetString() ?? "";
            text = Regex.Replace(text, "<think>.*?</think>", "", RegexOptions.Singleline).Trim();
            return text.Length > 0 ? text : null;
        }
        catch (Exception ex) { Logger.Info("Local model: " + ex.GetType().Name); return null; }
        finally
        {
            _idle = new Timer(_ => StopOurs(), null, TimeSpan.FromMinutes(5), Timeout.InfiniteTimeSpan);
            _one.Release();
        }
    }

    private async Task<bool> EnsureAsync(CancellationToken ct)
    {
        if (await UpAsync()) return true;
        if (!File.Exists(ExePath)) return false;
        try
        {
            _ours = Process.Start(new ProcessStartInfo(ExePath, "serve") { UseShellExecute = false, CreateNoWindow = true });
            Logger.Info("Started the local model server (Ollama)");
        }
        catch (Exception ex) { Logger.Info("Couldn't start Ollama: " + ex.GetType().Name); return false; }
        for (int i = 0; i < 40; i++)
        {
            await Task.Delay(500, ct);
            if (await UpAsync()) return true;
        }
        return false;
    }

    private static async Task<bool> UpAsync()
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            using var r = await Http.GetAsync("api/version", cts.Token);
            return r.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    /// <summary>The smallest installed chat model (the quickest to load on a home PC).</summary>
    private static async Task<string?> ModelAsync(CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(await Http.GetStringAsync("api/tags", ct));
        return doc.RootElement.TryGetProperty("models", out var models)
            ? models.EnumerateArray().Select(m => (Name: m.GetProperty("name").GetString() ?? "", Size: m.TryGetProperty("size", out var s) && s.TryGetInt64(out long n) ? n : long.MaxValue))
                .Where(m => m.Name.Length > 0 && !m.Name.Contains("embed", StringComparison.OrdinalIgnoreCase)).OrderBy(m => m.Size).Select(m => m.Name).FirstOrDefault()
            : null;
    }

    private void StopOurs()
    {
        try
        {
            if (_ours is { HasExited: false }) { _ours.Kill(entireProcessTree: true); Logger.Info("Stopped the local model server"); }
        }
        catch { }
        _ours = null;
    }

    public void Dispose() { _idle?.Dispose(); StopOurs(); }
}

/// <summary>The address of the page open in the browser in front, read the way a screen reader would (only when you press the key).</summary>
public static class BrowserPage
{
    public static Task<string?> UrlAsync() => Task.Run<string?>(() =>
    {
        try
        {
            var front = NativeMethods.GetForegroundWindow();
            NativeMethods.GetWindowThreadProcessId(front, out uint pid);
            using var p = Process.GetProcessById((int)pid);
            if (p.ProcessName.ToLowerInvariant() is not ("chrome" or "msedge" or "brave" or "firefox" or "opera" or "vivaldi" or "arc")) return null;
            var root = AutomationElement.FromHandle(front);
            foreach (AutomationElement edit in root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit)))
            {
                if (!edit.TryGetCurrentPattern(ValuePattern.Pattern, out var v)) continue;
                string s = ((ValuePattern)v).Current.Value.Trim();
                if (s.Length > 3 && !s.Contains(' ') && s.Contains('.')) return s.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? s : "https://" + s;
            }
        }
        catch (Exception ex) { Logger.Info("Browser address: " + ex.GetType().Name); }
        return null;
    });
}

/// <summary>Fetches a page the way your browser would (no cookies, no account) and reads the article out of it.</summary>
public static class ArticleReader
{
    private static readonly HttpClient Http = Create();

    private static HttpClient Create()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);       // older Arabic pages (windows-1256)
        var c = new HttpClient(new HttpClientHandler { AutomaticDecompression = System.Net.DecompressionMethods.All, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(20) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/141.0 Safari/537.36");
        c.DefaultRequestHeaders.Accept.ParseAdd("text/html,application/xhtml+xml");
        c.DefaultRequestHeaders.AcceptLanguage.ParseAdd("ar,en;q=0.8");
        return c;
    }

    public static async Task<(string Title, string Text)?> FetchAsync(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https") || u.IsLoopback) return null;
        try
        {
            using var res = await Http.GetAsync(u, HttpCompletionOption.ResponseHeadersRead);
            if (!res.IsSuccessStatusCode || res.Content.Headers.ContentType?.MediaType?.Contains("html") != true) return null;
            var bytes = await ReadAtMost(await res.Content.ReadAsStreamAsync(), 4 * 1024 * 1024);
            string charset = res.Content.Headers.ContentType.CharSet?.Trim('"') ?? "";
            if (charset.Length == 0 && Regex.Match(Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 4096)), @"charset=[""']?([\w-]+)", RegexOptions.IgnoreCase) is { Success: true } m) charset = m.Groups[1].Value;
            Encoding enc;
            try { enc = charset.Length > 0 ? Encoding.GetEncoding(charset) : Encoding.UTF8; } catch { enc = Encoding.UTF8; }
            var (title, text) = Summarizer.ExtractArticle(enc.GetString(bytes));
            return (title, text);
        }
        catch (Exception ex) { Logger.Info("Article: " + ex.GetType().Name); return null; }
    }

    private static async Task<byte[]> ReadAtMost(Stream s, int max)
    {
        using var ms = new MemoryStream();
        var buf = new byte[32768];
        int n;
        while (ms.Length < max && (n = await s.ReadAsync(buf)) > 0) ms.Write(buf, 0, n);
        return ms.ToArray();
    }
}

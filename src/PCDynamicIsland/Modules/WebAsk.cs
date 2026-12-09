using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading.Tasks;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>The two small questions asked over the web: where a shortened link goes (only when you press the button), and how many
/// times this app was downloaded (GitHub's public release list).</summary>
public static class WebAsk
{
    private static readonly HttpClient NoFollow = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(8) };
    private static readonly HttpClient Plain = new() { Timeout = TimeSpan.FromSeconds(15) };

    /// <summary>Follows a link's redirects (headers only, no cookies, at most 6 hops) and returns where it ends, or null.</summary>
    public static async Task<string?> FinalAddressAsync(string url)
    {
        try
        {
            for (int hop = 0; hop < 6; hop++)
            {
                if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps)) return null;
                using var response = await AskAsync(u);
                int code = (int)response.StatusCode;
                if (code is < 300 or >= 400 || response.Headers.Location == null) return url;
                url = new Uri(u, response.Headers.Location).AbsoluteUri;
            }
            return url;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or UriFormatException) { return null; }
    }

    private static async Task<HttpResponseMessage> AskAsync(Uri u)
    {
        var head = await NoFollow.SendAsync(new HttpRequestMessage(HttpMethod.Head, u), HttpCompletionOption.ResponseHeadersRead);
        if (head.StatusCode is not (HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotImplemented or HttpStatusCode.Forbidden)) return head;
        head.Dispose();
        return await NoFollow.SendAsync(new HttpRequestMessage(HttpMethod.Get, u), HttpCompletionOption.ResponseHeadersRead);
    }

    /// <summary>What Cloudflare's security DNS says about a site's name. Only the name is sent.</summary>
    public static async Task<CloudSays> CloudflareAsync(string host)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, CloudflareDns.Query(host));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/dns-json"));
            using var response = await NoFollow.SendAsync(request);
            return response.IsSuccessStatusCode ? CloudflareDns.Read(await response.Content.ReadAsStringAsync()) : CloudSays.Unknown;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return CloudSays.Unknown; }
    }

    /// <summary>Every release of the repository with its download counts, or null when GitHub can't be reached.</summary>
    public static async Task<List<ReleaseDownloads>?> ReleasesAsync(string repo, string token)
    {
        try
        {
            var all = new List<ReleaseDownloads>();
            for (int page = 1; page <= 3; page++)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{repo}/releases?per_page=100&page={page}");
                request.Headers.UserAgent.Add(new ProductInfoHeaderValue("PCDynamicIsland", UpdateModule.CurrentVersion));
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
                if (token.Length > 0) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                using var response = await Plain.SendAsync(request);
                if (!response.IsSuccessStatusCode) { Logger.Info($"Download counts: GitHub answered {(int)response.StatusCode}"); return null; }
                var batch = DownloadLog.Parse(await response.Content.ReadAsStringAsync());
                all.AddRange(batch);
                if (batch.Count < 100) break;
            }
            return all;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            Logger.Info("Download counts: " + ex.GetType().Name);
            return null;
        }
    }
}

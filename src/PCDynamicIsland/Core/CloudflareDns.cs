using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.Json;

namespace PCDynamicIsland.Core;

/// <summary>What Cloudflare's security DNS said about a site's name. Off = not asked.</summary>
public enum CloudSays { Off, Blocked, NotListed, NoSuchSite, Unknown }

/// <summary>
/// Cloudflare's free security resolver (the one behind 1.1.1.2) refuses names it knows for phishing or malware. The island asks it the
/// way a PC would: only the site's name goes out, never the page, no account and no key. Pure.
/// </summary>
public static class CloudflareDns
{
    public static string Query(string host) => "https://security.cloudflare-dns.com/dns-query?type=A&name=" + Uri.EscapeDataString(host);

    /// <summary>Reads the DNS-over-HTTPS answer: a blocked name comes back as 0.0.0.0 with an "EDE(16): Censored" note.</summary>
    public static CloudSays Read(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            if (r.TryGetProperty("Comment", out var notes) && notes.ValueKind == JsonValueKind.Array
                && notes.EnumerateArray().Any(n => n.GetString() is { } s && (s.Contains("EDE(15)", StringComparison.Ordinal) || s.Contains("EDE(16)", StringComparison.Ordinal) || s.Contains("EDE(17)", StringComparison.Ordinal))))
                return CloudSays.Blocked;
            int status = r.TryGetProperty("Status", out var st) && st.TryGetInt32(out var code) ? code : -1;
            if (status == 3) return CloudSays.NoSuchSite;
            if (status != 0) return CloudSays.Unknown;
            var addresses = r.TryGetProperty("Answer", out var answers) && answers.ValueKind == JsonValueKind.Array
                ? answers.EnumerateArray().Where(a => a.TryGetProperty("type", out var t) && t.GetInt32() == 1).Select(a => a.GetProperty("data").GetString()).ToList()
                : new List<string?>();
            return addresses.Count > 0 && addresses.All(a => a == "0.0.0.0") ? CloudSays.Blocked : CloudSays.NotListed;
        }
        catch (JsonException) { return CloudSays.Unknown; }
    }

    /// <summary>Whether there is anything to ask: a public site name (not a number, not a name on your own network, not a well-known
    /// site's own domain).</summary>
    public static bool Askable(string url, out string host)
    {
        host = "";
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps)) return false;
        if (u.HostNameType != UriHostNameType.Dns) return false;
        string h = u.IdnHost.ToLowerInvariant().TrimEnd('.');
        if (!h.Contains('.') || h.EndsWith(".local", StringComparison.Ordinal) || h.EndsWith(".lan", StringComparison.Ordinal)
            || h.EndsWith(".home.arpa", StringComparison.Ordinal) || h.EndsWith(".internal", StringComparison.Ordinal) || LinkCheck.IsOfficial(h)) return false;
        host = h;
        return true;
    }

    /// <summary>The verdict with what Cloudflare added: a blocked name is dangerous whatever the spelling looked like.</summary>
    public static LinkVerdict Apply(LinkVerdict v, CloudSays says) => says switch
    {
        CloudSays.Blocked => v with { Risk = LinkRisk.Fake, Headline = "موقع خطر، متفتحوش", Reasons = new[] { "Cloudflare مصنّفه موقع احتيال أو فيروسات" }.Concat(v.Reasons).ToList() },
        CloudSays.NoSuchSite when v.Risk >= LinkRisk.Odd => v with { Reasons = v.Reasons.Append("والعنوان ده مفيش وراه موقع دلوقتي").Distinct().ToList() },
        _ => v,
    };

    /// <summary>"Safe or not?" in two words, and what it rests on.</summary>
    public static (string Word, string Note) Answer(LinkVerdict v, CloudSays says) => v.Risk switch
    {
        LinkRisk.Fake => ("مش آمن", "متفتحوش، ومتكتبش فيه باسورد ولا بيانات."),
        LinkRisk.Odd => ("مشكوك فيه", "متفتحوش إلا لو متأكد من اللي بعته."),
        LinkRisk.Short => ("مختصر", "ومقدرتش أعرف رايح فين، فاعتبره مش مضمون."),
        _ when says == CloudSays.NoSuchSite => ("مش موجود", "العنوان ده مفيش وراه موقع دلوقتي."),
        _ when says == CloudSays.Unknown => ("شكله آمن", "على حسب الفحص على جهازك بس، لأن Cloudflare مردّش."),
        _ => ("شكله آمن", "مفيش علامة خطر. ده مش ضمان 100%: لو طلب باسورد أو بيانات بنك، بص على العنوان تاني."),
    };
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace PCDynamicIsland.Core;

/// <summary>Fine = nothing odd; Short = a shortened link (where it goes isn't visible); Odd = worth a second look; Fake = it imitates a
/// known site or hides its real address.</summary>
public enum LinkRisk { Fine, Short, Odd, Fake }

public sealed record LinkVerdict(LinkRisk Risk, string Url, string Domain, string Headline, IReadOnlyList<string> Reasons)
{
    /// <summary>The address in pieces, for showing it: "https://", what stands before the real domain (sub-names, or a name before @),
    /// then <see cref="Domain"/>, then the path.</summary>
    public string Scheme { get; init; } = "";
    public string Before { get; init; } = "";
    public string Rest { get; init; } = "";
    /// <summary>The real site's domain when this one borrows its name ("" otherwise).</summary>
    public string Imitates { get; init; } = "";
    /// <summary>The part spelled to look like <see cref="CopyOf"/> ("steamcomrnunity" for "steamcommunity"), "" when no letters were swapped.</summary>
    public string Copy { get; init; } = "";
    public string CopyOf { get; init; } = "";
}

/// <summary>What the link card shows: the verdict and who sent it ("" = you copied it).</summary>
public sealed record LinkShow(LinkVerdict Verdict, string From, CloudSays Cloud = CloudSays.Off, string Label = "");

/// <summary>Reads a link without opening it: the real domain behind it, look-alike spellings of well-known sites, tricks that hide the
/// address and shorteners. Everything happens on this PC. Pure.</summary>
public static class LinkCheck
{
    /// <summary>A brand, the words people imitate and the domains that really are theirs.</summary>
    private sealed record Brand(string Name, string[] Words, string[] Domains);

    private static readonly Brand[] Brands =
    {
        new("Steam", new[] { "steam", "steamcommunity", "steampowered" }, new[] { "steampowered.com", "steamcommunity.com", "steamgames.com", "steamstatic.com", "steam-chat.com" }),
        new("Discord", new[] { "discord", "discordapp", "discordnitro" }, new[] { "discord.com", "discord.gg", "discordapp.com", "discordapp.net", "discord.new", "discord.gift", "discordstatus.com" }),
        new("Riot Games", new[] { "riotgames", "valorant", "playvalorant" }, new[] { "riotgames.com", "playvalorant.com", "leagueoflegends.com" }),
        new("Epic Games", new[] { "epicgames", "fortnite" }, new[] { "epicgames.com", "fortnite.com", "unrealengine.com" }),
        new("Roblox", new[] { "roblox", "robux" }, new[] { "roblox.com" }),
        new("Google", new[] { "google", "gmail", "youtube" }, new[] { "google.com", "google.com.eg", "youtube.com", "youtu.be", "gmail.com", "goo.gl", "g.co", "googleusercontent.com", "googleapis.com", "gstatic.com", "withgoogle.com", "googleblog.com" }),
        new("Facebook", new[] { "facebook", "messenger" }, new[] { "facebook.com", "fb.com", "fb.me", "fb.watch", "messenger.com", "facebook.net", "meta.com" }),
        new("Instagram", new[] { "instagram" }, new[] { "instagram.com", "cdninstagram.com" }),
        new("WhatsApp", new[] { "whatsapp" }, new[] { "whatsapp.com", "wa.me", "whatsapp.net" }),
        new("Telegram", new[] { "telegram" }, new[] { "telegram.org", "t.me", "telegram.me", "telegra.ph" }),
        new("PayPal", new[] { "paypal" }, new[] { "paypal.com", "paypal.me", "paypalobjects.com" }),
        new("Microsoft", new[] { "microsoft", "outlook", "xbox", "office365", "onedrive" }, new[] { "microsoft.com", "live.com", "office.com", "outlook.com", "microsoftonline.com", "xbox.com", "xboxlive.com", "windows.com", "windows.net", "sharepoint.com", "onedrive.com", "office365.com", "azure.com", "msn.com", "bing.com", "microsoft365.com" }),
        new("Apple", new[] { "apple", "icloud" }, new[] { "apple.com", "icloud.com" }),
        new("Amazon", new[] { "amazon" }, new[] { "amazon.com", "amazon.eg", "amazon.co.uk", "amazon.de", "amazon.sa", "amazon.ae", "amzn.to", "amazonaws.com" }),
        new("Netflix", new[] { "netflix" }, new[] { "netflix.com" }),
        new("Spotify", new[] { "spotify" }, new[] { "spotify.com", "spoti.fi" }),
        new("TikTok", new[] { "tiktok" }, new[] { "tiktok.com" }),
        new("Vodafone", new[] { "vodafone" }, new[] { "vodafone.com", "vodafone.com.eg", "vodafone.co.uk" }),
        new("WE", Array.Empty<string>(), new[] { "te.eg" }),
        new("Fawry", new[] { "fawry" }, new[] { "fawry.com", "fawrypay.com", "fawry.io" }),
        new("InstaPay", new[] { "instapay" }, new[] { "instapay.eg", "ipn.eg" }),
        new("CIB", new[] { "cibeg" }, new[] { "cibeg.com" }),
        new("بنك مصر", new[] { "banquemisr" }, new[] { "banquemisr.com" }),
    };

    private static readonly HashSet<string> Shorteners = new(StringComparer.Ordinal)
    {
        "bit.ly", "tinyurl.com", "t.co", "ow.ly", "is.gd", "buff.ly", "rebrand.ly", "cutt.ly", "shorturl.at", "tiny.cc", "rb.gy", "lnkd.in", "s.id", "t.ly", "bit.do", "adf.ly",
    };
    // suffixes of two parts, and places where anyone can make a page under their own name
    private static readonly string[] LongSuffixes =
    {
        "com.eg", "edu.eg", "gov.eg", "net.eg", "org.eg", "co.uk", "org.uk", "ac.uk", "com.sa", "com.au", "com.tr", "co.in", "co.jp", "com.br", "co.za",
        "github.io", "vercel.app", "netlify.app", "pages.dev", "web.app", "firebaseapp.com", "blogspot.com", "weebly.com", "wixsite.com", "000webhostapp.com", "glitch.me", "repl.co", "workers.dev",
    };
    private static readonly string[] Bait = { "gift", "free", "nitro", "login", "signin", "sign-in", "verify", "verification", "secure", "account", "support", "claim", "reward", "bonus", "prize", "airdrop", "giveaway", "skins", "wallet", "recover", "unlock", "trade" };
    private static readonly HashSet<string> OddEndings = new(StringComparer.Ordinal) { "xyz", "top", "tk", "ml", "ga", "cf", "gq", "click", "zip", "mov", "rest", "buzz", "icu", "cam", "quest", "monster", "gift" };
    // real words and names one letter away from a brand: not imitations
    private static readonly HashSet<string> RealWords = new(StringComparer.Ordinal) { "cloud", "goggle", "youtuber", "playpal", "amazing" };
    private static readonly string[] Programs = { ".exe", ".msi", ".scr", ".bat", ".cmd", ".vbs", ".ps1", ".apk", ".jar" };

    private static readonly Regex Links = new(@"\b(?:https?://|www\.)[^\s<>""'؀-ۿ]+", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>The first web link in a piece of text, or null.</summary>
    public static string? FirstLink(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var m = Links.Match(text);
        if (!m.Success) return null;
        string url = m.Value.TrimEnd('.', ',', ')', ']', '!', '?', ';', ':', '»', '…');
        return url.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? "https://" + url : url;
    }

    /// <summary>What somebody typed or pasted into the "safe or not" box, as an address: a link inside the text, or a bare site name
    /// like "example.com/page". Null when it isn't one.</summary>
    public static string? Typed(string? text)
    {
        if (FirstLink(text) is { } found) return found;
        string t = (text ?? "").Trim();
        if (t.Length is < 4 or > 2000 || t.Any(char.IsWhiteSpace) || t.Contains("://", StringComparison.Ordinal)) return null;
        return Uri.TryCreate("https://" + t, UriKind.Absolute, out var u) && u.Host.Contains('.') && u.Host.Split('.')[^1] is { Length: >= 2 } end && end.All(c => !char.IsDigit(c) || u.HostNameType == UriHostNameType.IPv4)
            ? "https://" + t : null;
    }

    /// <summary>One of the well-known sites' own domains.</summary>
    public static bool IsOfficial(string host) => Brands.Any(b => b.Domains.Contains(host) || b.Domains.Contains(Registrable(host)));

    /// <summary>The part of a host somebody had to register: "paypal.com.pay.xyz" -> "pay.xyz".</summary>
    public static string Registrable(string host)
    {
        var parts = host.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length <= 2) return string.Join('.', parts);
        string lastTwo = parts[^2] + "." + parts[^1];
        return LongSuffixes.Contains(lastTwo) ? parts[^3] + "." + lastTwo : lastTwo;
    }

    public static LinkVerdict? Check(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps) || u.Host.Length == 0) return null;
        var reasons = new List<string>();
        var risk = LinkRisk.Fine;
        void Raise(LinkRisk to, string why) { if (to > risk) risk = to; reasons.Add(why); }

        string host = u.IdnHost.ToLowerInvariant().TrimEnd('.');
        string shown = Unicode(host);
        string at = u.UserInfo.Length > 0 ? u.UserInfo + "@" : "";
        string rest = u.PathAndQuery == "/" ? "" : u.PathAndQuery;
        LinkVerdict Told(string domain, string before) => Done(risk, url, domain, reasons) with { Scheme = u.Scheme + "://", Before = before, Rest = rest };
        if (u.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6)
        {
            if (!IsHome(host)) Raise(LinkRisk.Odd, "العنوان أرقام مش اسم موقع");
            if (at.Length > 0) Raise(LinkRisk.Fake, "فيه كلام قبل علامة @ بيخبّي العنوان الحقيقي");
            return Told(host, at);
        }
        if (at.Length > 0) Raise(LinkRisk.Fake, "فيه كلام قبل علامة @ بيخبّي العنوان الحقيقي");
        string domain = Registrable(host);
        string under = at + Unicode(host[..Math.Max(0, host.Length - domain.Length)]);
        var mine = Brands.FirstOrDefault(b => b.Domains.Contains(domain) || b.Domains.Contains(host));
        if (mine != null) return Told(domain, under);
        string imitates = "", copied = "", original = "";

        if (shown.Split('.').Any(Mixed)) Raise(LinkRisk.Fake, "العنوان فيه حروف من لغة تانية شكلها زي الإنجليزي");
        if (Shorteners.Contains(domain)) Raise(LinkRisk.Short, "لينك مختصر: مش باين هيوديك فين");

        string name = domain.Split('.')[0];
        string ending = domain[(domain.LastIndexOf('.') + 1)..];
        string skeleton = Skeleton(Unicode(name));
        bool bait = Bait.Any(w => shown.Contains(w, StringComparison.Ordinal));        // in the address itself; a page about gifts is fine
        var tokens = shown.Split('.', '-', '_');

        foreach (var b in Brands)
        {
            if (b.Words.Length == 0) continue;
            // 1. spelled to look like it: paypa1, steamcomrnunity, discrod (the whole name, or one part of a longer one)
            string typed = "", real = RealWords.Contains(name) ? "" : b.Words.FirstOrDefault(w => name != w
                && (skeleton == Skeleton(w) || (w.Length >= 6 && Math.Abs(skeleton.Length - w.Length) <= 1 && Distance(skeleton, Skeleton(w)) == 1))) ?? "";
            if (real.Length > 0) typed = Unicode(name);
            else
                foreach (var t in tokens.Where(t => t.Length >= 5 && !RealWords.Contains(t) && !b.Words.Contains(t)))
                {
                    real = b.Words.FirstOrDefault(w => Skeleton(t) == Skeleton(w) || (w.Length >= 7 && Math.Abs(t.Length - w.Length) <= 1 && Distance(Skeleton(t), Skeleton(w)) == 1)) ?? "";
                    if (real.Length > 0) { typed = t; break; }
                }
            if (real.Length > 0)
            {
                (imitates, copied, original) = (Home(b, real), typed, real);
                Raise(LinkRisk.Fake, $"بيقلّد {b.Name}: " + Swap(typed, real));
                break;
            }
            // 2. the exact name on an ending that isn't theirs
            if (b.Words.Contains(name) && OddEndings.Contains(ending)) { imitates = Home(b, name); Raise(LinkRisk.Fake, $"اسم {b.Name} على امتداد غريب (.{ending})"); break; }
            if (b.Words.Contains(name)) continue;        // the same name on an ordinary country ending is usually theirs
            // 3. their name inside somebody else's address
            string inside = b.Words.FirstOrDefault(w => tokens.Contains(w)) ?? "";
            string glued = b.Words.FirstOrDefault(w => w.Length >= 5 && GluedToBait(name, w)) ?? "";
            if ((inside.Length > 0 && bait) || glued.Length > 0)
            {
                imitates = Home(b, inside.Length > 0 ? inside : glued);
                Raise(LinkRisk.Fake, $"مستخدم اسم {b.Name} عشان تسجّل دخولك أو تاخد هدية، وهو مش موقعهم");
                break;
            }
            if (inside.Length > 0) { imitates = Home(b, inside); Raise(LinkRisk.Odd, $"فيه اسم {b.Name} بس ده مش موقعهم"); break; }
        }

        if (risk < LinkRisk.Odd && Programs.Any(e => u.AbsolutePath.EndsWith(e, StringComparison.OrdinalIgnoreCase)) && domain is not ("github.com" or "githubusercontent.com"))
            Raise(LinkRisk.Odd, "اللينك بينزّل برنامج على طول");
        return Told(domain, under) with { Imitates = imitates, Copy = copied, CopyOf = original };
    }

    /// <summary>The brand's own domain for one of its names.</summary>
    private static string Home(Brand b, string word) => b.Domains.FirstOrDefault(d => d.Split('.')[0] == word) ?? b.Domains[0];

    /// <summary>Where two spellings part: how many letters match at the start, and what stands there in each.</summary>
    public static (int Start, string Typed, string Real) Differ(string typed, string real)
    {
        int start = 0;
        while (start < typed.Length && start < real.Length && typed[start] == real[start]) start++;
        int end = 0;
        while (end < typed.Length - start && end < real.Length - start && typed[^(end + 1)] == real[^(end + 1)]) end++;
        return (start, typed[start..^end], real[start..^end]);
    }

    private static string Swap(string typed, string real)
    {
        var (_, wrong, right) = Differ(typed, real);
        if (wrong.Length > 3 || right.Length > 3) return "الاسم مكتوب بشكل يلخبط";
        if (wrong.Length == 0) return $"ناقص «{right}»";
        return right.Length == 0 ? $"فيه «{wrong}» زيادة" : $"مكتوب «{wrong}» بدل «{right}»";
    }

    /// <summary>"steamgift", "freerobux", "discordfreenitro": the brand with nothing but bait words stuck to it.</summary>
    private static bool GluedToBait(string name, string word)
    {
        string rest = name.StartsWith(word, StringComparison.Ordinal) ? name[word.Length..] : name.EndsWith(word, StringComparison.Ordinal) ? name[..^word.Length] : "";
        if (rest.Length == 0) return false;
        foreach (var b in Bait) rest = rest.Replace(b, "");
        return rest.Replace("-", "").Length == 0;
    }

    private static LinkVerdict Done(LinkRisk risk, string url, string domain, List<string> reasons) =>
        new(risk, url, Unicode(domain), risk switch
        {
            LinkRisk.Fake => "لينك مزيف، متفتحوش",
            LinkRisk.Odd => "خلي بالك من اللينك ده",
            LinkRisk.Short => "لينك مختصر",
            _ => "اللينك شكله عادي",
        }, reasons.Distinct().ToList());

    private static bool IsHome(string ip) =>
        IPAddress.TryParse(ip.Trim('[', ']'), out var a) && (IPAddress.IsLoopback(a) || a.GetAddressBytes() is [10, ..] or [192, 168, ..] || a.GetAddressBytes() is [172, >= 16 and <= 31, ..]);

    private static string Unicode(string host)
    {
        try { return new IdnMapping().GetUnicode(host); }
        catch (ArgumentException) { return host; }
    }

    private static bool Mixed(string label)
    {
        bool latin = label.Any(c => c is >= 'a' and <= 'z');
        bool lookalike = label.Any(c => c is >= 'Ͱ' and <= 'ӿ');      // Greek and Cyrillic
        return latin && lookalike;
    }

    /// <summary>What the eye reads: digits and letter pairs that look like other letters are folded together.</summary>
    private static string Skeleton(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s.ToLowerInvariant())
        {
            if (c is '-' or '_') continue;
            sb.Append(c switch
            {
                '0' or 'о' or 'ο' => 'o', '1' or 'і' or 'ι' or 'i' or 'ӏ' => 'l', '3' => 'e', '5' or 'ѕ' => 's', 'а' or 'α' => 'a', 'е' => 'e', 'р' or 'ρ' => 'p',
                'с' => 'c', 'х' => 'x', 'у' => 'y', 'ј' => 'j', 'ԁ' => 'd', _ => c,
            });
        }
        return sb.ToString().Replace("rn", "m").Replace("vv", "w");
    }

    /// <summary>Edits to turn one word into the other; two swapped neighbours count as one.</summary>
    private static int Distance(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (int j = 0; j <= b.Length; j++) d[0, j] = j;
        for (int i = 1; i <= a.Length; i++)
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
            }
        return d[a.Length, b.Length];
    }
}

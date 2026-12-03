using System;
using System.Collections.Concurrent;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>The two smart-clipboard helpers that need the internet: exchange rates (open.er-api.com, no key; only the currency
/// code is sent) and translation (MyMemory; the copied sentence is sent - only when the user turned translation on).</summary>
public static class SmartServices
{
    private static readonly HttpClient Http = CreateClient();
    private static readonly ConcurrentDictionary<string, (DateTime At, double Rate)> Rates = new();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("PCDynamicIsland/0.7 (Windows desktop widget)");
        return c;
    }

    /// <summary>How many Egyptian pounds one unit of <paramref name="currency"/> is (cached 6 h); null when unavailable.</summary>
    public static async Task<double?> EgpRateAsync(string currency)
    {
        if (currency.Length != 3 || !char.IsLetter(currency[0])) return null;
        if (Rates.TryGetValue(currency, out var r) && (DateTime.UtcNow - r.At).TotalHours < 6) return r.Rate;
        try
        {
            using var doc = JsonDocument.Parse(await Http.GetStringAsync($"https://open.er-api.com/v6/latest/{currency}"));
            if (doc.RootElement.TryGetProperty("rates", out var rates) && rates.TryGetProperty("EGP", out var egp) && egp.TryGetDouble(out var v))
            { Rates[currency] = (DateTime.UtcNow, v); return v; }
        }
        catch (Exception ex) { Logger.Info("Exchange rate unavailable: " + ex.GetType().Name); }
        return null;
    }

    public static async Task<string?> TranslateAsync(string english)
    {
        try
        {
            string url = "https://api.mymemory.translated.net/get?langpair=en%7Car&q=" + Uri.EscapeDataString(english);
            using var doc = JsonDocument.Parse(await Http.GetStringAsync(url));
            if (doc.RootElement.TryGetProperty("responseData", out var d) && d.TryGetProperty("translatedText", out var t))
            {
                string s = t.GetString() ?? "";
                return s.Length == 0 || s.Equals(english, StringComparison.OrdinalIgnoreCase) ? null : s;
            }
        }
        catch (Exception ex) { Logger.Info("Translation unavailable: " + ex.GetType().Name); }
        return null;
    }
}

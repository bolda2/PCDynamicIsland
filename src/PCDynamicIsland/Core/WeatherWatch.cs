using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace PCDynamicIsland.Core;

/// <summary>What the sky is doing now, for the island's live look: clear, rain, a thunderstorm or a dust storm.</summary>
public enum Sky { Clear, Rain, Storm, Dust }

/// <summary>The sky now and next: rain now (mm in the last quarter hour), minutes until rain starts (null = none in the next two hours),
/// dust in the air (µg/m³) and wind gusts (km/h).</summary>
public sealed record SkyNow(Sky State, double RainNow, int? RainInMinutes, double? Dust, double? Gusts, int Code, string Place, DateTime FetchedUtc);

/// <summary>Rain and dust from Open-Meteo's 15-minute forecast and air-quality data: when to warn and what the island should look like. Pure.</summary>
public static class WeatherWatch
{
    /// <summary>Dust (µg/m³) from which the air counts as a dust storm (khamaseen days go far above), and a lower level that only warns
    /// when the wind is strong too.</summary>
    public const double DustStorm = 300, DustWindy = 150, WindyGusts = 40;

    public static bool IsRainCode(int c) => c is >= 51 and <= 67 or >= 80 and <= 82;
    public static bool IsStormCode(int c) => c is 95 or 96 or 99;

    public static Sky Classify(int code, double rainNow, double? dust, double? gusts)
    {
        if (IsStormCode(code)) return Sky.Storm;
        if (dust >= DustStorm || (dust >= DustWindy && gusts >= WindyGusts)) return Sky.Dust;
        if (rainNow >= 0.1 || IsRainCode(code)) return Sky.Rain;
        return Sky.Clear;
    }

    /// <summary>Minutes until the first quarter hour with at least 0.2 mm of rain in the next two hours (null = dry).</summary>
    public static int? RainIn(IReadOnlyList<DateTime> times, IReadOnlyList<double?> rain, DateTime nowLocal)
    {
        for (int i = 0; i < Math.Min(times.Count, rain.Count); i++)
        {
            if (times[i] < nowLocal.AddMinutes(-14) || times[i] > nowLocal.AddHours(2)) continue;
            if (rain[i] is >= 0.2) return Math.Max(0, (int)Math.Round((times[i] - nowLocal).TotalMinutes));
        }
        return null;
    }

    /// <summary>Reads Open-Meteo's forecast answer (current precipitation, weather code, gusts and the 15-minute precipitation).</summary>
    public static (double RainNow, int Code, double? Gusts, int? RainIn) ParseForecast(string json, DateTime nowLocal)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        double rainNow = 0; int code = -1; double? gusts = null;
        if (root.TryGetProperty("current", out var cur))
        {
            if (cur.TryGetProperty("precipitation", out var p) && p.ValueKind == JsonValueKind.Number) rainNow = p.GetDouble();
            if (cur.TryGetProperty("weather_code", out var w) && w.ValueKind == JsonValueKind.Number) code = w.GetInt32();
            if (cur.TryGetProperty("wind_gusts_10m", out var g) && g.ValueKind == JsonValueKind.Number) gusts = g.GetDouble();
        }
        int? rainIn = null;
        if (root.TryGetProperty("minutely_15", out var m) && m.TryGetProperty("time", out var ts) && m.TryGetProperty("precipitation", out var pr))
        {
            var times = new List<DateTime>(); var vals = new List<double?>();
            foreach (var t in ts.EnumerateArray())
                times.Add(DateTime.TryParse(t.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt) ? dt : DateTime.MinValue);
            foreach (var v in pr.EnumerateArray()) vals.Add(v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null);
            rainIn = RainIn(times, vals, nowLocal);
        }
        return (rainNow, code, gusts, rainIn);
    }

    /// <summary>Dust (µg/m³) now from Open-Meteo's air-quality answer.</summary>
    public static double? ParseDust(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.TryGetProperty("current", out var cur) && cur.TryGetProperty("dust", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetDouble() : null;
    }

    /// <summary>The card to show when the sky changes (null = nothing to say): rain coming, a storm, a dust storm, or the rain over.</summary>
    public static (string Key, string Title, string Subtitle)? Alert(SkyNow? before, SkyNow now)
    {
        var was = before?.State ?? Sky.Clear;
        if (now.State == Sky.Storm && was != Sky.Storm) return ("storm", "Thunderstorm", $"{now.Place} · stay in if you can");
        if (now.State == Sky.Dust && was != Sky.Dust)
            return ("dust", "Dust storm", $"{now.Place} · dust {Math.Round(now.Dust ?? 0)} µg/m³ · close the windows" + (now.Gusts is { } g ? $" · gusts {Math.Round(g)} km/h" : ""));
        if (now.State == Sky.Clear && now.RainInMinutes is int m && m is >= 5 and <= 60 && before?.RainInMinutes == null)
            return ("rainsoon", $"Rain in about {RoundTo5(m)} minutes", $"{now.Place} · take an umbrella if you're going out");
        if (now.State == Sky.Rain && was == Sky.Clear && before?.RainInMinutes == null) return ("rain", "It's raining", now.Place);
        if (now.State == Sky.Clear && was is Sky.Rain or Sky.Storm) return ("rainstop", "The rain has stopped", now.Place);
        if (now.State == Sky.Clear && was == Sky.Dust) return ("duststop", "The dust has settled", now.Place);
        return null;
    }

    private static int RoundTo5(int m) => Math.Max(5, (int)Math.Round(m / 5.0) * 5);
}

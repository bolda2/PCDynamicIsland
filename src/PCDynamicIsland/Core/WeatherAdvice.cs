using System;
using System.Collections.Generic;
using System.Globalization;

namespace PCDynamicIsland.Core;

/// <summary>How the weather feels, from freezing to scorching.</summary>
public enum FeelBand { Freezing, Cold, Cool, Pleasant, Warm, Hot, Scorching }

/// <summary>What the weather card adds: how it really feels, a line on what to wear, a bar (0..1) and its colour.</summary>
public sealed record WeatherAdviceResult(FeelBand Band, string Tip, string Subtitle, double Bar, uint Argb);

/// <summary>
/// The "real" weather: the temperature as it is felt (Open-Meteo's apparent temperature: humidity, wind and sun counted in), and a line
/// on what to wear, in Egyptian Arabic or English. The line says what the weather asks for first, then at most two things worth
/// knowing (rain on the way, dust in the air, a strong wind, a cold night ahead, a heavy humid heat). Pure, so it can be checked.
/// </summary>
public static class WeatherAdvice
{
    public const double Scorching = 42, HotFrom = 36, WarmFrom = 29, PleasantFrom = 21, CoolFrom = 14, ColdFrom = 7;

    public static FeelBand BandOf(double feelsC) =>
        feelsC >= Scorching ? FeelBand.Scorching : feelsC >= HotFrom ? FeelBand.Hot : feelsC >= WarmFrom ? FeelBand.Warm :
        feelsC >= PleasantFrom ? FeelBand.Pleasant : feelsC >= CoolFrom ? FeelBand.Cool : feelsC >= ColdFrom ? FeelBand.Cold : FeelBand.Freezing;

    public static uint ColourOf(FeelBand b) => b switch
    {
        FeelBand.Scorching => 0xFFFF453A,
        FeelBand.Hot => 0xFFFF9F0A,
        FeelBand.Warm => 0xFFFFD60A,
        FeelBand.Pleasant => 0xFF30D158,
        FeelBand.Cool => 0xFF64D2FF,
        FeelBand.Cold => 0xFF0A84FF,
        _ => 0xFF5E5CE6,
    };

    /// <summary>The bar of the card: where the felt temperature sits between -5 and 50 degrees (never empty).</summary>
    public static double BarOf(double feelsC) => Math.Clamp((feelsC + 5) / 55.0, 0.05, 1);

    private static string Base(FeelBand b, bool ar) => (b, ar) switch
    {
        (FeelBand.Scorching, true) => "حر جامد: قطن خفيف وفاتح، ومية معاك، وماتقعدش في الشمس من 12 لـ4.",
        (FeelBand.Hot, true) => "حر: لبس خفيف وفاتح، نضارة شمس ومية معاك.",
        (FeelBand.Warm, true) => "الجو دافي: تيشيرت خفيف يكفي.",
        (FeelBand.Pleasant, true) => "جو حلو: تيشيرت أو قميص.",
        (FeelBand.Cool, true) => "فيه برودة خفيفة: جاكيت خفيف أو بلوفر.",
        (FeelBand.Cold, true) => "برد: جاكيت تقيل أو بلوفر.",
        (_, true) => "برد جامد: بالطو وكوفية.",
        (FeelBand.Scorching, false) => "Scorching: light, pale cotton, water with you, and out of the sun from 12 to 4.",
        (FeelBand.Hot, false) => "Hot: light, pale clothes, sunglasses and water.",
        (FeelBand.Warm, false) => "Warm: a light t-shirt is enough.",
        (FeelBand.Pleasant, false) => "Pleasant: a t-shirt or a shirt.",
        (FeelBand.Cool, false) => "A little cool: a light jacket or a sweater.",
        (FeelBand.Cold, false) => "Cold: a heavy jacket or a sweater.",
        _ => "Freezing: a coat and a scarf.",
    };

    /// <summary>A small picture to start the line: the rain, the dust, or the clothes the weather asks for.</summary>
    public static string Emoji(FeelBand band, bool rain, bool dust) => rain ? "\u2614" : dust ? "\U0001F637" : band switch
    {
        FeelBand.Scorching => "\U0001F975",
        FeelBand.Hot => "\U0001F60E",
        FeelBand.Warm or FeelBand.Pleasant => "\U0001F455",
        FeelBand.Cool or FeelBand.Cold => "\U0001F9E5",
        _ => "\U0001F9E3",
    };

    /// <summary>What to wear for the weather as it is felt, with the things worth knowing added (at most two, most pressing first).</summary>
    public static string Tip(double feelsC, double tempC, int? humidity, double? windKmh, double? gustsKmh, int? rainInMin, bool rainingNow,
        double? dust, double? tonightMinC, bool arabic)
    {
        var band = BandOf(feelsC);
        var more = new List<string>();
        if (rainingNow) more.Add(arabic ? "بتمطر دلوقتي: شمسية وجاكيت ضد الميّه." : "It's raining: an umbrella and a waterproof jacket.");
        else if (rainInMin is > 0 and <= 90)
            more.Add(arabic ? $"هتمطر كمان {rainInMin} دقيقة: خد شمسية." : $"Rain in {rainInMin} minutes: take an umbrella.");
        if (dust is >= WeatherWatch.DustWindy) more.Add(arabic ? "تراب في الجو: كمامة لو عندك حساسية، وسيب الشبابيك مقفولة." : "Dust in the air: a mask if you have allergies, and keep the windows shut.");
        if ((gustsKmh ?? 0) >= WeatherWatch.WindyGusts || (windKmh ?? 0) >= 35) more.Add(arabic ? "الريح جامدة." : "It's windy.");
        if (tonightMinC is { } n && n <= 15 && feelsC >= 24)
            more.Add(arabic ? $"هيبرد بالليل ({Math.Round(n):0}°): خد حاجة خفيفة لو راجع متأخر." : $"It drops to {Math.Round(n):0}° tonight: take something light if you're back late.");
        if (tempC >= 30 && humidity is >= 65 && feelsC - tempC >= 3) more.Add(arabic ? "الرطوبة عالية فبتحسه أسخن من المكتوب." : "The humidity makes it feel hotter than it reads.");
        var tip = Base(band, arabic);
        for (int i = 0; i < Math.Min(2, more.Count); i++) tip += " " + more[i];
        return tip;
    }

    private static string Deg(double c, bool fahrenheit) => $"{Math.Round(fahrenheit ? c * 9 / 5 + 32 : c):0}°";

    /// <summary>"Cairo · Feels like 41° · Humidity 58%". Always in English: numbers and signs between Arabic words and a Latin place name come
    /// out in a scrambled order on a left-to-right line, so only the line on what to wear is in Arabic.</summary>
    public static string Line(string place, double feelsC, int? humidity, bool fahrenheit)
    {
        string s = place + " · Feels like " + Deg(feelsC, fahrenheit);
        if (humidity is { } h) s += " · Humidity " + h.ToString(CultureInfo.InvariantCulture) + "%";
        return s;
    }

    /// <summary>The advice for a weather reading, with what the sky watch knows (rain on the way, dust, gusts); null when nothing feels-like is known.</summary>
    public static WeatherAdviceResult? For(WeatherSnapshot? w, SkyNow? sky, bool fahrenheit, bool arabic)
    {
        if (w == null) return null;
        double feels = w.FeelsC ?? w.TempC;
        var band = BandOf(feels);
        bool rainNow = sky is { RainNow: > 0.05 } || sky?.State is Sky.Rain or Sky.Storm;
        bool soon = sky?.RainInMinutes is > 0 and <= 90;
        string tip = Emoji(band, rainNow || soon, sky?.Dust is >= WeatherWatch.DustWindy) + " " + Tip(feels, w.TempC, w.Humidity, w.WindKmh, sky?.Gusts, sky?.RainInMinutes, rainNow, sky?.Dust, w.TonightMinC, arabic);
        string line = w.FeelsC != null ? Line(w.Place, feels, w.Humidity, fahrenheit) : w.Place;
        return new WeatherAdviceResult(band, tip, line, BarOf(feels), ColourOf(band));
    }

    /// <summary>The morning line, once a day: how hot the day will be as it is felt, and what to wear for it. Null without today's high.</summary>
    public static (string Title, string Subtitle, uint Argb)? Morning(WeatherSnapshot? w, SkyNow? sky, bool fahrenheit, bool arabic)
    {
        if (w?.DayMaxC is not { } max) return null;
        double offset = w.FeelsC is { } f ? f - w.TempC : 0;                                 // what humidity and wind add or take away right now
        double feelsMax = max + Math.Clamp(offset, -6, 8);
        var band = BandOf(feelsMax);
        string title = arabic ? $"صباح الخير — النهارده الإحساس لحد {Deg(feelsMax, fahrenheit)}" : $"Good morning — it will feel like {Deg(feelsMax, fahrenheit)} today";
        string tip = Emoji(band, sky?.RainInMinutes is > 0 and <= 90, sky?.Dust is >= WeatherWatch.DustWindy) + " " + Tip(feelsMax, max, w.Humidity, w.WindKmh, sky?.Gusts, sky?.RainInMinutes, false, sky?.Dust, w.TonightMinC, arabic);
        return (title, tip, ColourOf(band));
    }
}

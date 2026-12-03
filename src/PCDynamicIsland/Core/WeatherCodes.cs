namespace PCDynamicIsland.Core;

/// <summary>WMO weather codes (as returned by Open-Meteo) -> text + a monochrome text-style symbol (fallback) + a key for the coloured vector icons.</summary>
public static class WeatherCodes
{
    public static (string Text, string Icon) Describe(int code, bool isDay) => code switch
    {
        0 => isDay ? ("Clear sky", "\u2600\uFE0E") : ("Clear night", "\u263E\uFE0E"),
        1 => ("Mainly clear", isDay ? "\u2600\uFE0E" : "\u263E\uFE0E"),
        2 => ("Partly cloudy", "\u26C5\uFE0E"),
        3 => ("Overcast", "\u2601\uFE0E"),
        45 or 48 => ("Fog", "\u2630\uFE0E"),
        >= 51 and <= 57 => ("Drizzle", "\u2602\uFE0E"),
        >= 61 and <= 67 => ("Rain", "\u2602\uFE0E"),
        >= 71 and <= 77 => ("Snow", "\u2744\uFE0E"),
        >= 80 and <= 82 => ("Rain showers", "\u2602\uFE0E"),
        85 or 86 => ("Snow showers", "\u2744\uFE0E"),
        >= 95 and <= 99 => ("Thunderstorm", "\u26A1\uFE0E"),
        _ => ("Unknown", "\u2601\uFE0E")
    };

    /// <summary>Key of the coloured vector icon drawn by the island ("wx:sun", "wx:moon", "wx:partly-day", "wx:partly-night", "wx:cloud", "wx:fog", "wx:rain", "wx:snow", "wx:storm").</summary>
    public static string IconKey(int code, bool isDay) => code switch
    {
        0 or 1 => isDay ? "wx:sun" : "wx:moon",
        2 => isDay ? "wx:partly-day" : "wx:partly-night",
        3 => "wx:cloud",
        45 or 48 => "wx:fog",
        >= 51 and <= 67 => "wx:rain",
        >= 71 and <= 77 => "wx:snow",
        >= 80 and <= 82 => "wx:rain",
        85 or 86 => "wx:snow",
        >= 95 and <= 99 => "wx:storm",
        _ => "wx:cloud"
    };
}

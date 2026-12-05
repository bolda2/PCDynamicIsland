using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace PCDynamicIsland.Core;

/// <summary>
/// The rain around you for the next two hours, in quarter hours: a grid of points (Open-Meteo's forecast, which covers Egypt where
/// weather radar doesn't) around your place, and the map tiles under it. Values are mm per quarter hour, frame by frame.
/// </summary>
public sealed record RainMap(double Lat, double Lon, IReadOnlyList<DateTime> Times, float[] Values, string Place,
    IReadOnlyList<(int X, int Y, byte[] Png)> Tiles, bool Demo = false)
{
    public const int Cols = 9, Rows = 7, Zoom = 7;
    public const double HalfLon = 2.0, HalfLat = 1.1;
    public int Frames => Times.Count;
    public float At(int frame, int col, int row) => Values[(frame * Rows + row) * Cols + col];
    public double West => Lon - HalfLon;
    public double East => Lon + HalfLon;
    public double North => Lat + HalfLat;
    public double South => Lat - HalfLat;
}

/// <summary>The grid's query, the answer read back, the radar colours and the one-line verdict. Pure.</summary>
public static class RainMaps
{
    /// <summary>The grid points, row by row from the north: (latitudes, longitudes) for one Open-Meteo request.</summary>
    public static (string Lats, string Lons) Grid(double lat, double lon)
    {
        var la = new List<string>(); var lo = new List<string>();
        for (int r = 0; r < RainMap.Rows; r++)
            for (int c = 0; c < RainMap.Cols; c++)
            {
                la.Add((lat + RainMap.HalfLat - r * 2 * RainMap.HalfLat / (RainMap.Rows - 1)).ToString("0.###", CultureInfo.InvariantCulture));
                lo.Add((lon - RainMap.HalfLon + c * 2 * RainMap.HalfLon / (RainMap.Cols - 1)).ToString("0.###", CultureInfo.InvariantCulture));
            }
        return (string.Join(",", la), string.Join(",", lo));
    }

    /// <summary>Open-Meteo's answer for the grid (an array, one entry per point in the grid's order) -> the map's values.</summary>
    public static RainMap? Parse(string json, double lat, double lon, string place, IReadOnlyList<(int, int, byte[])> tiles)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() != RainMap.Cols * RainMap.Rows) return null;
            List<DateTime>? times = null;
            float[]? values = null;
            int p = 0;
            foreach (var pt in doc.RootElement.EnumerateArray())
            {
                if (!pt.TryGetProperty("minutely_15", out var m) || !m.TryGetProperty("precipitation", out var pr)) return null;
                if (times == null)
                {
                    times = m.GetProperty("time").EnumerateArray().Select(t => DateTime.Parse(t.GetString() ?? "", CultureInfo.InvariantCulture)).ToList();
                    values = new float[times.Count * RainMap.Rows * RainMap.Cols];
                }
                int r = p / RainMap.Cols, c = p % RainMap.Cols, f = 0;
                foreach (var v in pr.EnumerateArray())
                {
                    if (f >= times.Count) break;
                    values![(f * RainMap.Rows + r) * RainMap.Cols + c] = v.ValueKind == JsonValueKind.Number ? (float)v.GetDouble() : 0;
                    f++;
                }
                p++;
            }
            return times == null || values == null ? null : new RainMap(lat, lon, times, values, place, tiles);
        }
        catch (Exception ex) when (ex is JsonException or FormatException or KeyNotFoundException or InvalidOperationException) { return null; }
    }

    /// <summary>The map tiles (zoom 7) that cover the grid: (x, y) pairs.</summary>
    public static List<(int X, int Y)> TilesFor(double lat, double lon)
    {
        var (x0, y0) = TileXY(lat + RainMap.HalfLat, lon - RainMap.HalfLon);
        var (x1, y1) = TileXY(lat - RainMap.HalfLat, lon + RainMap.HalfLon);
        var res = new List<(int, int)>();
        for (int y = (int)Math.Floor(y0); y <= (int)Math.Floor(y1); y++)
            for (int x = (int)Math.Floor(x0); x <= (int)Math.Floor(x1); x++) res.Add((x, y));
        return res;
    }

    /// <summary>
    /// The map picture for one tile: NASA's Earth at Night (the 2012 city lights, a small JPEG, free and without a key, from NASA GIBS).
    /// Note the order in the address: zoom / row (y) / column (x).
    /// </summary>
    public static string TileUrl(int x, int y) =>
        $"https://gibs.earthdata.nasa.gov/wmts/epsg3857/best/VIIRS_CityLights_2012/default/2012-01-01/GoogleMapsCompatible_Level8/{RainMap.Zoom}/{y}/{x}.jpg";

    /// <summary>Web Mercator tile coordinates (fractional) at the map's zoom.</summary>
    public static (double X, double Y) TileXY(double lat, double lon)
    {
        double n = Math.Pow(2, RainMap.Zoom), r = lat * Math.PI / 180;
        return ((lon + 180) / 360 * n, (1 - Math.Log(Math.Tan(r) + 1 / Math.Cos(r)) / Math.PI) / 2 * n);
    }

    /// <summary>Radar colours: light rain pale blue, then blue, yellow, orange, red; dry is transparent.</summary>
    public static uint Color(double mm) => mm switch
    {
        < 0.05 => 0x00000000,
        < 0.3 => 0x7064B5F6,
        < 1.0 => 0xA02E86DE,
        < 2.5 => 0xB81CB55A,
        < 5.0 => 0xC8F5C542,
        < 10 => 0xD2F08A24,
        _ => 0xDCE5484D,
    };

    /// <summary>The headline under the map: is the rain coming your way, passing, around you, or nowhere?</summary>
    public static string Verdict(RainMap m)
    {
        int cc = RainMap.Cols / 2, cr = RainMap.Rows / 2;
        float Here(int f) => m.At(f, cc, cr);
        bool rainingNow = Here(0) >= 0.2;
        int arrives = Enumerable.Range(0, m.Frames).FirstOrDefault(f => Here(f) >= 0.2, -1);
        int stops = rainingNow ? Enumerable.Range(0, m.Frames).FirstOrDefault(f => Here(f) < 0.05, -1) : -1;
        bool around = Enumerable.Range(0, m.Frames).Any(f => Enumerable.Range(0, RainMap.Rows).Any(r => Enumerable.Range(0, RainMap.Cols).Any(c => m.At(f, c, r) >= 0.2)));
        int Mins(int f) => Math.Max(0, (int)Math.Round((m.Times[f] - m.Times[0]).TotalMinutes));
        if (rainingNow) return stops > 0 ? $"Raining on you · easing in about {Mins(stops)} min" : "Raining on you for the next two hours";
        if (arrives > 0) return $"Rain is coming your way · about {Mins(arrives)} min";
        if (around) return "Rain around you, not reaching you in the next two hours";
        return "No rain around you in the next two hours";
    }

    /// <summary>A rain band sweeping in from the west, for trying the map (no network).</summary>
    public static RainMap Demo(double lat, double lon, string place, IReadOnlyList<(int, int, byte[])> tiles)
    {
        var times = Enumerable.Range(0, 8).Select(i => DateTime.Now.Date.AddHours(DateTime.Now.Hour).AddMinutes(15 * i)).ToList();
        var v = new float[times.Count * RainMap.Rows * RainMap.Cols];
        for (int f = 0; f < times.Count; f++)
            for (int r = 0; r < RainMap.Rows; r++)
                for (int c = 0; c < RainMap.Cols; c++)
                {
                    double front = -1.5 + f * 0.75, d = c - front - (r - 3) * 0.35;
                    double band = Math.Exp(-d * d / 2.2) * (r is >= 1 and <= 5 ? 1 : 0.4);
                    v[(f * RainMap.Rows + r) * RainMap.Cols + c] = (float)(band * (c == 5 && r == 3 ? 7 : 3.2));
                }
        return new RainMap(lat, lon, times, v, place, tiles, Demo: true);
    }
}

using System;
using System.Globalization;

namespace PCDynamicIsland.Core;

/// <summary>
/// Dawn (fajr) and sunset (maghrib) for a place and a day, worked out from the sun's position on this PC, with the angle the Egyptian
/// General Authority of Survey uses for fajr (19.5 degrees). Good to about a minute or two; the printed imsakia wins. Pure.
/// </summary>
public static class PrayerTimes
{
    public const double FajrAngle = 19.5, SunsetAngle = 0.833;

    public static (DateTime FajrUtc, DateTime MaghribUtc) For(DateTime date, double latitude, double longitude)
    {
        double jd = Julian(date) - longitude / 360.0;
        double fajr = AngleTime(jd, latitude, FajrAngle, 5, before: true);
        double sunset = AngleTime(jd, latitude, SunsetAngle, 18, before: false);
        var midnight = DateTime.SpecifyKind(date.Date, DateTimeKind.Utc);
        return (midnight.AddHours(fajr - longitude / 15), midnight.AddHours(sunset - longitude / 15));
    }

    private static double Julian(DateTime d)
    {
        int y = d.Year, m = d.Month;
        if (m <= 2) { y--; m += 12; }
        double a = Math.Floor(y / 100.0), b = 2 - a + Math.Floor(a / 4);
        return Math.Floor(365.25 * (y + 4716)) + Math.Floor(30.6001 * (m + 1)) + d.Day + b - 1524.5;
    }

    /// <summary>The sun's declination (degrees) and the equation of time (hours) at a Julian day.</summary>
    private static (double Declination, double Equation) Sun(double jd)
    {
        double days = jd - 2451545.0;
        double g = Fix(357.529 + 0.98560028 * days, 360), q = Fix(280.459 + 0.98564736 * days, 360);
        double l = Fix(q + 1.915 * Sin(g) + 0.020 * Sin(2 * g), 360), e = 23.439 - 0.00000036 * days;
        double ra = Math.Atan2(Cos(e) * Sin(l), Cos(l)) * 180 / Math.PI / 15;
        return (Math.Asin(Sin(e) * Sin(l)) * 180 / Math.PI, q / 15 - Fix(ra, 24));
    }

    /// <summary>The local solar hour at which the sun stands <paramref name="angle"/> degrees below the horizon.</summary>
    private static double AngleTime(double jd, double latitude, double angle, double guess, bool before)
    {
        var (decl, eqt) = Sun(jd + guess / 24);
        double noon = Fix(12 - eqt, 24);
        double cos = (-Sin(angle) - Sin(decl) * Sin(latitude)) / (Cos(decl) * Cos(latitude));
        double span = Math.Acos(Math.Clamp(cos, -1, 1)) * 180 / Math.PI / 15;
        return noon + (before ? -span : span);
    }

    private static double Sin(double deg) => Math.Sin(deg * Math.PI / 180);
    private static double Cos(double deg) => Math.Cos(deg * Math.PI / 180);
    private static double Fix(double v, double mod) { v %= mod; return v < 0 ? v + mod : v; }
}

/// <summary>Which day of Ramadan it is (Umm al-Qura calendar, shifted by -1..+1 days to match the moon sighted here) and what the
/// island says around iftar and suhoor. Pure.</summary>
public static class Ramadan
{
    private static readonly UmAlQuraCalendar Hijri = new();

    /// <summary>1..30 in Ramadan, 0 otherwise.</summary>
    public static int Day(DateTime date, int shift)
    {
        var d = date.Date.AddDays(-Math.Clamp(shift, -2, 2));
        try { return Hijri.GetMonth(d) == 9 ? Hijri.GetDayOfMonth(d) : 0; }
        catch (ArgumentOutOfRangeException) { return 0; }
    }

    /// <summary>Days from today until the next 1st of Ramadan (0 while it is Ramadan, -1 when the calendar can't say).</summary>
    public static int DaysUntil(DateTime today, int shift)
    {
        if (Day(today, shift) > 0) return 0;
        for (int i = 1; i <= 400; i++)
            if (Day(today.AddDays(i), shift) > 0) return i;
        return -1;
    }

    public enum Moment { None, IftarSoon, Iftar, Suhoor, Imsak }

    /// <summary>What is due now. <paramref name="now"/>, <paramref name="fajr"/> and <paramref name="maghrib"/> are on the same clock.
    /// A moment is only announced close to its time: starting the PC late stays quiet.</summary>
    public static Moment Due(DateTime now, DateTime fajr, DateTime maghrib)
    {
        double toIftar = (maghrib - now).TotalMinutes, toFajr = (fajr - now).TotalMinutes;
        if (toIftar is <= 0 and > -4) return Moment.Iftar;
        if (toIftar is > 0 and <= 60) return Moment.IftarSoon;
        if (toFajr is <= 45 and > 40) return Moment.Suhoor;
        if (toFajr is <= 12 and > 7) return Moment.Imsak;
        return Moment.None;
    }
}

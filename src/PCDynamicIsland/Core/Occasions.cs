using System;
using System.Globalization;

namespace PCDynamicIsland.Core;

public enum Occasion { None, Winter, Ramadan, EidFitr, EidAdha, NewYear, ChampionsNight }

/// <summary>Which occasion today is (Hijri dates from the Umm al-Qura calendar; they can differ by a day from the local moon sighting). Pure.</summary>
public static class Occasions
{
    private static readonly UmAlQuraCalendar Hijri = new();

    /// <summary>The occasion now. Eid beats New Year, which beats Ramadan, a Champions League night (a UCL match live in the evening),
    /// then winter (December to February).</summary>
    public static Occasion For(DateTime local, bool championsLive)
    {
        int hm = -1, hd = -1;
        try { hm = Hijri.GetMonth(local); hd = Hijri.GetDayOfMonth(local); } catch (ArgumentOutOfRangeException) { }
        if (hm == 10 && hd <= 3) return Occasion.EidFitr;
        if (hm == 12 && hd is >= 10 and <= 13) return Occasion.EidAdha;
        if ((local.Month == 12 && local.Day == 31 && local.Hour >= 18) || (local.Month == 1 && local.Day == 1)) return Occasion.NewYear;
        if (hm == 9) return Occasion.Ramadan;
        if (championsLive && local.Hour >= 18) return Occasion.ChampionsNight;
        if (local.Month is 12 or 1 or 2) return Occasion.Winter;
        return Occasion.None;
    }

    /// <summary>A greeting card for the big days (winter and match nights only get the moment, no card).</summary>
    public static (string Title, string Subtitle)? Greeting(Occasion o) => o switch
    {
        Occasion.Ramadan => ("Ramadan Kareem", "رمضان كريم"),
        Occasion.EidFitr => ("Eid Mubarak", "عيد فطر مبارك"),
        Occasion.EidAdha => ("Eid Mubarak", "عيد أضحى مبارك"),
        Occasion.NewYear => ("Happy New Year", "كل سنة وانت طيب"),
        _ => null,
    };

    /// <summary>The colour of the occasion's light.</summary>
    public static uint Argb(Occasion o) => o switch
    {
        Occasion.Winter => 0xFFB9E3FF,
        Occasion.Ramadan => 0xFFF5C451,
        Occasion.EidFitr or Occasion.EidAdha => 0xFF4ADE80,
        Occasion.NewYear => 0xFFFFD166,
        Occasion.ChampionsNight => 0xFF8AB4FF,
        _ => 0xFFFFFFFF,
    };

    /// <summary>"Ramadan:2027-02-10": the moment plays once per occasion per day.</summary>
    public static string DayKey(Occasion o, DateTime local) => o + ":" + local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

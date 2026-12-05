using System.Linq;

namespace PCDynamicIsland.Core;

/// <summary>How the match card celebrates a goal; every competition has its own.</summary>
public enum Celebration
{
    /// <summary>Paper confetti from both bottom corners (any league without its own).</summary>
    Confetti,
    /// <summary>Premier League: neon streamers curling up from the corners.</summary>
    Streamers,
    /// <summary>LaLiga: flames and embers rising from the bottom edge.</summary>
    Fire,
    /// <summary>Serie A: silk ribbons flowing across the card.</summary>
    Ribbons,
    /// <summary>Bundesliga: stadium pyro, flares spraying sparks, with smoke.</summary>
    Pyro,
    /// <summary>Ligue 1: lightning bolts and electric sparks.</summary>
    Lightning,
    /// <summary>European club nights: a ring of stars that spins and bursts.</summary>
    Starball,
    /// <summary>African club competitions: rings pulsing to a drum beat, gold falling.</summary>
    Drums,
    /// <summary>Saudi Pro League / Club World Cup: a shower of gold coins.</summary>
    GoldRain,
    /// <summary>International tournaments: fireworks.</summary>
    Fireworks,
    /// <summary>FA Cup: long ticker tape fluttering down.</summary>
    TickerTape,
}

public static class Celebrations
{
    public static Celebration For(string leagueId) => leagueId switch
    {
        "eng.1" => Celebration.Streamers,
        "esp.1" => Celebration.Fire,
        "ita.1" => Celebration.Ribbons,
        "ger.1" => Celebration.Pyro,
        "fra.1" => Celebration.Lightning,
        "uefa.champions" or "uefa.europa" or "uefa.europa.conf" => Celebration.Starball,
        "caf.champions" or "caf.confed" => Celebration.Drums,
        "ksa.1" or "fifa.cwc" => Celebration.GoldRain,
        "fifa.world" or "caf.nations" => Celebration.Fireworks,
        "eng.fa" => Celebration.TickerTape,
        _ => Celebration.Confetti,
    };

    /// <summary>The word on the GOAL banner, in the competition's own language.</summary>
    public static string Word(string leagueId) => leagueId switch
    {
        "esp.1" => "¡GOL!",
        "ita.1" => "GOL!",
        "ger.1" => "TOR!",
        "fra.1" => "BUT!",
        "por.1" => "GOLO!",
        "ksa.1" or "caf.champions" or "caf.confed" or "caf.nations" => "جووول!",
        _ => "GOAL!",
    };

    /// <summary>Arabic text is drawn as one word (its letters join), not letter by letter.</summary>
    public static bool IsArabic(string s) => s.Any(c => c is >= '؀' and <= 'ۿ');
}

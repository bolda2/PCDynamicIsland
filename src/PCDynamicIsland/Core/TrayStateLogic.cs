namespace PCDynamicIsland.Core;

/// <summary>The tray icon's state; its rim is gold (champagne while playing), orange when a battery is low, red when critical, grey when hidden.</summary>
public enum TrayState { Normal, Playing, Warning, Critical, Hidden }

public static class TrayStateLogic
{
    /// <summary>Most urgent state wins: hidden (user / fullscreen) &gt; critical &gt; warning (low battery or a low wireless device) &gt; playing &gt; normal.</summary>
    public static TrayState Resolve(bool hidden, BatterySnapshot? battery, int lowPercent, bool deviceLow, bool playing)
    {
        if (hidden) return TrayState.Hidden;
        if (battery is { HasBattery: true, PluggedIn: false })
        {
            int crit = System.Math.Max(3, lowPercent / 2);
            if (battery.Percent <= crit) return TrayState.Critical;
            if (battery.Percent <= lowPercent) return TrayState.Warning;
        }
        if (deviceLow) return TrayState.Warning;
        return playing ? TrayState.Playing : TrayState.Normal;
    }

    /// <summary>ARGB accent colour per state (0xAARRGGBB).</summary>
    public static uint Argb(TrayState s) => s switch
    {
        TrayState.Playing => 0xFFF7DE95, TrayState.Warning => 0xFFFF7A1A, TrayState.Critical => 0xFFFF453A,
        TrayState.Hidden => 0xFF8E8E93, _ => 0xFFE5BE62
    };

    public static string Tooltip(TrayState s) => s switch
    {
        TrayState.Playing => "PC Dynamic Island - playing",
        TrayState.Warning => "PC Dynamic Island - low battery warning",
        TrayState.Critical => "PC Dynamic Island - battery critical",
        TrayState.Hidden => "PC Dynamic Island - hidden",
        _ => "PC Dynamic Island"
    };
}

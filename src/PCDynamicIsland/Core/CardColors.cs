namespace PCDynamicIsland.Core;

/// <summary>
/// Each kind of card has its own colour: the icon tile is tinted with it, a soft glow of it sits behind the tile, and progress bars use
/// it. One palette, tuned to sit together on the dark card (similar brightness, no neon). A card's own tint (an alert) wins. Pure data.
/// </summary>
public static class CardColors
{
    public static uint For(IslandKind k) => k switch
    {
        IslandKind.Weather => 0xFF5AC8FA,
        IslandKind.Battery or IslandKind.MouseBattery or IslandKind.HeadsetBattery or IslandKind.Device => 0xFF34D399,
        IslandKind.Network => 0xFF4C9DFF,
        IslandKind.SystemStats => 0xFF2DD4BF,
        IslandKind.GpuStats => 0xFFB57BFF,
        IslandKind.Thermal => 0xFFFF7A45,
        IslandKind.Calendar => 0xFFFF5C7A,
        IslandKind.Clipboard => 0xFFFFB547,
        IslandKind.Focus => 0xFF7C8CFF,
        IslandKind.Timer => 0xFFFF9F43,
        IslandKind.Brightness => 0xFFFFD45C,
        IslandKind.Launcher => 0xFF8E9BFF,
        IslandKind.Update => 0xFF4C9DFF,
        IslandKind.Shelf => 0xFFFFA94D,
        IslandKind.History => 0xFFB8BCC8,
        IslandKind.Discord => 0xFF7983F5,
        IslandKind.Summary => 0xFF8B7CF6,
        IslandKind.Football => 0xFF34D399,
        _ => 0,
    };

    /// <summary>
    /// A team's or competition's colour made bright enough to read as a thin line on the dark card: dark colours (France's navy,
    /// Juventus' black) move toward white, the darker the more; bright ones stay as they are.
    /// </summary>
    public static uint Line(uint argb)
    {
        double lum = (0.2126 * ((argb >> 16) & 0xFF) + 0.7152 * ((argb >> 8) & 0xFF) + 0.0722 * (argb & 0xFF)) / 255;
        return lum >= 0.32 ? 0xFF000000 | argb : Light(argb, (0.32 - lum) / 0.32 * 0.55);
    }

    /// <summary>The colour mixed toward white (for a glyph on its own tinted tile).</summary>
    public static uint Light(uint argb, double t)
    {
        byte M(int shift) => (byte)(((argb >> shift) & 0xFF) + (255 - ((argb >> shift) & 0xFF)) * t);
        return 0xFF000000 | ((uint)M(16) << 16) | ((uint)M(8) << 8) | M(0);
    }
}

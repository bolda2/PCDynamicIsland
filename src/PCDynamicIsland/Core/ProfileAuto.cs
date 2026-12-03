using System;

namespace PCDynamicIsland.Core;

public sealed record AutoProfileInputs(bool Enabled, bool Fullscreen, BatterySnapshot? Battery, int LowPercent, string Active);

/// <summary>What the caller must do: Switch to <see cref="Target"/> (after saving a restore point when <see cref="SaveRestorePoint"/>), and for a
/// restore set the active-profile label back to <see cref="PriorActive"/>.</summary>
public sealed record AutoProfileAction(string Target, bool SaveRestorePoint, bool IsRestore, string PriorActive);

/// <summary>
/// Automatic profile switching: fullscreen game/app -> "Gaming"; on battery at/below the adaptive low threshold -> "Battery saver" (leaves 5 points
/// above it, or when plugged in). Before the first automatic switch the CURRENT settings are saved as a restore point and put back when the
/// condition ends, so unsaved manual changes are not lost. State lives in memory only: if the app quits while a profile is auto-applied, the
/// applied profile stays active on the next start. Pure logic - no I/O.
/// </summary>
public sealed class AutoProfileSwitcher
{
    public const string RestorePoint = "Auto-restore point";
    private string? _applied;       // profile the engine switched to, null = engine idle
    private string _prior = "";

    public string? Applied => _applied;

    public AutoProfileAction? Evaluate(AutoProfileInputs i)
    {
        string? want = null;
        if (i.Enabled)
        {
            if (i.Fullscreen) want = ProfileLogic.GamingProfile;
            else if (i.Battery is { HasBattery: true, PluggedIn: false } b &&
                     (b.Percent <= i.LowPercent || (_applied == ProfileLogic.BatterySaverProfile && b.Percent <= i.LowPercent + 5)))
                want = ProfileLogic.BatterySaverProfile;
        }
        if (want == null)
        {
            if (_applied == null) return null;
            var prior = _prior; _applied = null; _prior = "";
            return new AutoProfileAction(RestorePoint, false, true, prior);
        }
        if (string.Equals(_applied, want, StringComparison.Ordinal)) return null;
        bool first = _applied == null;
        if (first) _prior = i.Active;
        _applied = want;
        return new AutoProfileAction(want, first, false, _prior);
    }
}

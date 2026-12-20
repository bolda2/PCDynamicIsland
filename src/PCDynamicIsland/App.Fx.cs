using System;
using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Threading;
using PCDynamicIsland.Core;
using PCDynamicIsland.Views;

namespace PCDynamicIsland;

/// <summary>The effects that leave the island: veins across the screen for my team's goal, gold dust when something finishes.</summary>
public sealed partial class App
{
    private readonly List<string> _fxDone = new();       // cards that had their effect (a filled-in scorer doesn't set it off again)

    /// <summary>Something that finished (a download, a timer, a focus session): worth a burst of gold.</summary>
    internal static bool FinishedSomething(IslandRequest r) =>
        r.Key.StartsWith("dl:", StringComparison.Ordinal) || r.Key.StartsWith("n:timer|", StringComparison.Ordinal)
        || r.Key.StartsWith("n:focus|Focus session complete", StringComparison.Ordinal);

    /// <summary>Over the screen only when nothing is in the way: no game, no fullscreen app, the effects not reduced for the PC's sake.</summary>
    private bool ScreenIsFree => !_gameLite && !_studio && _games.Current == null && _fs?.IsFullscreen != true && !_softwareRendering
        && (!_island.EffectsReduced || _island.ReducedOnlyForIdle);

    private void OnCardShown(IslandRequest r)
    {
        bool mineScored = _s.ScreenVeins && r.Match is { Kind: MatchViewKind.Goal, Tag: "mine", Goal: not null, Match: not null };
        bool finished = _s.GoldDust && FinishedSomething(r);
        if ((!mineScored && !finished) || _fxDone.Contains(r.Key) || !ScreenIsFree) return;
        _fxDone.Add(r.Key);
        if (_fxDone.Count > 40) _fxDone.RemoveAt(0);
        // once the island has opened (and, for a goal, as the ball lands in the score bug)
        After(mineScored ? 0.55 : 0.4, () =>
        {
            if (!ScreenIsFree || _island.ScreenSpot() is not { } spot) return;
            if (mineScored && r.Match is { Goal: { } g, Match: { } m })
                ScreenFx.Veins(spot.Screen, spot.Pill, Argb(VeinGlowPlan.GoalArgb(g.ForHome ? m.HomeArgb : m.AwayArgb)));
            else ScreenFx.Dust(spot.Screen, spot.Pill);
        });
    }

    private static Color Argb(uint c) => Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c);

    // While a film is recorded every frame is drawn on the UI thread, and a background-priority timer may wait seconds for its turn.
    private static DispatcherPriority _afterPriority = DispatcherPriority.Background;

    private static void After(double seconds, Action a)
    {
        var t = new DispatcherTimer(_afterPriority) { Interval = TimeSpan.FromSeconds(seconds) };
        t.Tick += (_, _) => { t.Stop(); a(); };
        t.Start();
    }

    /// <summary>Terminal preview (<c>--widget screen-veins</c> / <c>dust</c>).</summary>
    private void DemoScreenFx(string which)
    {
        if (_island.ScreenSpot() is not { } spot) return;
        if (which == "dust") ScreenFx.Dust(spot.Screen, spot.Pill);
        else ScreenFx.Veins(spot.Screen, spot.Pill, Argb(0xFFC8102E));
    }
}

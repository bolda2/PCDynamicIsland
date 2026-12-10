using System;
using System.Windows;
using System.Windows.Threading;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>
/// With click-through on, the mouse goes straight through the island. Resting it there for a moment opens the island and lets you
/// click it (your games, a card's buttons, a right click); moving away puts it back as it was.
/// </summary>
public partial class IslandWindow
{
    private readonly PeekGesture _peek = new();
    private DispatcherTimer? _peekTimer;
    private bool _peekOpenedPlayer;

    private void SetUpPeek()
    {
        if (!_s.ClickThrough)
        {
            if (_peek.Open) EndPeek();
            _peekTimer?.Stop();
            return;
        }
        if (_peekTimer == null)
        {
            _peekTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(120) };
            _peekTimer.Tick += (_, _) => PeekTick();
        }
        _peekTimer.Start();
    }

    private void PeekTick()
    {
        if (!_s.ClickThrough || !IsVisible || _hwnd == IntPtr.Zero) { if (_peek.Open) EndPeek(); return; }
        var (x, y) = NativeMethods.CursorPos();
        bool over;
        try
        {
            // away from its place: the tab (or the corner light) is the place to rest on; the island itself is outside this window, over the next monitor
            bool zone = AwayMode && DateTime.UtcNow - _tuckedAt > TimeSpan.FromSeconds(1.5) && (Under(DockZone, x, y) || (CornerOn && Under(DockZone2, x, y)));
            over = AwayMode ? (_dockOut && (Under(Pill, x, y) || (_splitShown && Under(MatchIsland, x, y)))) || zone
                            : Under(Pill, x, y) || (_splitShown && Under(MatchIsland, x, y));
        }
        catch (InvalidOperationException) { return; }
        bool button = NativeMethods.KeyDown(0x01) || NativeMethods.KeyDown(0x02);
        // a look every 40 ms while the mouse is over the island (a click is short), every 120 ms otherwise
        double want = over || _side.Tucked ? 40 : 120;
        if (_peekTimer!.Interval.TotalMilliseconds != want) _peekTimer.Interval = TimeSpan.FromMilliseconds(want);
        SidestepTick(x, y, over, button);
        switch (_peek.Tick(DateTime.UtcNow, over, x, y, button))
        {
            case PeekGesture.Step.Open: BeginPeek(); break;
            case PeekGesture.Step.Close: EndPeek(); break;
        }
    }

    /// <summary><c>--widget where</c>: the island's centre in screen pixels and whether the mouse goes through it, to the log.</summary>
    public void LogWhere()
    {
        var c = Pill.PointToScreen(new Point(Pill.ActualWidth / 2, Pill.ActualHeight / 2));
        Logger.Info($"Island centre {(int)c.X},{(int)c.Y} through={NativeMethods.IsClickThrough(_hwnd)} mode={_mode}");
    }

    private static bool Under(FrameworkElement e, int x, int y)
    {
        Point a = e.PointToScreen(new Point(-4, -4)), b = e.PointToScreen(new Point(e.ActualWidth + 4, e.ActualHeight + 4));
        return x >= Math.Min(a.X, b.X) && x <= Math.Max(a.X, b.X) && y >= Math.Min(a.Y, b.Y) && y <= Math.Max(a.Y, b.Y);
    }

    private void BeginPeek()
    {
        NativeMethods.SetClickThrough(_hwnd, false);
        _hovering = true;
        HoverLift(true);
        if (AwayMode && !_dockOut) { SetDock(true); return; }          // the tab was rested on: the island slides out (a click then opens it)
        UpdateIdleVisibility();                       // shows it even when it was hidden for being idle
        Manager?.HoverEnter();
        // a resting island opens its player (with the games row); a card already up just becomes clickable
        _peekOpenedPlayer = _mode is IslandMode.Compact or IslandMode.Glance;
        if (_peekOpenedPlayer) Manager?.ClickToggle();
    }

    private void EndPeek()
    {
        _peek.Reset();
        NativeMethods.SetClickThrough(_hwnd, _s.ClickThrough);
        _hovering = false;
        HoverLift(false);
        Manager?.HoverLeave();
        if (_peekOpenedPlayer && _mode == IslandMode.Media) { Manager?.Show(null, false); Collapse(); }
        _peekOpenedPlayer = false;
        UpdateIdleVisibility();
        if (AwayMode && _mode == IslandMode.Compact) DockLater(0.9);
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using PCDynamicIsland.Core;
using PCDynamicIsland.Modules;
using PCDynamicIsland.Views;
using Screen = System.Windows.Forms.Screen;

namespace PCDynamicIsland;

/// <summary>Two screens: a fullscreen game keeps the mouse, and the screen nobody looks at goes dark.</summary>
public sealed partial class App
{
    private sealed class Dozing
    {
        public ScreenSleeper Sleeper = new(DateTime.UtcNow);
        public SleepVeil? Veil;
        public byte[]? Picture;
    }

    private readonly DispatcherTimer _screenTick = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly Dictionary<string, Dozing> _dozing = new();
    private bool _clipped, _letGo, _frontIsGame;
    private uint _frontPid;
    private int _screenTicks;

    private void InitScreens()
    {
        _screenTick.Tick += (_, _) =>
        {
            _screenTicks++;
            try { GuardMouse(); WatchScreens(); }
            catch (Exception ex) { Logger.Info("Screens: " + ex.GetType().Name); }
        };
        _screenTick.Start();
        _island.MouseLockHotkey += ToggleMouseLock;
        _bus.Subscribe<GameEnded>(_ => UI(() => { _letGo = false; FreeMouse(); }));
    }

    // ------------------------------------------------------------------ the mouse stays on the game's screen
    private void GuardMouse()
    {
        var screens = Screen.AllScreens;
        if (!_s.MouseLock || screens.Length < 2) { FreeMouse(); return; }
        var front = NativeMethods.GetForegroundWindow();
        NativeMethods.GetWindowThreadProcessId(front, out uint pid);
        if (pid != _frontPid) { _frontPid = pid; _frontIsGame = pid != 0 && pid != (uint)Environment.ProcessId && IsGameProcess(pid); }
        if (!CursorGuard.Wanted(true, screens.Length, _frontIsGame, _frontIsGame && FullscreenDetector.FrontFillsScreen(), _letGo)) { FreeMouse(); return; }
        var b = Screen.FromHandle(front).Bounds;
        if (!NativeMethods.GetClipCursor(out var now)) return;
        if (!CursorGuard.Leaks(new PixelBox(now.Left, now.Top, now.Right, now.Bottom), new PixelBox(b.Left, b.Top, b.Right, b.Bottom))) return;
        var r = new NativeMethods.RECT { Left = b.Left, Top = b.Top, Right = b.Right, Bottom = b.Bottom };
        if (!NativeMethods.ClipCursor(ref r)) return;
        _clipped = true;
        if (!_s.MouseLockTold)
        {
            _s.MouseLockTold = true; _s.Commit();
            AlertOverGame(MouseCard(true, "Ctrl+Alt+L يفكه في أي وقت"));
        }
    }

    private bool IsGameProcess(uint pid)
    {
        if (Awareness.IsGame(ScreenProbe.ProcessName(pid))) return true;
        string path = ScreenProbe.ProgramPath(pid);
        return path.Length > 0 && GameLibrary.Owns(Library, path);
    }

    /// <summary>Lets the mouse go, only if it was this app that held it.</summary>
    private void FreeMouse()
    {
        if (!_clipped) return;
        NativeMethods.FreeCursor(IntPtr.Zero);
        _clipped = false;
    }

    private void ToggleMouseLock()
    {
        _letGo = !_letGo;
        if (_letGo) FreeMouse();
        AlertOverGame(MouseCard(!_letGo, _letGo ? "روح للشاشة التانية براحتك. Ctrl+Alt+L يرجّعه" : "أول ما اللعبة تملا الشاشة يفضل عليها"));
    }

    private static IslandRequest MouseCard(bool held, string sub) =>
        new(IslandKind.Notification, 3, "mouse:" + held + DateTime.Now.Ticks, 4, held ? "الماوس محبوس على شاشة اللعبة" : "الماوس حر", sub,
            Glyph: held ? "" : "", Rtl: true, Tint: Color.FromRgb(0xF2, 0xCE, 0x6B));

    // ------------------------------------------------------------------ the second screen dozes
    private void WatchScreens()
    {
        var screens = Screen.AllScreens;
        if (!_s.ScreenSleep || screens.Length < 2 || _studio) { WakeScreens(); return; }
        var island = Screen.FromHandle(new WindowInteropHelper(_island).Handle).DeviceName;
        var (cx, cy) = NativeMethods.CursorPos();
        var front = NativeMethods.GetForegroundWindow();
        bool typing = NativeMethods.IdleSeconds() < 60 && front != IntPtr.Zero && front != NativeMethods.GetShellWindow();
        string frontScreen = typing ? Screen.FromHandle(front).DeviceName : "";
        var after = TimeSpan.FromMinutes(Math.Clamp(_s.ScreenSleepMinutes, 1, 120));
        var now = DateTime.UtcNow;
        bool look = _screenTicks % 20 == 0;                 // every 5 s: is something moving there?
        var live = new HashSet<string>();
        foreach (var screen in screens)
        {
            if (screen.Primary || screen.DeviceName == island) continue;
            live.Add(screen.DeviceName);
            if (!_dozing.TryGetValue(screen.DeviceName, out var d)) _dozing[screen.DeviceName] = d = new Dozing();
            bool used = screen.Bounds.Contains(cx, cy) || screen.DeviceName == frontScreen || OwnWindowOn(screen);
            if (!used && look && (d.Veil == null || d.Veil.SeeThrough))
            {
                var picture = ScreenProbe.Thumbnail(screen.Bounds);
                used = ScreenSleeper.Moved(d.Picture, picture);
                d.Picture = picture;
                // a film that can't be seen (protected video) is still a film: sound playing and a player on that screen
                if (!used && _playing) used = ScreenProbe.ProgramsOn(screen.Bounds).Any(ScreenSleeper.IsViewer);
            }
            if (!d.Sleeper.Tick(now, used, after)) continue;
            if (d.Sleeper.Asleep) { d.Veil = new SleepVeil(screen.Bounds); d.Veil.Fall(); Logger.Info("Second screen asleep"); }
            else { d.Veil?.Lift(); d.Veil = null; d.Picture = null; }
        }
        foreach (var gone in _dozing.Keys.Where(k => !live.Contains(k)).ToList()) { _dozing[gone].Veil?.Close(); _dozing.Remove(gone); }
    }

    private void WakeScreens()
    {
        if (_dozing.Count == 0) return;
        foreach (var d in _dozing.Values) d.Veil?.Close();
        _dozing.Clear();
    }

    /// <summary><c>--widget sleep-demo</c>: dims the second screen for three seconds, and notes in the log whether a screen capture
    /// still sees what is under the dark (that is what lets a film wake it).</summary>
    private void DemoSleep()
    {
        var screen = Screen.AllScreens.FirstOrDefault(s => !s.Primary);
        if (screen == null) { Logger.Info("Sleep demo: only one screen"); return; }
        var before = ScreenProbe.Thumbnail(screen.Bounds);
        var veil = new SleepVeil(screen.Bounds);
        veil.Fall();
        After(2.9, () =>
        {
            var under = ScreenProbe.Thumbnail(screen.Bounds);
            double Average(byte[]? p) => p == null ? -1 : p.Average(b => (double)b);
            Logger.Info($"Sleep demo: see-through={veil.SeeThrough} brightness before={Average(before):0} under={Average(under):0}");
            veil.Lift();
        });
    }

    /// <summary>The game dashboard or the match room is up on that screen: it stays awake.</summary>
    private bool OwnWindowOn(Screen screen)
    {
        foreach (var w in new System.Windows.Window?[] { _dash, _room })
            if (w != null && Screen.FromHandle(new WindowInteropHelper(w).Handle).DeviceName == screen.DeviceName) return true;
        return false;
    }
}

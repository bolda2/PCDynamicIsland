using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using System.Windows.Threading;
using PCDynamicIsland.Core;
using PCDynamicIsland.Modules;
using PCDynamicIsland.Views;
using Screen = System.Windows.Forms.Screen;

namespace PCDynamicIsland;

/// <summary>Two screens: a fullscreen game keeps the mouse on its own screen.</summary>
public sealed partial class App
{
    private readonly DispatcherTimer _screenTick = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
    private bool _clipped, _letGo, _frontIsGame;
    private uint _frontPid;

    private void InitScreens()
    {
        _screenTick.Tick += (_, _) =>
        {
            try { GuardMouse(); }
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
}

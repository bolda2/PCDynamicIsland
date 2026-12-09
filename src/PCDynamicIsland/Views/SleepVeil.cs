using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PCDynamicIsland.Views;

/// <summary>
/// The dark over a dozing second screen: fades in slowly, lifts at once. Clicks go through it and it never takes the keyboard.
/// A plain Windows form (not a WPF window) so that screen captures can be told to look through it: that is how a film starting
/// underneath wakes the screen.
/// </summary>
public sealed class SleepVeil : Form
{
    private const int WsExTransparent = 0x20, WsExToolWindow = 0x80, WsExLayered = 0x80000, WsExTopmost = 0x8, WsExNoActivate = 0x08000000;
    private const double Dark = 0.94;
    private readonly Timer _fade = new() { Interval = 40 };
    private double _target;

    /// <summary>Screen captures see through the veil (Windows 10 2004 and later).</summary>
    public bool SeeThrough { get; private set; }

    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);

    public SleepVeil(System.Drawing.Rectangle screen)
    {
        FormBorderStyle = FormBorderStyle.None;
        BackColor = System.Drawing.Color.Black;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        Bounds = screen;
        Opacity = 0;
        _fade.Tick += (_, _) => Step();
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ExStyle |= WsExTransparent | WsExToolWindow | WsExLayered | WsExTopmost | WsExNoActivate;
            return p;
        }
    }

    public void Fall()
    {
        Show();
        SeeThrough = SetWindowDisplayAffinity(Handle, 0x11);      // WDA_EXCLUDEFROMCAPTURE
        _target = Dark;
        _fade.Start();
    }

    public void Lift()
    {
        _target = 0;
        _fade.Start();
    }

    private void Step()
    {
        // down slowly (about 2.5 s), up in a blink
        double next = _target > Opacity ? Math.Min(_target, Opacity + 0.015) : Math.Max(_target, Opacity - 0.25);
        Opacity = next;
        if (Math.Abs(next - _target) > 0.001) return;
        _fade.Stop();
        if (_target == 0) Close();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _fade.Dispose();
        base.Dispose(disposing);
    }
}

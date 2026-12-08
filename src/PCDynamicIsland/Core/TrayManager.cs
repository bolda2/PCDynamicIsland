using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PCDynamicIsland.Core;

/// <summary>System-tray icon + menu (WinForms NotifyIcon). The icon is drawn at runtime, so no .ico asset is needed.</summary>
public sealed class TrayManager : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _startItem, _hideItem, _gameItem, _clickItem;
    private readonly IntPtr _hIcon;
    private readonly System.Collections.Generic.Dictionary<TrayState, (Icon Icon, IntPtr Handle)> _stateIcons = new();
    private TrayState _state = TrayState.Normal;
    private bool _coloured;
    private readonly Icon? _exeIcon;   // the app icon embedded in the .exe (falls back to the drawn icon)
    private readonly ContextMenuStrip _menu;
    private string _themeName = "";

    /// <summary>Paints the menu in the Settings theme (Sand, Ember, Aurora Glass, Midnight).</summary>
    public void ApplyTheme(UiPalette p)
    {
        if (p.Name == _themeName) return;
        _themeName = p.Name;
        TrayTheme.Apply(_menu, p);
    }

    public TrayManager(AppSettings s, Action openSettings, Action<bool> setUserHidden, Action exit, Action<string>? widgetCommand = null,
                       Func<System.Collections.Generic.IReadOnlyList<string>>? listProfiles = null, Func<string>? activeProfile = null, Action<string>? switchProfile = null,
                       Func<System.Collections.Generic.IReadOnlyList<LauncherItem>>? launcherItems = null, Action<LauncherItem>? launch = null)
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = new GraphicsPath();
            var r = new Rectangle(2, 10, 28, 12);
            int d = r.Height;
            path.AddArc(r.X, r.Y, d, d, 90, 180);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 180);
            path.CloseFigure();
            g.FillPath(Brushes.Black, path);
            using var pen = new Pen(Color.FromArgb(255, 90, 200, 250), 2);
            g.DrawPath(pen, path);
        }
        _hIcon = bmp.GetHicon();
        try { var exe = Environment.ProcessPath; if (!string.IsNullOrEmpty(exe)) _exeIcon = Icon.ExtractAssociatedIcon(exe); }
        catch { _exeIcon = null; }

        var menu = new ContextMenuStrip();
        _menu = menu;
        menu.Items.Add(new ToolStripMenuItem("Settings…", null, (_, _) => openSettings()) { Tag = "" });
        _hideItem = new ToolStripMenuItem("Hide island") { CheckOnClick = true, Tag = "" };
        _hideItem.CheckedChanged += (_, _) => setUserHidden(_hideItem.Checked);
        menu.Items.Add(_hideItem);
        _startItem = new ToolStripMenuItem("Start with Windows") { Checked = s.StartWithWindows, CheckOnClick = true, Tag = "" };
        _startItem.Click += (_, _) => { s.StartWithWindows = _startItem.Checked; s.Commit(); };
        menu.Items.Add(_startItem);
        _gameItem = new ToolStripMenuItem("Hide during fullscreen games") { Checked = s.HideInFullscreen, CheckOnClick = true, Tag = "" };
        _gameItem.Click += (_, _) => { s.HideInFullscreen = _gameItem.Checked; s.Commit(); };
        menu.Items.Add(_gameItem);
        _clickItem = new ToolStripMenuItem("Click-through (island not clickable)") { Checked = s.ClickThrough, CheckOnClick = true, Tag = "" };
        _clickItem.Click += (_, _) => { s.ClickThrough = _clickItem.Checked; s.Commit(); };
        menu.Items.Add(_clickItem);

        if (widgetCommand != null)
        {
            menu.Items.Add(new ToolStripSeparator());
            var widgets = new ToolStripMenuItem("Widgets") { Tag = "" };
            foreach (var (label, cmd) in new[] { ("Battery", "battery"), ("Network speed", "network"), ("Weather", "weather"),
                                                 ("Clipboard", "clipboard"), ("Focus timer", "focus"),
                                                 ("System (CPU / RAM)", "system"), ("Notification history", "history"),
                                                 ("GPU", "gpu"), ("Brightness", "brightness"), ("App launcher", "launcher"), ("Updates", "update"), ("Mouse battery", "mouse"), ("Headphones battery", "headset"),
                                                 ("Next meeting", "calendar"), ("File shelf", "shelf"), ("Quick timer", "timer"),
                                                 ("Live football", "football"), ("League table", "table"), ("Temperatures", "thermal"), ("Discord voice", "discord"), ("Today's summary", "summary"), ("Quick note / reminder (Ctrl+Alt+N)", "note"), ("My notes", "notes"), ("Preview all effects", "fx-demo"), ("Preview island skins", "skins"), ("My team", "team"), ("My score predictions", "predictions"), ("What if: the table", "league-sim"), ("Season race", "league-race"), ("Weekly doctor now", "doctor"), ("Game dashboard (second screen)", "dashboard"), ("Sum up the article (Ctrl+Alt+S)", "summarize"), ("Free memory for gaming", "freeram"), ("Who's using the internet", "netuse") })
                widgets.DropDownItems.Add(label, null, (_, _) => widgetCommand(cmd));
            widgets.DropDownItems.Add(new ToolStripSeparator());
            widgets.DropDownItems.Add("Focus: start / pause", null, (_, _) => widgetCommand("focus-toggle"));
            widgets.DropDownItems.Add("Run performance diagnostics", null, (_, _) => widgetCommand("perf"));
            widgets.DropDownItems.Add("Focus: reset", null, (_, _) => widgetCommand("focus-reset"));
            menu.Items.Add(widgets);
            var timer = new ToolStripMenuItem("Timer") { Tag = "" };
            foreach (var m in new[] { 1, 3, 5, 10, 15, 25, 45, 60 })
                timer.DropDownItems.Add($"{m} min", null, (_, _) => widgetCommand("timer-" + m + "m"));
            timer.DropDownItems.Add(new ToolStripSeparator());
            timer.DropDownItems.Add("Stop", null, (_, _) => widgetCommand("timer-stop"));
            menu.Items.Add(timer);
            menu.Items.Add(new ToolStripMenuItem("Control center", null, (_, _) => widgetCommand("control")) { Tag = "" });
            menu.Items.Add(new ToolStripMenuItem("Ask your PC  اسأل جهازك (Ctrl+Alt+Q)", null, (_, _) => widgetCommand("ask")) { Tag = "" });
            menu.Items.Add(new ToolStripMenuItem("New look ✨", null, (_, _) => widgetCommand("look-next")) { Tag = "" });
        }
        if (listProfiles != null && switchProfile != null)
        {
            var profiles = new ToolStripMenuItem("Profiles") { Tag = "" };
            profiles.DropDownOpening += (_, _) =>
            {
                profiles.DropDownItems.Clear();
                string active = activeProfile?.Invoke() ?? "";
                foreach (var name in listProfiles())
                {
                    var n = name;
                    profiles.DropDownItems.Add(new ToolStripMenuItem(n, null, (_, _) => switchProfile(n)) { Checked = string.Equals(n, active, StringComparison.OrdinalIgnoreCase) });
                }
            };
            profiles.DropDownItems.Add("(loading)");
            menu.Items.Add(profiles);
        }
        if (launcherItems != null && launch != null)
        {
            var launcher = new ToolStripMenuItem("Launcher") { Tag = "" };
            launcher.DropDownOpening += (_, _) =>
            {
                launcher.DropDownItems.Clear();
                var items = launcherItems();
                if (items.Count == 0) launcher.DropDownItems.Add(new ToolStripMenuItem("No apps configured (Settings > App launcher)") { Enabled = false });
                foreach (var it in items) { var x = it; launcher.DropDownItems.Add(x.Name, null, (_, _) => launch(x)); }
            };
            launcher.DropDownItems.Add("(loading)");
            menu.Items.Add(launcher);
        }
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Open log folder", null, (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo(Logger.Dir) { UseShellExecute = true }); } catch { }
        }) { Tag = "" });
        menu.Items.Add(new ToolStripMenuItem("Exit", null, (_, _) => exit()) { Tag = "", Name = "exit" });


        _icon = new NotifyIcon
        {
            Icon = _exeIcon ?? Icon.FromHandle(_hIcon),
            Text = "PC Dynamic Island",
            ContextMenuStrip = menu,
            Visible = s.ShowTrayIcon
        };
        _icon.DoubleClick += (_, _) => openSettings();
    }

    /// <summary>Draws the pill icon in the state's accent colour (cached per state). With <paramref name="coloured"/> false the plain app icon is used.</summary>
    private static (Icon, IntPtr) RenderState(TrayState st)
    {
        var c = Color.FromArgb(unchecked((int)TrayStateLogic.Argb(st)));
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = new GraphicsPath();
            var r = new Rectangle(2, 9, 28, 14);
            int d = r.Height;
            path.AddArc(r.X, r.Y, d, d, 90, 180);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 180);
            path.CloseFigure();
            g.FillPath(Brushes.Black, path);
            using var pen = new Pen(c, 2.4f);
            g.DrawPath(pen, path);
            using var dot = new SolidBrush(c);
            g.FillEllipse(dot, 20, 13, 6, 6);          // camera-dot of the island, in the state colour
        }
        IntPtr h = bmp.GetHicon();
        return (Icon.FromHandle(h), h);
    }

    /// <summary>Applies the resolved tray state (icon colour + tooltip). Does nothing when nothing changed.</summary>
    public void SetState(TrayState st, bool coloured)
    {
        if (st == _state && coloured == _coloured) return;
        _state = st; _coloured = coloured;
        if (coloured)
        {
            if (!_stateIcons.TryGetValue(st, out var e)) _stateIcons[st] = e = RenderState(st);
            _icon.Icon = e.Icon;
        }
        else _icon.Icon = _exeIcon ?? Icon.FromHandle(_hIcon);
        _icon.Text = TrayStateLogic.Tooltip(st);
    }

    public void Sync(AppSettings s)
    {
        ApplyTheme(UiThemes.Resolve(s.SettingsTheme, UiThemes.WindowsLight()));
        _icon.Visible = s.ShowTrayIcon;
        _startItem.Checked = s.StartWithWindows;
        _gameItem.Checked = s.HideInFullscreen;
        _clickItem.Checked = s.ClickThrough;
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _exeIcon?.Dispose();
        foreach (var e in _stateIcons.Values) NativeMethods.DestroyIcon(e.Handle);
        _stateIcons.Clear();
        NativeMethods.DestroyIcon(_hIcon);
    }
}

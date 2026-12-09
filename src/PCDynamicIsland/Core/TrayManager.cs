using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PCDynamicIsland.Core;

/// <summary>System-tray icon + menu (WinForms NotifyIcon). The icon is drawn and animated at runtime by <see cref="TrayAnimator"/>.</summary>
public sealed class TrayManager : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _startItem, _hideItem, _gameItem, _clickItem, _animateItem;
    private readonly ToolStripMenuItem[] _styleItems;
    private TrayState _state = TrayState.Normal;
    private bool _coloured = true;
    private readonly ContextMenuStrip _menu;
    private string _themeName = "";

    /// <summary>The icon's life: goals, notifications, music bars and the spark round the rim.</summary>
    public TrayAnimator Motion { get; }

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
        _clickItem = new ToolStripMenuItem("Click-through (rest the mouse on it to use it)") { Checked = s.ClickThrough, CheckOnClick = true, Tag = "" };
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
                                                 ("Live football", "football"), ("League table", "table"), ("Temperatures", "thermal"), ("Discord voice", "discord"), ("Today's summary", "summary"), ("Quick note / reminder (Ctrl+Alt+N)", "note"), ("My notes", "notes"), ("Preview all effects", "fx-demo"), ("Preview island skins", "skins"), ("My team", "team"), ("My score predictions", "predictions"), ("What if: the table", "league-sim"), ("Season race", "league-race"), ("Weekly doctor now", "doctor"), ("Game dashboard (second screen)", "dashboard"), ("Sum up the article (Ctrl+Alt+S)", "summarize"), ("Free memory for gaming", "freeram"), ("Who's using the internet", "netuse"),
                                                 ("Game wheel (Ctrl+Alt+G)", "wheel"), ("Match room (second screen)", "room"), ("Search my memory (Ctrl+Alt+M)", "memory"), ("Focus garden", "garden"), ("Iftar cannon  مدفع الإفطار", "iftar"), ("Downloads of this app", "downloads") })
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
            menu.Items.Add(new ToolStripMenuItem("Safe or not?  آمن ولا لأ (Ctrl+Alt+U)", null, (_, _) => widgetCommand("linkcheck")) { Tag = "" });
            menu.Items.Add(new ToolStripMenuItem("Ask your PC  اسأل جهازك (Ctrl+Alt+Q)", null, (_, _) => widgetCommand("ask")) { Tag = "" });
            menu.Items.Add(new ToolStripMenuItem("New look ✨", null, (_, _) => widgetCommand("look-next")) { Tag = "" });
        }
        var look = new ToolStripMenuItem("Tray icon") { Tag = "\uE790" };
        string[] names = { "Island", "Gem", "Gold ring" };
        _styleItems = new ToolStripMenuItem[names.Length];
        for (int i = 0; i < names.Length; i++)
        {
            int pick = i;
            _styleItems[i] = new ToolStripMenuItem(names[i], null, (_, _) => { s.TrayIconStyle = pick; s.Commit(); }) { Checked = s.TrayIconStyle == i };
            look.DropDownItems.Add(_styleItems[i]);
        }
        look.DropDownItems.Add(new ToolStripSeparator());
        _animateItem = new ToolStripMenuItem("Animate it") { Checked = s.TrayAnimation, CheckOnClick = true };
        _animateItem.Click += (_, _) => { s.TrayAnimation = _animateItem.Checked; s.Commit(); };
        look.DropDownItems.Add(_animateItem);
        look.DropDownItems.Add("Play the goal animation", null, (_, _) => Motion!.Goal(0xFFC8102E));
        menu.Items.Add(look);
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


        _icon = new NotifyIcon { Text = "PC Dynamic Island", ContextMenuStrip = menu };
        _icon.DoubleClick += (_, _) => openSettings();
        Motion = new TrayAnimator(_icon);            // draws the first picture before the icon shows up
        Motion.Configure((TrayStyle)s.TrayIconStyle, s.TrayAnimation);
        _icon.Visible = s.ShowTrayIcon;
    }

    /// <summary>Applies the resolved tray state (rim colour, music bars, tooltip). Does nothing when nothing changed.</summary>
    public void SetState(TrayState st, bool coloured)
    {
        if (st == _state && coloured == _coloured) return;
        _state = st; _coloured = coloured;
        Motion.SetState(st, coloured);
        _icon.Text = TrayStateLogic.Tooltip(st);
    }

    public void Sync(AppSettings s)
    {
        ApplyTheme(UiThemes.Resolve(s.SettingsTheme, UiThemes.WindowsLight()));
        Motion.Configure((TrayStyle)s.TrayIconStyle, s.TrayAnimation);
        for (int i = 0; i < _styleItems.Length; i++) _styleItems[i].Checked = s.TrayIconStyle == i;
        _animateItem.Checked = s.TrayAnimation;
        _icon.Visible = s.ShowTrayIcon;
        _startItem.Checked = s.StartWithWindows;
        _gameItem.Checked = s.HideInFullscreen;
        _clickItem.Checked = s.ClickThrough;
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        Motion.Dispose();
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PCDynamicIsland.Core;
using PCDynamicIsland.Modules;

namespace PCDynamicIsland.Views;

/// <summary>
/// The league lab: "What if" (pick how the next matches go and watch the table change) and "Season race" (every team a bar, the table
/// after every round played, climbing and falling). Data from ESPN's public feed.
/// </summary>
public sealed class LeagueLabWindow : Window
{
    private readonly Func<string, Task<List<FootballMatch>?>> _season;
    private readonly Func<string, Task<List<TableRow>?>> _table;
    private readonly string _myTeams;
    private readonly ContentControl _body = new();
    private readonly Button _simTab, _raceTab;
    private readonly List<Button> _leagueButtons = new();
    private readonly List<League> _leagues;
    private int _chosen;
    private bool _race;
    private int _loading;

    public LeagueLabWindow(IReadOnlyList<League> leagues, string current, string myTeams, Func<string, Task<List<FootballMatch>?>> season,
        Func<string, Task<List<TableRow>?>> table, bool race)
    {
        _season = season; _table = table; _myTeams = myTeams; _race = race;
        _leagues = leagues.ToList();
        Title = "League lab"; Width = 880; Height = 660; MinWidth = 760; MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        DarkUi.Dress(this);

        _chosen = Math.Max(0, _leagues.FindIndex(l => l.Id == current));
        var picker = new StackPanel { Orientation = Orientation.Horizontal };
        for (int i = 0; i < _leagues.Count; i++)
        {
            int at = i;
            var b = DarkUi.Button(_leagues[i].Name, () => { _chosen = at; Load(); });
            b.Margin = new Thickness(8, 0, 0, 0);
            _leagueButtons.Add(b); picker.Children.Add(b);
        }
        _simTab = DarkUi.Button("What if", () => { _race = false; Load(); }, minWidth: 84);
        _raceTab = DarkUi.Button("Season race", () => { _race = true; Load(); }, minWidth: 100);

        var top = new DockPanel { Margin = new Thickness(18, 14, 18, 10), LastChildFill = false };
        var tabs = new StackPanel { Orientation = Orientation.Horizontal };
        tabs.Children.Add(_simTab); _raceTab.Margin = new Thickness(8, 0, 0, 0); tabs.Children.Add(_raceTab);
        DockPanel.SetDock(tabs, Dock.Left); top.Children.Add(tabs);
        DockPanel.SetDock(picker, Dock.Right); top.Children.Add(picker);

        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
        root.Children.Add(_body);
        Content = root;
        Loaded += (_, _) => Load();
    }

    private League Current => _leagues[_chosen];

    private async void Load()
    {
        DarkUi.Choose(_simTab, !_race);
        DarkUi.Choose(_raceTab, _race);
        for (int i = 0; i < _leagueButtons.Count; i++) DarkUi.Choose(_leagueButtons[i], i == _chosen);
        int mine = ++_loading;
        var lg = Current;
        _body.Content = Message("Loading " + lg.Name + "…");
        var games = await _season(lg.Id);
        var table = _race ? null : await _table(lg.Id);
        if (mine != _loading) return;
        if (games == null || games.Count == 0) { _body.Content = Message("Couldn't load this competition right now."); return; }
        _body.Content = _race ? new RacePanel(games, _myTeams) : table is { Count: > 0 } ? new WhatIfPanel(games, table, _myTeams) : Message("No league table for this competition.");
    }

    private static TextBlock Message(string s)
    {
        var t = DarkUi.T(s, 13, DarkUi.Soft);
        t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center;
        return t;
    }

    /// <summary>A small crest, filled in when it arrives.</summary>
    private static Image Crest(string teamId, double size)
    {
        var img = new Image { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        async void Load() { try { img.Source = await FootballImages.LogoAsync(teamId); } catch { } }
        Load();
        return img;
    }

    private static bool Mine(string team, string tag, string myTeams) =>
        myTeams.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(t => team.Contains(t, StringComparison.OrdinalIgnoreCase) || tag.Equals(t, StringComparison.OrdinalIgnoreCase));

    // ------------------------------------------------------------------ what if
    private sealed class WhatIfPanel : Grid
    {
        private readonly List<TableRow> _table;
        private readonly Dictionary<string, int> _picks = new();          // match id -> 1 / 0 / 2
        private readonly List<FootballMatch> _games = new();
        private readonly StackPanel _rows = new();
        private readonly string _myTeams;
        private readonly List<(FootballMatch Game, Button[] Buttons)> _buttons = new();

        public WhatIfPanel(List<FootballMatch> season, List<TableRow> table, string myTeams)
        {
            _table = table; _myTeams = myTeams;
            Margin = new Thickness(18, 0, 18, 16);
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(390) });

            var fixtures = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
            var rounds = LeagueRace.Upcoming(season, DateTime.UtcNow);
            if (rounds.Count == 0) fixtures.Children.Add(DarkUi.T("No matches left to play this season.", 12.5, DarkUi.Soft));
            for (int i = 0; i < rounds.Count; i++)
            {
                var head = DarkUi.T(i == 0 ? "Coming up" : i == 1 ? "Next round" : "Then", 12, DarkUi.GoldInk, FontWeights.Bold);
                head.Margin = new Thickness(0, i == 0 ? 0 : 14, 0, 6);
                fixtures.Children.Add(head);
                foreach (var g in rounds[i].OrderBy(g => g.StartUtc)) { _games.Add(g); fixtures.Children.Add(Fixture(g)); }
            }
            var scroll = new ScrollViewer { Content = fixtures, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Children.Add(scroll);

            var side = new DockPanel();
            var foot = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            var reset = DarkUi.Button("Reset", () => { _picks.Clear(); Paint(); });
            DockPanel.SetDock(reset, Dock.Right); foot.Children.Add(reset);
            foot.Children.Add(DarkUi.T("A picked win counts as 1-0.", 11, DarkUi.Faint));
            DockPanel.SetDock(foot, Dock.Bottom); side.Children.Add(foot);
            side.Children.Add(new Border { Background = DarkUi.Card, CornerRadius = new CornerRadius(14), Padding = new Thickness(10, 8, 10, 8), Child = new ScrollViewer { Content = _rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } });
            SetColumn(side, 2);
            Children.Add(side);
            Paint();
        }

        private UIElement Fixture(FootballMatch g)
        {
            var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            foreach (var w in new[] { new GridLength(1, GridUnitType.Star), new GridLength(24), new GridLength(112), new GridLength(24), new GridLength(1, GridUnitType.Star) })
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
            var home = DarkUi.T(g.Home, 12.5, Mine(g.Home, g.HomeTag, _myTeams) ? DarkUi.GoldInk : DarkUi.Ink, FontWeights.SemiBold);
            home.HorizontalAlignment = HorizontalAlignment.Right; home.Margin = new Thickness(0, 0, 6, 0);
            row.Children.Add(home);
            var hc = Crest(g.HomeId, 20); SetColumn(hc, 1); row.Children.Add(hc);
            var picks = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            var buttons = new Button[3];
            var values = new[] { 1, 0, 2 };
            var labels = new[] { "1", "X", "2" };
            for (int i = 0; i < 3; i++)
            {
                int v = values[i];
                buttons[i] = DarkUi.Button(labels[i], () => { if (_picks.TryGetValue(g.Id, out int p) && p == v) _picks.Remove(g.Id); else _picks[g.Id] = v; Paint(); }, minWidth: 30);
                buttons[i].Padding = new Thickness(0);
                buttons[i].Margin = new Thickness(2, 0, 2, 0);
                picks.Children.Add(buttons[i]);
            }
            _buttons.Add((g, buttons));
            SetColumn(picks, 2); row.Children.Add(picks);
            var ac = Crest(g.AwayId, 20); SetColumn(ac, 3); row.Children.Add(ac);
            var away = DarkUi.T(g.Away, 12.5, Mine(g.Away, g.AwayTag, _myTeams) ? DarkUi.GoldInk : DarkUi.Ink, FontWeights.SemiBold);
            away.Margin = new Thickness(6, 0, 0, 0); SetColumn(away, 4); row.Children.Add(away);
            row.ToolTip = g.StartUtc.ToLocalTime().ToString("ddd d MMM, h:mm tt", CultureInfo.InvariantCulture);
            return row;
        }

        private void Paint()
        {
            foreach (var (g, buttons) in _buttons)
                for (int i = 0; i < 3; i++) DarkUi.Choose(buttons[i], _picks.TryGetValue(g.Id, out int p) && p == new[] { 1, 0, 2 }[i]);
            var table = LeagueRace.WhatIf(_table, _games.Where(g => _picks.ContainsKey(g.Id)).Select(g => (g, _picks[g.Id])));
            _rows.Children.Clear();
            _rows.Children.Add(Row("#", "", null, "Team", "P", "GD", "Pts", DarkUi.Faint, false));
            foreach (var r in table)
            {
                string move = r.Move > 0 ? $"▲{r.Move}" : r.Move < 0 ? $"▼{-r.Move}" : "";
                _rows.Children.Add(Row(r.Rank.ToString(), move, r.TeamId, r.Team, r.Played.ToString(), (r.GoalDiff > 0 ? "+" : "") + r.GoalDiff, r.Points.ToString(), DarkUi.Ink, Mine(r.Team, r.Tag, _myTeams)));
            }
        }

        private static UIElement Row(string rank, string move, string? teamId, string team, string played, string gd, string pts, Brush ink, bool mine)
        {
            var g = new Grid { Height = 24 };
            foreach (var w in new[] { 24.0, 30, 24, double.NaN, 30, 36, 34 })
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = double.IsNaN(w) ? new GridLength(1, GridUnitType.Star) : new GridLength(w) });
            void At(UIElement e, int c) { SetColumn(e, c); g.Children.Add(e); }
            At(DarkUi.T(rank, 11.5, DarkUi.Soft), 0);
            At(DarkUi.T(move, 10.5, move.StartsWith('▲') ? DarkUi.Good : DarkUi.Bad, FontWeights.Bold), 1);
            if (teamId != null) At(Crest(teamId, 16), 2);
            At(DarkUi.T(team, 12, mine ? DarkUi.GoldInk : ink, mine ? FontWeights.Bold : FontWeights.SemiBold), 3);
            At(DarkUi.T(played, 11.5, DarkUi.Soft), 4);
            At(DarkUi.T(gd, 11.5, DarkUi.Soft), 5);
            At(DarkUi.T(pts, 12.5, DarkUi.GoldInk, FontWeights.Bold), 6);
            return mine ? new Border { Background = DarkUi.Brush(0x26F2CE6B), CornerRadius = new CornerRadius(7), Child = g } : g;
        }
    }

    // ------------------------------------------------------------------ the season as a race
    private sealed class RacePanel : DockPanel
    {
        private readonly RaceChart _chart;
        private readonly Slider _scrub;
        private readonly Button _play;
        private bool _playing = true, _moving;
        private double _speed = 1;
        private TimeSpan _last;

        public RacePanel(List<FootballMatch> season, string myTeams)
        {
            Margin = new Thickness(18, 0, 18, 14);
            var frames = LeagueRace.Frames(season);
            var teams = season.SelectMany(g => new[] { (g.HomeId, g.Home, g.HomeTag, g.HomeArgb), (g.AwayId, g.Away, g.AwayTag, g.AwayArgb) })
                .GroupBy(t => t.Item1).ToDictionary(t => t.Key, t => (Name: t.First().Item2, Tag: t.First().Item3, Argb: t.First().Item4, Mine: Mine(t.First().Item2, t.First().Item3, myTeams)));
            _chart = new RaceChart(frames, teams);
            _play = DarkUi.Button("Pause", Toggle, true, 80);
            var speeds = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 10, 0) };
            var speedButtons = new List<Button>();
            foreach (var (label, s) in new[] { ("1×", 1.0), ("2×", 2.0), ("4×", 4.0) })
            {
                Button b = null!;
                b = DarkUi.Button(label, () => { _speed = s; foreach (var o in speedButtons) DarkUi.Choose(o, ReferenceEquals(o, b)); }, minWidth: 34);
                b.Margin = new Thickness(2, 0, 2, 0);
                DarkUi.Choose(b, s == 1);
                speedButtons.Add(b); speeds.Children.Add(b);
            }
            _scrub = new Slider { Minimum = 0, Maximum = Math.Max(0, frames.Count - 1), VerticalAlignment = VerticalAlignment.Center };
            _scrub.ValueChanged += (_, e) => { if (!_moving) { _chart.Position = e.NewValue; _playing = false; _play.Content = "Play"; } };
            var bar = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            DockPanel.SetDock(_play, Dock.Left); bar.Children.Add(_play);
            DockPanel.SetDock(speeds, Dock.Left); bar.Children.Add(speeds);
            bar.Children.Add(_scrub);
            DockPanel.SetDock(bar, Dock.Bottom); Children.Add(bar);
            Children.Add(_chart);
            Loaded += (_, _) => CompositionTarget.Rendering += Frame;
            Unloaded += (_, _) => CompositionTarget.Rendering -= Frame;
        }

        private void Toggle()
        {
            _playing = !_playing;
            if (_playing && _chart.Position >= _scrub.Maximum) _chart.Position = 0;
            _play.Content = _playing ? "Pause" : "Play";
        }

        private void Frame(object? sender, EventArgs e)
        {
            var now = ((RenderingEventArgs)e).RenderingTime;
            double dt = _last == TimeSpan.Zero ? 0 : Math.Min(0.1, (now - _last).TotalSeconds);
            if (now == _last) return;
            _last = now;
            if (!_playing) return;
            _chart.Position = Math.Min(_scrub.Maximum, _chart.Position + dt * 0.85 * _speed);
            _moving = true; _scrub.Value = _chart.Position; _moving = false;
            if (_chart.Position >= _scrub.Maximum) { _playing = false; _play.Content = "Play"; }
        }
    }

    private sealed class RaceChart : FrameworkElement
    {
        private readonly List<RaceFrame> _frames;
        private readonly Dictionary<string, (string Name, string Tag, uint Argb, bool Mine)> _teams;
        private readonly Dictionary<string, BitmapSource?> _crests = new();
        private double _pos;

        public double Position { get => _pos; set { _pos = value; InvalidateVisual(); } }

        public RaceChart(List<RaceFrame> frames, Dictionary<string, (string Name, string Tag, uint Argb, bool Mine)> teams)
        {
            _frames = frames; _teams = teams;
            foreach (var id in teams.Keys.ToList()) Fetch(id);
        }

        private async void Fetch(string id)
        {
            try { _crests[id] = await FootballImages.LogoAsync(id); InvalidateVisual(); } catch { }
        }

        private static Color Bar(uint argb)
        {
            var c = Color.FromRgb((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
            double luma = 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;
            if (luma < 45) c = Color.FromRgb((byte)Math.Min(255, c.R + 70), (byte)Math.Min(255, c.G + 70), (byte)Math.Min(255, c.B + 80));
            if (luma > 225) c = Color.FromRgb(0xD8, 0xD8, 0xDE);
            return c;
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 100 || h < 100 || _frames.Count == 0) return;
            dc.DrawRoundedRectangle(DarkUi.Card, null, new Rect(0, 0, w, h), 14, 14);
            int a = (int)Math.Floor(_pos), b = Math.Min(_frames.Count - 1, a + 1);
            a = Math.Min(a, _frames.Count - 1);
            double k = _pos - a, ease = k < 0.5 ? 4 * k * k * k : 1 - Math.Pow(-2 * k + 2, 3) / 2;
            var from = _frames[a].Table.Select((r, i) => (r, i)).ToDictionary(x => x.r.TeamId, x => (x.r, x.i));
            var to = _frames[b].Table.Select((r, i) => (r, i)).ToDictionary(x => x.r.TeamId, x => (x.r, x.i));
            int count = _frames[a].Table.Count;
            double rowH = Math.Min(30, (h - 20) / Math.Max(1, count)), maxPts = Math.Max(3, _frames[b].Table.Max(r => r.Points) * k + _frames[a].Table.Max(r => r.Points) * (1 - k));
            const double left = 150;
            double room = w - left - 90;
            var face = new Typeface(DarkUi.Text, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
            var bold = new Typeface(DarkUi.Display, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
            FormattedText Ft(string s, double size, Brush ink, Typeface tf) => new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf, size, ink, 1.25);

            // the matchday, big and faint behind the bars
            var day = Ft(a + (k > 0.5 && b > a ? 1 : 0) == 0 ? "Start" : "Matchday " + _frames[k > 0.5 ? b : a].Matchday, 38, DarkUi.Brush(0x40F2CE6B), bold);
            dc.DrawText(day, new Point(w - day.Width - 20, h - day.Height - 24));
            var date = Ft(_frames[k > 0.5 ? b : a].Date.ToLocalTime().ToString("d MMMM yyyy", CultureInfo.InvariantCulture), 12, DarkUi.Faint, face);
            dc.DrawText(date, new Point(w - date.Width - 22, h - date.Height - 10));

            foreach (var (id, (ra, ia)) in from)
            {
                var (rb, ib) = to.TryGetValue(id, out var t) ? t : (ra, ia);
                double y = 10 + (ia + (ib - ia) * ease) * rowH, pts = ra.Points + (rb.Points - ra.Points) * k;
                if (!_teams.TryGetValue(id, out var team)) continue;
                double bw = Math.Max(4, room * pts / maxPts);
                var colour = Bar(team.Argb);
                var fill = new LinearGradientBrush(Color.FromArgb(0x90, colour.R, colour.G, colour.B), Color.FromArgb(0xF0, colour.R, colour.G, colour.B), 0);
                var rect = new Rect(left, y + 3, bw, rowH - 6);
                dc.DrawRoundedRectangle(fill, team.Mine ? new Pen(DarkUi.GoldInk, 2) : null, rect, 5, 5);
                var name = Ft(team.Name, 11.5, team.Mine ? DarkUi.GoldInk : DarkUi.Soft, face);
                name.MaxTextWidth = left - 34; name.MaxLineCount = 1; name.Trimming = TextTrimming.CharacterEllipsis;
                dc.DrawText(name, new Point(left - 8 - Math.Min(name.Width, left - 34), y + (rowH - name.Height) / 2));
                var rank = Ft(((k > 0.5 ? ib : ia) + 1).ToString(), 10.5, DarkUi.Faint, face);
                dc.DrawText(rank, new Point(12, y + (rowH - rank.Height) / 2));
                double x = rect.Right + 6;
                if (_crests.TryGetValue(id, out var crest) && crest != null)
                {
                    double s = Math.Min(rowH - 6, 20);
                    dc.DrawImage(crest, new Rect(x, y + (rowH - s) / 2, s, s));
                    x += s + 6;
                }
                var p = Ft($"{Math.Round(pts)}", 12.5, DarkUi.Ink, bold);
                dc.DrawText(p, new Point(x, y + (rowH - p.Height) / 2));
            }
        }
    }
}

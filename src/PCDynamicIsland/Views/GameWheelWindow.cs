using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PCDynamicIsland.Core;
using PCDynamicIsland.Modules;

namespace PCDynamicIsland.Views;

/// <summary>
/// The game wheel, full screen like a console's shelf: the chosen game stands large in the middle with its cover washing the whole
/// screen in its colours, the others curve away on both sides and mirror in the floor. A game without a cover picture gets one made
/// from its icon and colour. The mouse wheel or the arrows turn it; Enter, the Play button or a click on the middle card starts it;
/// Esc or a click on the dark closes.
/// </summary>
public sealed class GameWheelWindow : Window
{
    private readonly Wheel _wheel;
    private bool _closing;

    public event Action<InstalledGame>? Picked;

    public GameWheelWindow(IReadOnlyList<InstalledGame> games, IReadOnlyDictionary<string, DateTime>? played = null)
    {
        Title = "Game wheel"; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true;
        Background = Brushes.Black;                    // opaque on purpose: drawn by the graphics card, so turning stays smooth
        _wheel = new Wheel(games, played ?? new Dictionary<string, DateTime>());
        _wheel.Picked += g => { Picked?.Invoke(g); Close(); };
        _wheel.Dismissed += Close;
        Content = _wheel;
        KeyDown += (_, e) =>
        {
            switch (e.Key)
            {
                case Key.Escape: Close(); break;
                case Key.Left: _wheel.Turn(-1); break;
                case Key.Right: _wheel.Turn(1); break;
                case Key.Enter or Key.Space: _wheel.Launch(); break;
            }
            e.Handled = true;
        };
        MouseWheel += (_, e) => _wheel.Turn(e.Delta < 0 ? 1 : -1);
        Deactivated += (_, _) => { if (IsLoaded && !_closing) Close(); };
        Closing += (_, _) => _closing = true;
        Closed += (_, _) => _wheel.Stop();
    }

    /// <summary>Over the whole of the screen the mouse is on.</summary>
    public void Open()
    {
        var screen = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position);
        var b = screen.Bounds;
        double scale = NativeMethods.MonitorScaleAt(b.Left + b.Width / 2, b.Top + b.Height / 2);
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = b.Left / scale; Top = b.Top / scale; Width = b.Width / scale; Height = b.Height / scale;
        Show();
        var h = new WindowInteropHelper(this).Handle;
        NativeMethods.SetWindowPos(h, NativeMethods.HWND_TOPMOST, b.Left, b.Top, b.Width, b.Height, 0);
        Activate();
        Focus();
    }

    private sealed class Wheel : FrameworkElement
    {
        private static readonly Brush Ink = DarkUi.Brush(0xFFF6F0E2), Soft = DarkUi.Brush(0xB3F6F0E2), Faint = DarkUi.Brush(0x73F6F0E2),
            Gold = DarkUi.Brush(0xFFF0C765), OnGold = DarkUi.Brush(0xFF1C1405), Edge = DarkUi.Brush(0x2EFFFFFF),
            Shade = DarkUi.Brush(0x17000000), Wash = DarkUi.Brush(0x8007070A), Black = DarkUi.Brush(0xFF000000);
        private static readonly Typeface Head = new(DarkUi.Display, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
            Semi = new(DarkUi.Text, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
            Body = new(DarkUi.Text, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

        private readonly IReadOnlyList<InstalledGame> _games;
        private readonly IReadOnlyDictionary<string, DateTime> _played;
        private readonly ImageSource?[] _art;
        private readonly bool[] _cover;
        private readonly Color[] _accent;
        private readonly BitmapSource?[] _backs;
        private readonly List<(int Index, Geometry Shape)> _hit = new();
        private Geometry? _play;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private double _at, _to, _last, _backSince = -9, _launchAt = -1;
        private int _back, _backBefore;
        private bool _running, _stopped, _done;

        public event Action<InstalledGame>? Picked;
        public event Action? Dismissed;

        public Wheel(IReadOnlyList<InstalledGame> games, IReadOnlyDictionary<string, DateTime> played)
        {
            _games = games; _played = played;
            _art = new ImageSource?[games.Count];
            _cover = new bool[games.Count];
            _accent = games.Select(g => FromName(g.Name)).ToArray();
            _backs = new BitmapSource?[games.Count];
            Focusable = true;
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
            Loaded += (_, _) => { _clock.Restart(); _last = 0; Run(); LoadArt(); };
        }

        private async void LoadArt()
        {
            for (int i = 0; i < _games.Count && !_stopped; i++)
            {
                var g = _games[i];
                var picture = g.Art.Length > 0 ? await Task.Run(() => GameScanner.Cover(g.Art, 520)) : null;
                _cover[i] = picture != null;
                // icons come from the Windows shell, which wants the UI thread
                _art[i] = picture ?? (g.Exe.Length > 0 ? GameScanner.Icon(g.Exe) : null);
                if (_art[i] is BitmapSource bmp)
                {
                    try { _accent[i] = ColorExtractor.Extract(bmp, "game:" + g.Name); }
                    catch (Exception ex) { Logger.Info("Game colour: " + ex.GetType().Name); }
                }
                _backs[i] = null;
                InvalidateVisual();
                await Task.Yield();
            }
        }

        // ------------------------------------------------------------------ turning and starting
        private int Chosen => _games.Count == 0 ? -1 : Mod((int)Math.Round(_to), _games.Count);

        private static int Mod(int a, int n) => (a % n + n) % n;

        public void Turn(int steps)
        {
            if (_games.Count < 2 || _launchAt >= 0) return;
            _to += steps;
            Backdrop(Chosen);
            Run();
        }

        /// <summary>The card swells and flashes for a moment, then the game starts.</summary>
        public void Launch()
        {
            if (Chosen < 0 || _launchAt >= 0) return;
            _at = _to;
            _launchAt = _clock.Elapsed.TotalSeconds;
            Run();
        }

        private void Backdrop(int index)
        {
            if (index == _back) return;
            _backBefore = _back;
            _back = index;
            _backSince = _clock.Elapsed.TotalSeconds;
        }

        private void Run()
        {
            if (_running || _stopped) return;
            _running = true;
            _last = _clock.Elapsed.TotalSeconds;
            CompositionTarget.Rendering += Frame;
        }

        public void Stop()
        {
            _stopped = true;
            if (_running) { CompositionTarget.Rendering -= Frame; _running = false; }
        }

        private void Frame(object? sender, EventArgs e)
        {
            double t = _clock.Elapsed.TotalSeconds, dt = t - _last;
            if (dt < 1.0 / 120) return;
            _last = t;
            _at += (_to - _at) * (1 - Math.Exp(-dt * 13));
            if (Math.Abs(_to - _at) < 0.002) _at = _to;
            InvalidateVisual();
            if (_launchAt >= 0 && t - _launchAt >= 0.5 && !_done)
            {
                _done = true;
                var game = _games[Chosen];
                Stop();
                Picked?.Invoke(game);
                return;
            }
            if (_at == _to && _launchAt < 0 && t > 0.9 && t - _backSince > 0.4) { CompositionTarget.Rendering -= Frame; _running = false; }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            var p = e.GetPosition(this);
            Cursor = _play?.FillContains(p) == true || _hit.Any(h => h.Shape.FillContains(p)) ? Cursors.Hand : Cursors.Arrow;
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            var p = e.GetPosition(this);
            if (_play?.FillContains(p) == true) { Launch(); return; }
            for (int i = _hit.Count - 1; i >= 0; i--)       // the one drawn last is on top
            {
                if (!_hit[i].Shape.FillContains(p)) continue;
                int away = _hit[i].Index - (int)Math.Round(_to);
                if (away == 0) Launch(); else Turn(away);
                return;
            }
            Dismissed?.Invoke();
        }

        // ------------------------------------------------------------------ drawing
        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 200 || h < 200) return;
            double now = _clock.Elapsed.TotalSeconds;
            double s = Math.Clamp(Math.Min(w / 1440, h / 900), 0.6, 1.8);
            double enter = Ease(Math.Clamp(now / 0.5, 0, 1));
            double launch = _launchAt < 0 ? 0 : Ease(Math.Clamp((now - _launchAt) / 0.45, 0, 1));
            _hit.Clear(); _play = null;
            dc.DrawRectangle(Black, null, new Rect(0, 0, w, h));
            if (_games.Count == 0)
            {
                Write(dc, "مفيش ألعاب لقيتها على الجهاز", Head, 30 * s, Ink, new Point(w / 2, h / 2), w * 0.8);
                Write(dc, "Esc للخروج", Body, 15 * s, Faint, new Point(w / 2, h / 2 + 44 * s), w * 0.8);
                return;
            }

            // the screen in the chosen game's colours, fading from the one before
            double fade = Math.Clamp((now - _backSince) / 0.35, 0, 1);
            if (fade < 1) Paint(dc, _backBefore, w, h, 1);
            Paint(dc, _back, w, h, fade);
            dc.DrawRectangle(Wash, null, new Rect(0, 0, w, h));
            var accent = _accent[Chosen];
            var halo = new RadialGradientBrush(Color.FromArgb(0x66, accent.R, accent.G, accent.B), Color.FromArgb(0, accent.R, accent.G, accent.B));
            dc.DrawEllipse(halo, null, new Point(w / 2, h * 0.42), w * 0.32, h * 0.46);
            var vignette = new RadialGradientBrush(new GradientStopCollection { new(Color.FromArgb(0, 0, 0, 0), 0.45), new(Color.FromArgb(0xCC, 0, 0, 0), 1) }) { RadiusX = 0.75, RadiusY = 0.8 };
            dc.DrawRectangle(vignette, null, new Rect(0, 0, w, h));
            dc.DrawRectangle(new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(0xD9, 0, 0, 0), new Point(0, 0), new Point(0, 1)), null, new Rect(0, h * 0.6, w, h * 0.4));

            dc.PushOpacity(enter * (1 - launch));
            Write(dc, "ألعابك", Head, 24 * s, Gold, new Point(w / 2, 44 * s), w / 2);
            Write(dc, Count(_games.Count), Body, 13.5 * s, Soft, new Point(w / 2, 72 * s), w / 2);
            dc.Pop();

            // the cards: far ones first so nearer ones cover them
            double cw = 248 * s, ch = 358 * s, middle = h * 0.425;
            int centre = (int)Math.Floor(_at);
            int side = Math.Min(4, Math.Max(0, (_games.Count - 1) / 2));
            int count = Math.Min(_games.Count, side * 2 + 2);
            var order = Enumerable.Range(centre - side, count).OrderByDescending(i => Math.Abs(i - _at)).ToList();
            foreach (int i in order)
            {
                double d = i - _at, ad = Math.Abs(d), dir = Math.Sign(d);
                double x = w / 2 + dir * (ad <= 1 ? ad * cw * 1.02 : cw * 1.02 + (ad - 1) * cw * 0.7);
                double y = middle + ad * ad * 7 * s;
                double size = ad <= 1 ? 1.12 - 0.27 * ad : Math.Max(0.55, 0.85 - 0.07 * (ad - 1));
                bool mine = Mod(i, _games.Count) == Chosen && ad < 0.5;
                double appear = Ease(Math.Clamp((now - 0.05 * ad) / 0.4, 0, 1));
                double opacity = appear * (mine ? 1 : 1 - launch);
                if (mine) size *= 1 + 0.16 * launch;
                y += (1 - appear) * 90 * s;
                var move = new TransformGroup();
                move.Children.Add(new ScaleTransform(size * (1 - 0.1 * Math.Min(ad, 2)), size));
                move.Children.Add(new SkewTransform(0, -dir * 3.5 * Math.Min(1, ad)));
                move.Children.Add(new RotateTransform(d * 2.4));
                move.Children.Add(new TranslateTransform(x, y));
                var card = new Rect(-cw / 2, -ch / 2, cw, ch);
                _hit.Add((i, new RectangleGeometry(card, 20 * s, 20 * s) { Transform = move }));

                dc.PushOpacity(Math.Clamp(opacity, 0, 1));
                dc.PushTransform(move);
                Reflect(dc, card, Mod(i, _games.Count), s);
                Card(dc, card, Mod(i, _games.Count), s, Math.Max(0, 1 - ad), Math.Min(0.6, ad * 0.27));
                dc.Pop();
                dc.Pop();
            }

            dc.PushOpacity(enter * (1 - launch));
            Info(dc, w, h, s, middle + ch * 0.66);
            dc.Pop();
            if (launch > 0)
                dc.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)(70 * Math.Sin(Math.PI * launch)), 0xFF, 0xF2, 0xD0)), null, new Rect(0, 0, w, h));
        }

        /// <summary>The name, where it came from, when you last played it, the Play button and the place on the wheel.</summary>
        private void Info(DrawingContext dc, double w, double h, double s, double top)
        {
            var game = _games[Chosen];
            Write(dc, game.Name, Head, 40 * s, Ink, new Point(w / 2, top + 28 * s), w * 0.8);

            var chip = Format(StoreName(game.Store), Semi, 13 * s, Ink);
            string when = _played.TryGetValue(game.Name, out var last) ? LastPlayed(last) : "";
            var since = when.Length > 0 ? Format(when, Body, 13.5 * s, Soft) : null;
            double chipWidth = chip.Width + 26 * s, total = chipWidth + (since != null ? since.Width + 14 * s : 0), x = w / 2 - total / 2, y = top + 70 * s;
            var tint = StoreColour(game.Store);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x40, tint.R, tint.G, tint.B)), new Pen(new SolidColorBrush(Color.FromArgb(0xB3, tint.R, tint.G, tint.B)), 1),
                new Rect(x, y - 13 * s, chipWidth, 26 * s), 13 * s, 13 * s);
            dc.DrawText(chip, new Point(x + 13 * s, y - chip.Height / 2));
            if (since != null) dc.DrawText(since, new Point(x + chipWidth + 14 * s + since.Width, y - since.Height / 2));    // right-to-left: placed by its right edge

            var button = new Rect(w / 2 - 92 * s, top + 100 * s, 184 * s, 50 * s);
            _play = new RectangleGeometry(button, 25 * s, 25 * s);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x38, 0xF0, 0xC7, 0x65)), null, Inflate(button, 5 * s), 30 * s, 30 * s);
            dc.DrawRoundedRectangle(new LinearGradientBrush(Color.FromRgb(0xF6, 0xD2, 0x7A), Color.FromRgb(0xCF, 0x9C, 0x3E), new Point(0, 0), new Point(0, 1)), null, button, 25 * s, 25 * s);
            var label = Format("العب", Head, 19 * s, OnGold);
            double lw = label.Width + 26 * s, lx = w / 2 - lw / 2, cy = button.Y + button.Height / 2;
            // a play triangle beside the word
            var triangle = new StreamGeometry();
            using (var g = triangle.Open())
            {
                g.BeginFigure(new Point(lx, cy - 8 * s), true, true);
                g.LineTo(new Point(lx + 13 * s, cy), true, true);
                g.LineTo(new Point(lx, cy + 8 * s), true, true);
            }
            triangle.Freeze();
            dc.DrawGeometry(OnGold, null, triangle);
            dc.DrawText(label, new Point(lx + 26 * s + label.Width, cy - label.Height / 2));

            if (_games.Count is > 1 and <= 14)
            {
                double step = 17 * s, from = w / 2 - step * (_games.Count - 1) / 2;
                for (int i = 0; i < _games.Count; i++)
                {
                    bool on = i == Chosen;
                    dc.DrawRoundedRectangle(on ? Gold : Faint, null, new Rect(from + i * step - (on ? 8 : 3) * s, top + 176 * s, (on ? 16 : 6) * s, 6 * s), 3 * s, 3 * s);
                }
            }
            Write(dc, "الأسهم أو عجلة الماوس للتنقل  ·  Enter للتشغيل  ·  Esc للخروج", Body, 12.5 * s, Faint, new Point(w / 2, h - 24 * s), w * 0.9);
        }

        private void Paint(DrawingContext dc, int index, double w, double h, double opacity)
        {
            if (index < 0 || index >= _games.Count || opacity <= 0) return;
            dc.PushOpacity(opacity);
            _backs[index] ??= _art[index] is { } art ? Blurred(art, _cover[index]) : null;
            if (_backs[index] is { } back) dc.DrawImage(back, new Rect(-w * 0.05, -h * 0.05, w * 1.1, h * 1.1));
            else
            {
                var c = _accent[index];
                dc.DrawRectangle(new LinearGradientBrush(Mix(c, 0.55), Mix(c, 0.08), new Point(0, 0), new Point(1, 1)), null, new Rect(0, 0, w, h));
            }
            dc.Pop();
        }

        private void Card(DrawingContext dc, Rect card, int index, double s, double focus, double dim)
        {
            double radius = 20 * s;
            // a soft shadow, and for the chosen one a glow in its colour
            for (int i = 4; i >= 1; i--)
            {
                var spread = Inflate(card, i * 4 * s);
                spread.Offset(0, i * 3 * s);
                dc.DrawRoundedRectangle(Shade, null, spread, radius + i * 4 * s, radius + i * 4 * s);
            }
            var accent = _accent[index];
            if (focus > 0.01)
                for (int i = 10; i >= 1; i--)
                    dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb((byte)(focus * 11), accent.R, accent.G, accent.B)), null, Inflate(card, i * 2.6 * s), radius + i * 2.6 * s, radius + i * 2.6 * s);

            dc.PushClip(new RectangleGeometry(card, radius, radius));
            Face(dc, card, index, s);
            // light from above
            dc.DrawRectangle(new LinearGradientBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF), Color.FromArgb(0, 0xFF, 0xFF, 0xFF), new Point(0, 0), new Point(0, 1)), null,
                new Rect(card.X, card.Y, card.Width, card.Height * 0.3));
            if (dim > 0.01) dc.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)(dim * 255), 0x05, 0x05, 0x08)), null, card);
            dc.Pop();
            var edge = focus > 0.5 ? new Pen(Gold, 3 * s) : new Pen(Edge, 1.2);
            dc.DrawRoundedRectangle(null, edge, card, radius, radius);
        }

        /// <summary>The cover picture, or one made from the game's colour, icon and name.</summary>
        private void Face(DrawingContext dc, Rect card, int index, double s, bool words = true)
        {
            var art = _art[index];
            if (art != null && _cover[index]) { Fill(dc, art, card); return; }
            var c = _accent[index];
            dc.DrawRectangle(new LinearGradientBrush(Mix(c, 0.62), Mix(c, 0.10), new Point(0, 0), new Point(0.35, 1)), null, card);
            // slanting bands of light so it reads as a cover, not a blank plate
            var band = new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
            for (int i = 0; i < 3; i++)
            {
                var stripe = new StreamGeometry();
                using (var g = stripe.Open())
                {
                    double x = card.X + card.Width * (0.15 + i * 0.34);
                    g.BeginFigure(new Point(x, card.Y), true, true);
                    g.LineTo(new Point(x + card.Width * 0.13, card.Y), true, true);
                    g.LineTo(new Point(x - card.Width * 0.35, card.Bottom), true, true);
                    g.LineTo(new Point(x - card.Width * 0.48, card.Bottom), true, true);
                }
                stripe.Freeze();
                dc.DrawGeometry(band, null, stripe);
            }
            var middle = new Point(card.X + card.Width / 2, card.Y + card.Height * 0.4);
            if (art != null)
            {
                // a great faint copy of the icon behind, the crisp one in front with its shadow
                dc.PushOpacity(0.12);
                Fill(dc, art, new Rect(middle.X - card.Width * 0.95, middle.Y - card.Width * 0.95, card.Width * 1.9, card.Width * 1.9));
                dc.Pop();
                double icon = card.Width * 0.6;
                dc.DrawEllipse(new RadialGradientBrush(Color.FromArgb(0x99, 0, 0, 0), Color.FromArgb(0, 0, 0, 0)), null, new Point(middle.X, middle.Y + icon * 0.58), icon * 0.62, icon * 0.14);
                var square = new Rect(middle.X - icon / 2, middle.Y - icon / 2, icon, icon);
                dc.PushClip(new RectangleGeometry(square, icon * 0.16, icon * 0.16));
                dc.DrawImage(art, square);
                dc.Pop();
            }
            else
            {
                string letters = string.Concat(_games[index].Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(x => x[0])).ToUpperInvariant();
                Write(dc, letters, Head, card.Width * 0.36, Ink, middle, card.Width);
            }
            dc.DrawRectangle(new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(0xC7, 0, 0, 0), new Point(0, 0), new Point(0, 1)), null,
                new Rect(card.X, card.Y + card.Height * 0.66, card.Width, card.Height * 0.34));
            if (words) Write(dc, _games[index].Name, Head, card.Width * 0.095, Ink, new Point(middle.X, card.Y + card.Height * 0.85), card.Width - 28 * s, 2);
        }

        private static void Fill(DrawingContext dc, ImageSource art, Rect into)
        {
            double k = Math.Max(into.Width / art.Width, into.Height / art.Height);
            dc.PushClip(new RectangleGeometry(into));
            dc.DrawImage(art, new Rect(into.X + (into.Width - art.Width * k) / 2, into.Y + (into.Height - art.Height * k) / 2, art.Width * k, art.Height * k));
            dc.Pop();
        }

        /// <summary>The card again, upside down under itself, fading into the floor.</summary>
        private void Reflect(DrawingContext dc, Rect card, int index, double s)
        {
            dc.PushTransform(new ScaleTransform(1, -1, 0, card.Bottom + 7 * s));
            var mask = new LinearGradientBrush(new GradientStopCollection { new(Color.FromArgb(0, 0, 0, 0), 0.84), new(Color.FromArgb(0x40, 0, 0, 0), 1) }, new Point(0, 0), new Point(0, 1));
            dc.PushOpacityMask(mask);
            dc.PushClip(new RectangleGeometry(card, 20 * s, 20 * s));
            Face(dc, card, index, s, words: false);
            dc.Pop(); dc.Pop(); dc.Pop();
        }

        // ------------------------------------------------------------------ small helpers
        private static BitmapSource? Blurred(ImageSource art, bool cover)
        {
            const int W = 96, H = 60;
            try
            {
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen())
                {
                    double k = Math.Max(W / art.Width, H / art.Height) * (cover ? 1.0 : 1.5);
                    dc.DrawImage(art, new Rect((W - art.Width * k) / 2, (H - art.Height * k) / 2, art.Width * k, art.Height * k));
                }
                var shot = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
                shot.Render(visual);
                var px = new byte[W * H * 4];
                shot.CopyPixels(px, W * 4, 0);
                for (int pass = 0; pass < 3; pass++) { Smear(px, W, H, 4, horizontal: true); Smear(px, W, H, 4, horizontal: false); }
                var soft = BitmapSource.Create(W, H, 96, 96, PixelFormats.Pbgra32, null, px, W * 4);
                soft.Freeze();
                return soft;
            }
            catch (Exception ex) { Logger.Info("Game backdrop: " + ex.GetType().Name); return null; }
        }

        /// <summary>One direction of a box blur, in place.</summary>
        private static void Smear(byte[] px, int w, int h, int reach, bool horizontal)
        {
            int lines = horizontal ? h : w, length = horizontal ? w : h, step = horizontal ? 4 : w * 4;
            var copy = new byte[length * 4];
            for (int line = 0; line < lines; line++)
            {
                int start = horizontal ? line * w * 4 : line * 4;
                for (int i = 0; i < length; i++) Buffer.BlockCopy(px, start + i * step, copy, i * 4, 4);
                for (int c = 0; c < 4; c++)
                {
                    int sum = 0, n = 0;
                    for (int i = 0; i <= reach && i < length; i++) { sum += copy[i * 4 + c]; n++; }
                    for (int i = 0; i < length; i++)
                    {
                        px[start + i * step + c] = (byte)(sum / n);
                        if (i + reach + 1 < length) { sum += copy[(i + reach + 1) * 4 + c]; n++; }
                        if (i - reach >= 0) { sum -= copy[(i - reach) * 4 + c]; n--; }
                    }
                }
            }
        }

        private static Color Mix(Color c, double light) => Color.FromRgb((byte)(c.R * light + 8), (byte)(c.G * light + 8), (byte)(c.B * light + 10));

        /// <summary>A colour of its own for a game with nothing to take one from.</summary>
        private static Color FromName(string name)
        {
            Color[] set = { Color.FromRgb(0xD8, 0x4A, 0x52), Color.FromRgb(0x3F, 0x9C, 0x9A), Color.FromRgb(0x5B, 0x7F, 0xD6), Color.FromRgb(0xC9, 0x8A, 0x3C), Color.FromRgb(0x7C, 0x9E, 0x4F), Color.FromRgb(0x9A, 0x62, 0xB8) };
            int h = 0;
            foreach (char c in name) h = unchecked(h * 31 + c);
            return set[(h & 0x7FFFFFFF) % set.Length];
        }

        private static string StoreName(string store) => store switch { "Riot" => "Riot Games", "Epic" => "Epic Games", "EA" => "EA app", _ => store };

        private static Color StoreColour(string store) => store switch
        {
            "Steam" => Color.FromRgb(0x66, 0xC0, 0xF4), "Riot" => Color.FromRgb(0xFF, 0x46, 0x55), "EA" => Color.FromRgb(0xFF, 0x74, 0x47),
            "Epic" => Color.FromRgb(0xC8, 0xC8, 0xC8), "Ubisoft" => Color.FromRgb(0x3D, 0x8B, 0xFF), _ => Color.FromRgb(0xF0, 0xC7, 0x65),
        };

        private static string LastPlayed(DateTime utc)
        {
            int ago = (DateTime.Now.Date - utc.ToLocalTime().Date).Days;
            return ago <= 0 ? "لعبتها النهارده" : ago == 1 ? "لعبتها امبارح" : ago == 2 ? "لعبتها من يومين" : ago <= 10 ? $"لعبتها من {ago} أيام" : $"لعبتها من {ago} يوم";
        }

        private static string Count(int n) => n switch { 1 => "لعبة واحدة", 2 => "لعبتين", <= 10 => $"{n} ألعاب", _ => $"{n} لعبة" };

        private static Rect Inflate(Rect r, double by) => new(r.X - by, r.Y - by, r.Width + by * 2, r.Height + by * 2);

        private static double Ease(double t) => 1 - Math.Pow(1 - t, 3);

        private FormattedText Format(string s, Typeface face, double size, Brush brush) =>
            new(s, CultureInfo.CurrentCulture, Summarizer.IsArabic(s) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight, face, size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

        private void Write(DrawingContext dc, string s, Typeface face, double size, Brush brush, Point centre, double width, int lines = 1)
        {
            var t = Format(s, face, size, brush);
            t.MaxTextWidth = Math.Max(10, width); t.MaxLineCount = lines; t.TextAlignment = TextAlignment.Center; t.Trimming = TextTrimming.CharacterEllipsis;
            // centred in a box of that width: with a maximum width the origin is its left edge, whichever way the words read
            dc.DrawText(t, new Point(centre.X - width / 2, centre.Y - t.Height / 2));
        }
    }
}

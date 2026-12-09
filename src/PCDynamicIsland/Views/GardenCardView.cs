using System;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>
/// The focus garden as an oasis at dusk: today's palm stands large by the water, the last six days' palms along the dune behind, and
/// today's numbers underneath. A palm grows from a sprout to a crown heavy with dates as the sessions add up. When a session has just
/// finished today's palm rises into its new height while its fronds sway and a little gold lifts off it; then everything holds still.
/// </summary>
public sealed class GardenCardView : Grid
{
    public const double CardWidth = 440, CardHeight = 264;
    private readonly Scene _scene;

    public GardenCardView(GardenData garden, string title, string action, Action click, bool animate = true)
    {
        Width = CardWidth; Height = CardHeight;
        _scene = new Scene(garden, title, animate);
        Children.Add(_scene);
        if (action.Length == 0) return;
        var start = DarkUi.Button(action, click, true, 92);
        start.Height = 30;
        start.HorizontalAlignment = HorizontalAlignment.Left;
        start.VerticalAlignment = VerticalAlignment.Top;
        start.Margin = new Thickness(18, 18, 0, 0);
        Children.Add(start);
    }

    private sealed class Scene : FrameworkElement
    {
        private static readonly Brush Sky = Gradient((0xFF14152A, 0), (0xFF2A2140, 0.42), (0xFF6B3F36, 0.68), (0xFFB4713F, 0.80));
        private static readonly Brush FarDune = Solid(0xFF5C3A26), MidDune = Solid(0xFF452C1C), NearDune = Solid(0xFF2E1E13), Strip = Solid(0xF21B120C),
            Water = Gradient((0xFF3F6E78, 0), (0xFF1C353D, 1)), Glint = Solid(0x66BFE4E0), Cream = Solid(0xFFF4EAD6), Faint = Solid(0x99F4EAD6),
            Hint = Solid(0xFFE9D3A4), Gold = Solid(0xFFF0C46A), Hair = Solid(0x2EF4EAD6), Scar = Solid(0xFF5A3F27), Trunk = Gradient((0xFF6F4E2E, 0), (0xFFA57B4C, 1), horizontal: true),
            Dates = Solid(0xFFE09A3E), DatesDark = Solid(0xFFB4691F), Seed = Solid(0xFF7A5A38);
        private static readonly Brush[] Leaves = { Solid(0xFF86AE62), Solid(0xFF6B9454), Solid(0xFFA3C273) };
        private static readonly Brush[] FarLeaves = { Solid(0xFF5F7C48), Solid(0xFF4E6A3E), Solid(0xFF718A52) };
        private static readonly Typeface Head = new(DarkUi.Display, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
            Body = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
            Strong = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
            Figures = new(new FontFamily("Bahnschrift, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

        private readonly GardenData _g;
        private readonly string _title;
        private readonly Stopwatch _clock = new();
        private bool _running;
        private double _last;

        public Scene(GardenData garden, string title, bool animate)
        {
            _g = garden; _title = title;
            IsHitTestVisible = false;
            if (!animate || !garden.Celebrate) return;
            Loaded += (_, _) => { _clock.Restart(); if (!_running) { CompositionTarget.Rendering += Frame; _running = true; } };
            Unloaded += (_, _) => Stop();
            IsVisibleChanged += (_, _) => { if (!IsVisible) Stop(); };
        }

        private void Stop()
        {
            if (!_running) return;
            CompositionTarget.Rendering -= Frame;
            _running = false;
        }

        private void Frame(object? sender, EventArgs e)
        {
            double t = _clock.Elapsed.TotalSeconds;
            if (t - _last < 1.0 / 30 && t > _last) return;
            _last = t;
            if (t > 3.4) Stop();
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 100 || h < 100) return;
            double t = _running ? _clock.Elapsed.TotalSeconds : -1;
            double grown = t >= 0 ? Ease(Math.Min(1, t / 1.7)) : 1;
            double sway = t >= 0 ? Math.Sin(t * 3.1) * 0.07 * Math.Max(0, 1 - t / 3.4) : 0;

            var frame = new Rect(5, 5, w - 10, h - 10);
            dc.PushClip(new RectangleGeometry(frame, 21, 21));
            dc.DrawRectangle(Sky, null, frame);
            // the first stars, and the sun sinking behind the far dune
            foreach (var (x, y, r) in new[] { (118.0, 24.0, 1.1), (150, 52, 0.8), (178, 20, 0.9), (60, 70, 0.7), (212, 44, 1.0), (96, 94, 0.7) })
                dc.DrawEllipse(Faint, null, new Point(x, y), r, r);
            var sun = new Point(92, 156);
            dc.DrawEllipse(new RadialGradientBrush(Color.FromArgb(0x70, 0xFF, 0xC7, 0x6B), Color.FromArgb(0, 0xFF, 0xC7, 0x6B)), null, sun, 62, 46);
            dc.DrawEllipse(Gold, null, sun, 17, 17);

            Dune(dc, FarDune, w, h, 168, (70, 150), (190, 178), (330, 152));
            Dune(dc, MidDune, w, h, 180, (110, 188), (240, 168), (360, 190));

            // the six days before, along the middle dune
            for (int i = 0; i < _g.Week.Count - 1; i++)
            {
                var (label, sessions) = _g.Week[i];
                double x = 36 + i * 44, ground = 181 - Math.Sin(i * 1.3) * 3;
                if (sessions == 0) dc.DrawEllipse(Seed, null, new Point(x, ground), 3, 1.8);
                else Palm(dc, x, ground, sessions, 62, FarLeaves, 0);
            }

            // the oasis: water, today's palm and its reflection
            double px = 356, base_ = 189;
            Dune(dc, NearDune, w, h, 197, (120, 196), (250, 194), (350, 180));
            for (int i = 0; i < _g.Week.Count - 1; i++) Text(dc, _g.Week[i].Label, Body, 9.5, Faint, new Point(36 + i * 44, 202), 44);
            var pool = new EllipseGeometry(new Point(px - 6, 197), 66, 10);
            dc.DrawGeometry(Water, null, pool);
            double today = _g.Week.Count > 0 ? _g.Week[^1].Sessions : 0;
            double stage = (_g.Celebrate ? Math.Max(0, today - 1) + grown : today) + _g.Growing;
            if (stage > 0.02)
            {
                dc.PushClip(pool);
                dc.PushOpacity(0.28);
                dc.PushTransform(new ScaleTransform(1, -0.55, px, base_ + 5));
                Palm(dc, px, base_ + 5, stage, 126, Leaves, sway);
                dc.Pop(); dc.Pop(); dc.Pop();
            }
            dc.DrawLine(new Pen(Glint, 1) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, new Point(px - 52, 196), new Point(px - 28, 196));
            dc.DrawLine(new Pen(Glint, 1) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, new Point(px + 20, 200), new Point(px + 38, 200));
            if (stage > 0.02) Palm(dc, px, base_, stage, 126, Leaves, sway);
            else { dc.DrawEllipse(Seed, null, new Point(px, base_), 6, 3); }
            if (t >= 0.5) Sparkles(dc, px, base_ - 96, t - 0.5);

            // words: the title and what the next session brings, on the right
            Text(dc, _title, Head, 20, Cream, new Point(w - 22, 26), 230, right: true);
            Text(dc, FocusGarden.Hint((int)today), Body, 12.5, Hint, new Point(w - 22, 50), 240, right: true);

            // today's numbers along the bottom
            dc.DrawRectangle(Strip, null, new Rect(5, 212, w - 10, h - 217));
            double column = (w - 10) / 3;
            Stat(dc, _g.Week.Count > 0 ? _g.Week[^1].Sessions : 0, _g.Week[^1].Sessions is >= 3 and <= 10 ? "جلسات النهارده" : "جلسة النهارده", 5 + column * 2.5);
            Stat(dc, _g.Minutes, "دقيقة تركيز", 5 + column * 1.5);
            Stat(dc, _g.Streak, _g.Streak is >= 3 and <= 10 ? "أيام ورا بعض" : "يوم ورا بعض", 5 + column * 0.5);
            dc.DrawRectangle(Hair, null, new Rect(5 + column, 222, 1, 26));
            dc.DrawRectangle(Hair, null, new Rect(5 + column * 2, 222, 1, 26));
            dc.Pop();
        }

        private void Stat(DrawingContext dc, int value, string label, double centre)
        {
            var number = Format(value.ToString(CultureInfo.InvariantCulture), Figures, 21, Gold, FlowDirection.LeftToRight);
            var words = Format(label, Strong, 11, Faint, FlowDirection.RightToLeft);
            double total = number.Width + 7 + words.Width, left = centre - total / 2;
            // right to left: the number first (on the right), then the words
            dc.DrawText(number, new Point(left + words.Width + 7, 236 - number.Height / 2));
            dc.DrawText(words, new Point(left + words.Width, 237 - words.Height / 2));
        }

        private static void Dune(DrawingContext dc, Brush sand, double w, double h, double edge, (double X, double Y) a, (double X, double Y) b, (double X, double Y) c)
        {
            var g = new StreamGeometry();
            using (var s = g.Open())
            {
                s.BeginFigure(new Point(0, edge), true, true);
                s.QuadraticBezierTo(new Point(a.X, a.Y), new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2), true, true);
                s.QuadraticBezierTo(new Point(b.X, b.Y), new Point((b.X + c.X) / 2, (b.Y + c.Y) / 2), true, true);
                s.QuadraticBezierTo(new Point(c.X, c.Y), new Point(w, edge), true, true);
                s.LineTo(new Point(w, h), true, true);
                s.LineTo(new Point(0, h), true, true);
            }
            g.Freeze();
            dc.DrawGeometry(sand, null, g);
        }

        /// <summary>A date palm for <paramref name="stage"/> sessions, up to <paramref name="tallest"/> high.</summary>
        private static void Palm(DrawingContext dc, double x, double ground, double stage, double tallest, Brush[] leaves, double sway)
        {
            double grow = Math.Min(4, stage), size = tallest / 126;
            double height = tallest * Math.Min(1, 0.12 + 0.17 * grow + 0.012 * Math.Max(0, stage - 4));
            var foot = new Point(x, ground);
            var crown = new Point(x + height * 0.12, ground - height);
            var bend = new Point(x - height * 0.07, ground - height * 0.55);
            bool trunk = stage >= 0.7;
            if (trunk) Stem(dc, foot, bend, crown, 11 * size * (0.6 + 0.1 * grow), 6 * size * (0.6 + 0.1 * grow));
            var heart = trunk ? crown : new Point(x, ground - 2);

            int fronds = (int)Math.Clamp(Math.Round(3 + grow * 1.6), 3, 9);
            double reach = tallest * (0.17 + 0.055 * grow);
            for (int i = 0; i < fronds; i++)
            {
                // fanned from low left, over the top, to low right
                double spread = trunk ? 3.7 : 1.9;
                double angle = -Math.PI / 2 + (i - (fronds - 1) / 2.0) * (spread / Math.Max(1, fronds - 1)) + sway * (1 + i % 3 * 0.4);
                Frond(dc, heart, angle, reach * (i % 2 == 0 ? 1 : 0.84), leaves[i % leaves.Length], trunk ? 1 : 0.3);
            }
            if (stage >= 3.6 && trunk)
            {
                int bunch = (int)Math.Clamp((stage - 3.4) * 12, 4, 16);
                for (int i = 0; i < bunch; i++)
                {
                    int side = i % 2 == 0 ? -1 : 1, row = i / 4;
                    var at = new Point(crown.X + side * (4 + (i / 2 % 2) * 4.2) * size, crown.Y + (5 + row * 4.6 + (i / 2 % 2) * 1.5) * size);
                    dc.DrawEllipse(i % 3 == 0 ? DatesDark : Dates, null, at, 2.4 * size, 3.1 * size);
                }
            }
            dc.DrawEllipse(leaves[1], null, heart, 3.2 * size, 3.2 * size);
        }

        /// <summary>The trunk: a tapering curve ringed with the scars of old fronds.</summary>
        private static void Stem(DrawingContext dc, Point foot, Point bend, Point crown, double thick, double thin)
        {
            const int Steps = 16;
            var left = new Point[Steps + 1];
            var right = new Point[Steps + 1];
            var middle = new Point[Steps + 1];
            for (int i = 0; i <= Steps; i++)
            {
                double f = i / (double)Steps, k = 1 - f;
                var p = new Point(k * k * foot.X + 2 * k * f * bend.X + f * f * crown.X, k * k * foot.Y + 2 * k * f * bend.Y + f * f * crown.Y);
                double half = (thick + (thin - thick) * f) / 2;
                middle[i] = p;
                left[i] = new Point(p.X - half, p.Y);
                right[i] = new Point(p.X + half, p.Y);
            }
            var g = new StreamGeometry();
            using (var s = g.Open())
            {
                s.BeginFigure(left[0], true, true);
                for (int i = 1; i <= Steps; i++) s.LineTo(left[i], true, true);
                for (int i = Steps; i >= 0; i--) s.LineTo(right[i], true, true);
            }
            g.Freeze();
            dc.DrawGeometry(Trunk, null, g);
            var scar = new Pen(Scar, 1.1);
            for (int i = 1; i < Steps; i++)
            {
                var dip = new Point(middle[i].X, middle[i].Y + 2.6);
                dc.DrawLine(scar, left[i], dip);
                dc.DrawLine(scar, dip, right[i]);
            }
        }

        /// <summary>A frond: a drooping rib with leaflets down both sides.</summary>
        private static void Frond(DrawingContext dc, Point from, double angle, double length, Brush colour, double droop)
        {
            double cos = Math.Cos(angle), sin = Math.Sin(angle);
            var tip = new Point(from.X + cos * length, from.Y + sin * length * 0.7 + length * 0.55 * droop * Math.Abs(cos));
            var high = new Point(from.X + cos * length * 0.52, from.Y + sin * length * 0.86 - length * 0.2 * droop);
            var g = new StreamGeometry();
            using (var s = g.Open())
            {
                for (double f = 0.08; f < 0.97; f += 0.085)
                {
                    double k = 1 - f;
                    var p = new Point(k * k * from.X + 2 * k * f * high.X + f * f * tip.X, k * k * from.Y + 2 * k * f * high.Y + f * f * tip.Y);
                    var along = new Vector(2 * k * (high.X - from.X) + 2 * f * (tip.X - high.X), 2 * k * (high.Y - from.Y) + 2 * f * (tip.Y - high.Y));
                    if (along.LengthSquared < 0.01) continue;
                    along.Normalize();
                    var across = new Vector(-along.Y, along.X);
                    double leaf = length * 0.27 * (1 - 0.8 * Math.Abs(f - 0.42));
                    foreach (int side in new[] { -1, 1 })
                    {
                        var end = p + along * (leaf * 0.75) + across * (side * leaf * 0.62) + new Vector(0, leaf * 0.28);
                        s.BeginFigure(p - along * 1.6, true, true);
                        s.LineTo(end, true, true);
                        s.LineTo(p + along * 1.6, true, true);
                    }
                }
            }
            g.Freeze();
            dc.DrawGeometry(colour, null, g);
            var rib = new StreamGeometry();
            using (var s = rib.Open())
            {
                s.BeginFigure(from, false, false);
                s.QuadraticBezierTo(high, tip, true, true);
            }
            rib.Freeze();
            dc.DrawGeometry(null, new Pen(colour, 1.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, rib);
        }

        private static void Sparkles(DrawingContext dc, double x, double y, double t)
        {
            for (int i = 0; i < 12; i++)
            {
                double age = t - i * 0.09;
                if (age <= 0 || age > 1.6) continue;
                var at = new Point(x + Math.Sin(i * 2.4) * 46 + Math.Sin(age * 4 + i) * 3, y + Math.Cos(i * 1.7) * 18 - age * 30);
                dc.PushOpacity(Math.Max(0, 1 - age / 1.6));
                dc.DrawEllipse(Gold, null, at, 1.9, 1.9);
                dc.Pop();
            }
        }

        private FormattedText Format(string s, Typeface face, double size, Brush brush, FlowDirection flow) =>
            new(s, CultureInfo.CurrentCulture, flow, face, size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

        private void Text(DrawingContext dc, string s, Typeface face, double size, Brush brush, Point at, double width, bool right = false)
        {
            var t = Format(s, face, size, brush, FlowDirection.RightToLeft);
            t.MaxTextWidth = width; t.MaxLineCount = 1; t.Trimming = TextTrimming.CharacterEllipsis;
            t.TextAlignment = right ? TextAlignment.Left : TextAlignment.Center;      // "left" is the start edge: the right one in right-to-left text
            // with a maximum width the origin is the box's left edge: the box ends at the point (right) or sits around it
            dc.DrawText(t, new Point(right ? at.X - width : at.X - width / 2, at.Y - t.Height / 2));
        }

        private static double Ease(double t) => 1 - Math.Pow(1 - t, 3);

        private static Brush Solid(uint argb) => DarkUi.Brush(argb);

        private static Brush Gradient((uint Argb, double At) a, (uint Argb, double At) b, (uint Argb, double At)? c = null, (uint Argb, double At)? d = null, bool horizontal = false)
        {
            static GradientStop Stop((uint Argb, double At) s) => new(Color.FromArgb((byte)(s.Argb >> 24), (byte)(s.Argb >> 16), (byte)(s.Argb >> 8), (byte)s.Argb), s.At);
            var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = horizontal ? new Point(1, 0) : new Point(0, 1) };
            g.GradientStops.Add(Stop(a)); g.GradientStops.Add(Stop(b));
            if (c is { } third) g.GradientStops.Add(Stop(third));
            if (d is { } fourth) g.GradientStops.Add(Stop(fourth));
            g.Freeze();
            return g;
        }
    }
}

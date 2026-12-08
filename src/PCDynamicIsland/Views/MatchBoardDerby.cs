using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>Derby day: the two crests face to face across a bolt of gold, a countdown to kick-off and how the last meetings went.</summary>
public sealed partial class MatchBoard
{
    private void DrawDerby(DrawingContext dc, MatchView v, double w)
    {
        var m = v.Match!;
        uint home = Visible(m.HomeArgb), away = Visible(m.AwayArgb);
        if (home == away) away = Shade(away, 0.55);

        // the rivalry's name between two gold hairlines
        double title = OutCubic(P(0.1, 0.45));
        dc.PushOpacity(title);
        var name = Txt(v.Headline, 22, 900, 0xFFF2CE6B);
        double half = name.Width / 2 + 10, cx = w / 2;
        dc.DrawText(name, new Point(cx - name.Width / 2, 8 + (1 - title) * -8));
        var line = Frozen(new LinearGradientBrush(Color.FromArgb(0, 0xF2, 0xCE, 0x6B), Color.FromArgb(0xB0, 0xF2, 0xCE, 0x6B), 0));
        dc.DrawRectangle(line, null, new Rect(18, 22, Math.Max(0, cx - half - 22), 1.2));
        dc.DrawRectangle(Frozen(new LinearGradientBrush(Color.FromArgb(0xB0, 0xF2, 0xCE, 0x6B), Color.FromArgb(0, 0xF2, 0xCE, 0x6B), 0)), null, new Rect(cx + half + 4, 22, Math.Max(0, w - cx - half - 22), 1.2));
        string when = (m.StartUtc.ToLocalTime().Date == DateTime.Today ? "Today" : m.StartUtc.ToLocalTime().ToString("ddd d MMM", CultureInfo.InvariantCulture)) + " · " + Formatters.Time(m.StartUtc.ToLocalTime()) + " · " + v.League.Name;
        TextAt(dc, when, 10.5, cx, 36, 600, Dim, w - 40, 0, display: false);
        dc.Pop();

        // two sides, split by a slanted bolt
        double slide = OutCubic(P(0.2, 0.55));
        var stage = new Rect(12, 54, w - 24, 100);
        dc.PushClip(new RectangleGeometry(stage, 14, 14));
        dc.PushTransform(new TranslateTransform(-(1 - slide) * 60, 0));
        dc.DrawGeometry(Frozen(new LinearGradientBrush(Argb(0xC0, home), Argb(0x30, home), 0)), null,
            Shape(true, new Point(stage.Left - 60, stage.Top), new Point(cx + 16, stage.Top), new Point(cx - 16, stage.Bottom), new Point(stage.Left - 60, stage.Bottom)));
        dc.Pop();
        dc.PushTransform(new TranslateTransform((1 - slide) * 60, 0));
        dc.DrawGeometry(Frozen(new LinearGradientBrush(Argb(0x30, away), Argb(0xC0, away), 0)), null,
            Shape(true, new Point(cx + 16, stage.Top), new Point(stage.Right + 60, stage.Top), new Point(stage.Right + 60, stage.Bottom), new Point(cx - 16, stage.Bottom)));
        dc.Pop();
        dc.Pop();
        // the bolt down the middle
        double bolt = P(0.55, 0.3);
        if (bolt > 0)
        {
            var pts = new[] { new Point(cx + 18, stage.Top), new Point(cx + 2, stage.Top + 42), new Point(cx + 12, stage.Top + 46), new Point(cx - 18, stage.Bottom) };
            int upto = 1 + (int)Math.Floor(bolt * 3);
            for (int i = 1; i < Math.Min(pts.Length, upto + 1); i++)
            {
                dc.DrawLine(new Pen(B(0x59F2CE6B), 7) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, pts[i - 1], pts[i]);
                dc.DrawLine(new Pen(B(0xFFFFE7A8), 2.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, pts[i - 1], pts[i]);
            }
        }

        // crests coming in from both sides, names under them
        double crest = OutBack(P(0.35, 0.6));
        void Side(ImageSource? logo, string team, string tag, double x, double from, uint colour)
        {
            double px = x + (1 - crest) * from;
            dc.DrawEllipse(Glow(colour, 0.75), null, new Point(px, stage.Top + 40), 46, 46);
            if (logo != null) Img(dc, logo, new Rect(px - 30, stage.Top + 10, 60, 60));
            else TextMid(dc, tag, 22, px, stage.Top + 40, 900, White);
            TextAt(dc, team, 12, px, stage.Top + 76, 800, White, 120, 0);
        }
        Side(_homeLogo, m.Home, m.HomeTag, stage.Left + 72, -80, home);
        Side(_awayLogo, m.Away, m.AwayTag, stage.Right - 72, 80, away);

        // the countdown in the middle
        double clock = OutCubic(P(0.75, 0.4));
        if (clock > 0)
        {
            dc.PushOpacity(clock);
            var left = m.StartUtc - DateTime.UtcNow;
            var pill = new Rect(cx - 52, stage.Top + 30, 104, 40);
            dc.DrawRoundedRectangle(B(0xE6101014), new Pen(B(0x80F2CE6B), 1), pill, 12, 12);
            TextAt(dc, m.State == "pre" ? "KICK-OFF IN" : m.State == "in" ? "LIVE" : "FULL TIME", 8.5, cx, pill.Top + 4, 800, m.State == "in" ? LiveRed : Faint, 0, 0);
            string big = m.State == "pre" ? Derby.Countdown(left) : $"{m.HomeScore} – {m.AwayScore}";
            TextAt(dc, big, 16, cx, pill.Top + 15, 850, White, 0, 0, stat: true);
            dc.Pop();
        }

        // the last meetings
        var meetings = v.Meetings ?? Array.Empty<Meeting>();
        double top = stage.Bottom + 10;
        if (meetings.Count == 0) { TextAt(dc, "No earlier meetings on record", 10.5, cx, top + 20, 500, Faint, 0, 0, display: false); return; }
        TextAt(dc, "LAST MEETINGS", 9, 18, top, 800, Faint);
        var (wins, draws, losses) = Derby.Record(meetings, m.HomeId);
        TextAt(dc, $"{m.HomeTag} {wins}  ·  draws {draws}  ·  {m.AwayTag} {losses}", 10.5, w - 18, top - 1, 700, Dim, 0, 1, stat: true);
        double chip = (w - 36 - 4 * 6) / 5;
        var ordered = meetings.Take(5).Reverse().ToList();                       // oldest on the left
        for (int i = 0; i < ordered.Count; i++)
        {
            var g = ordered[i];
            double k = OutBack(P(1.0 + i * 0.1, 0.4));
            if (P(1.0 + i * 0.1, 0.4) <= 0) continue;
            var box = new Rect(18 + i * (chip + 6), top + 18 + (1 - k) * 10, chip, 34);
            uint win = g.WinnerId == m.HomeId ? home : g.WinnerId == m.AwayId ? away : 0xFF5A5A63;
            dc.DrawRoundedRectangle(B(Alpha(win, 0.28)), new Pen(B(Alpha(win, 0.95)), 1.2), box, 9, 9);
            // the score from the home side's point of view (the first side on this card)
            int mine = g.HomeId == m.HomeId ? g.HomeScore : g.AwayScore, theirs = g.HomeId == m.HomeId ? g.AwayScore : g.HomeScore;
            TextAt(dc, $"{mine}–{theirs}", 14, box.Left + chip / 2, box.Top + 3, 850, White, 0, 0);
            TextAt(dc, g.Date.ToLocalTime().ToString("MMM yy", CultureInfo.InvariantCulture), 8.5, box.Left + chip / 2, box.Top + 21, 600, Faint, 0, 0, display: false);
        }
    }

    private static Color Argb(byte a, uint rgb) => Color.FromArgb(a, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
}

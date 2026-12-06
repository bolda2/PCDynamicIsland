using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>
/// Drawn cards for people and your day: the Discord voice room (avatars, a green ring that breathes around whoever is talking, muted
/// badges) and the evening recap (screen time, bars per app in each app's colour that grow in one after another, focus sessions).
/// </summary>
public sealed class ActivityBoard : FrameworkElement
{
    public const double Width0 = 404;
    private VoiceRoom? _voice;
    private DaySummary? _day;
    private string _key = "";
    private double _t;
    private bool _running, _reduced;
    private TimeSpan _last;
    private readonly Dictionary<string, ImageSource> _avatars = new();
    private readonly Dictionary<string, double> _speakLevel = new();
    private static readonly FontFamily Display = new("Segoe UI Variable Display, Segoe UI");
    private static readonly Dictionary<uint, SolidColorBrush> Brushes = new();

    public ActivityBoard()
    {
        IsHitTestVisible = false;
        IsVisibleChanged += (_, _) => UpdateRunning();
        Unloaded += (_, _) => { if (_running) { _running = false; CompositionTarget.Rendering -= OnFrame; } };
    }

    public static (double W, double H) SizeFor(VoiceRoom? v, DaySummary? d) =>
        d != null ? (Width0, 74 + Math.Max(1, d.Top.Count) * 24 + 30) : (Width0, 136);

    public void SetVoice(VoiceRoom? v, bool reduced) => Set(v, null, reduced);
    public void SetSummary(DaySummary? d, bool reduced) => Set(null, d, reduced);

    private void Set(VoiceRoom? v, DaySummary? d, bool reduced)
    {
        string key = v != null ? "v:" + v.ChannelId : d != null ? "d:" + d.Date.ToString("yyyyMMdd", CultureInfo.InvariantCulture) : "";
        if (key != _key) { _key = key; _t = 0; }
        _voice = v; _day = d; _reduced = reduced;
        if (reduced) _t = 99;
        Visibility = v == null && d == null ? Visibility.Collapsed : Visibility.Visible;
        UpdateRunning();
        InvalidateVisual();
    }

    public void SetAvatar(string userId, ImageSource img) { _avatars[userId] = img; InvalidateVisual(); }
    public bool HasAvatar(string userId) => _avatars.ContainsKey(userId);

    private void UpdateRunning()
    {
        bool run = (_voice != null || _day != null) && !_reduced && IsVisible;
        if (run == _running) return;
        _running = run;
        if (run) { _last = TimeSpan.Zero; CompositionTarget.Rendering += OnFrame; } else CompositionTarget.Rendering -= OnFrame;
    }

    private void OnFrame(object? s, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _last || (_last != TimeSpan.Zero && (now - _last).TotalMilliseconds < FrameGate.MinMs)) return;
        double dt = _last == TimeSpan.Zero ? 0.016 : Math.Min(0.05, (now - _last).TotalSeconds);
        _last = now; _t += dt;
        // speaking rings ease in / out instead of blinking
        if (_voice != null)
            foreach (var m in _voice.Members)
            {
                _speakLevel.TryGetValue(m.Id, out var l);
                _speakLevel[m.Id] = l + ((m.Speaking ? 1 : 0) - l) * Math.Min(1, dt * 10);
            }
        if (_day != null && _t > 3) { InvalidateVisual(); _running = false; CompositionTarget.Rendering -= OnFrame; return; }
        InvalidateVisual();
    }

    private static SolidColorBrush B(uint argb)
    {
        if (!Brushes.TryGetValue(argb, out var b)) { b = new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb)); b.Freeze(); Brushes[argb] = b; }
        return b;
    }
    private static uint Alpha(uint argb, double a) => ((uint)Math.Clamp(a * 255, 0, 255) << 24) | (argb & 0xFFFFFF);
    private static double Out(double x) { x = Math.Clamp(x, 0, 1); return 1 - Math.Pow(1 - x, 3); }

    /// <summary><paramref name="stat"/>: the numbers are drawn bold and bright and their units small and quiet (when Settings > Highlight text and numbers is on).</summary>
    private void Text(DrawingContext dc, string s, double size, double x, double y, int weight, uint color, double maxW = 0, int align = -1, bool stat = false)
    {
        var ft = new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(Display, FontStyles.Normal, FontWeight.FromOpenTypeWeight(weight), FontStretches.Normal), size, B(color), 1.25);
        if (stat && StatFormat.Enabled && TextRuns.HasNumber(s))
        {
            bool gold = StatFormat.Gold && StatLook.IsNeutral(color);
            StatFormat.Apply(ft, s, size, weight, gold ? StatFormat.GoldBrush : B(StatLook.Number(color)), gold ? StatFormat.GoldUnit : B(StatLook.Unit(color)));
        }
        if (maxW > 0) { ft.MaxTextWidth = maxW; ft.MaxLineCount = 1; ft.Trimming = TextTrimming.CharacterEllipsis; }
        double w = maxW > 0 ? Math.Min(ft.WidthIncludingTrailingWhitespace, maxW) : ft.WidthIncludingTrailingWhitespace;
        dc.DrawText(ft, new Point(align < 0 ? x : align == 0 ? x - w / 2 : x - w, y));
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth; if (w <= 0) return;
        if (_voice != null) DrawVoice(dc, _voice, w);
        else if (_day != null) DrawDay(dc, _day, w);
    }

    private void DrawVoice(DrawingContext dc, VoiceRoom v, double w)
    {
        const uint Blurple = 0xFF5865F2, Talk = 0xFF23A55A;
        double k = Out(_t / 0.4);
        dc.PushOpacity(k);
        dc.DrawRoundedRectangle(B(Blurple), null, new Rect(16, 14, 26, 26), 8, 8);
        // simplified Discord controller glyph
        dc.DrawRoundedRectangle(B(0xFFFFFFFF), null, new Rect(21.5, 21.5, 15, 10), 4, 4);
        dc.DrawEllipse(B(Blurple), null, new Point(26, 26.5), 1.6, 1.8);
        dc.DrawEllipse(B(Blurple), null, new Point(32, 26.5), 1.6, 1.8);
        Text(dc, v.Name.Length > 0 ? v.Name : "Voice", 14.5, 52, 11, 700, 0xFFFFFFFF, 210);
        var talking = v.Speakers.Select(m => m.Name).ToList();
        string sub = talking.Count == 0 ? $"{v.Members.Count} in the call" : talking.Count == 1 ? $"{talking[0]} is talking" : $"{talking[0]} and {talking.Count - 1} more talking";
        Text(dc, sub, 11.5, 52, 29, 500, talking.Count > 0 ? 0xFF7CE0A0 : 0x99FFFFFF, 230);
        dc.Pop();

        int n = Math.Min(8, v.Members.Count);
        double size = 40, gap = n <= 6 ? 14 : 8, total = n * size + (n - 1) * gap, x0 = (w - total) / 2, cy = 76;
        for (int i = 0; i < n; i++)
        {
            var m = v.Members[i];
            double a = Out((_t - 0.1 - i * 0.06) / 0.35);
            if (a <= 0) continue;
            double cx = x0 + i * (size + gap) + size / 2, r = size / 2 * (0.7 + 0.3 * a);
            _speakLevel.TryGetValue(m.Id, out var lvl);
            if (_reduced) lvl = m.Speaking ? 1 : 0;
            dc.PushOpacity(a);
            if (lvl > 0.02)
            {
                double breathe = 0.5 + 0.5 * Math.Sin(_t * 7 + i);
                dc.DrawEllipse(B(Alpha(Talk, 0.22 * lvl)), null, new Point(cx, cy), r + 5 + 3 * breathe * lvl, r + 5 + 3 * breathe * lvl);
                dc.DrawEllipse(null, new Pen(B(Alpha(Talk, lvl)), 2.6), new Point(cx, cy), r + 2.5, r + 2.5);
            }
            dc.DrawEllipse(B(0xFF2B2D31), null, new Point(cx, cy), r, r);
            if (_avatars.TryGetValue(m.Id, out var img))
            {
                dc.PushClip(new EllipseGeometry(new Point(cx, cy), r, r));
                dc.DrawImage(img, new Rect(cx - r, cy - r, r * 2, r * 2));
                dc.Pop();
            }
            else Text(dc, MatchViewLayout.Initials(m.Name), 13, cx, cy - 9, 700, 0xFFFFFFFF, 0, 0);
            if (m.Muted)
            {
                var bc = new Point(cx + r * 0.72, cy + r * 0.72);
                dc.DrawEllipse(B(0xFF111214), null, bc, 8, 8);
                dc.DrawEllipse(B(m.Deafened ? 0xFFF23F43 : 0xFFDA373C), null, bc, 6.5, 6.5);
                dc.DrawLine(new Pen(B(0xFFFFFFFF), 1.6), new Point(bc.X - 3, bc.Y - 3), new Point(bc.X + 3, bc.Y + 3));
            }
            Text(dc, m.Name, 10.5, cx, cy + r + 6, m.Speaking ? 700 : 500, m.Speaking ? 0xFFFFFFFF : 0xB3FFFFFF, size + gap - 2, 0);
            dc.Pop();
        }
        if (v.Members.Count > n) Text(dc, $"+{v.Members.Count - n}", 11, w - 16, cy - 8, 600, 0x99FFFFFF, 0, 1);
    }

    private void DrawDay(DrawingContext dc, DaySummary d, double w)
    {
        double k = Out(_t / 0.4);
        dc.PushOpacity(k);
        var tint = Ambience.At(DateTime.Now);
        dc.DrawRoundedRectangle(B(tint.Argb), null, new Rect(16, 14, 26, 26), 8, 8);
        Text(dc, "☾", 15, 29, 15.5, 600, 0xFF111111, 0, 0);
        Text(dc, "Your day", 14.5, 52, 10, 700, 0xFFFFFFFF, 200);
        Text(dc, d.Headline, 11.5, 52, 28, 500, 0x99FFFFFF, w - 70, stat: true);
        dc.Pop();
        double max = Math.Max(1, d.Top.Count == 0 ? 1 : d.Top[0].Minutes), y0 = 56, barX = 140, barMax = w - barX - 70;
        for (int i = 0; i < d.Top.Count; i++)
        {
            var a = d.Top[i];
            double p = Out((_t - 0.15 - i * 0.09) / 0.6);
            if (p <= 0) continue;
            double y = y0 + i * 24;
            dc.PushOpacity(Math.Min(1, p * 1.5));
            dc.DrawEllipse(B(a.Argb), null, new Point(22, y + 9), 4, 4);
            Text(dc, a.Name, 12.5, 32, y + 1, 600, 0xFFFFFFFF, barX - 40);
            dc.DrawRoundedRectangle(B(0x14FFFFFF), null, new Rect(barX, y + 4, barMax, 10), 5, 5);
            double bw = Math.Max(10, barMax * a.Minutes / max) * p;
            var g = new LinearGradientBrush(Color.FromArgb(0xFF, (byte)(a.Argb >> 16), (byte)(a.Argb >> 8), (byte)a.Argb),
                Color.FromArgb(0x99, (byte)(a.Argb >> 16), (byte)(a.Argb >> 8), (byte)a.Argb), 0);
            dc.DrawRoundedRectangle(g, null, new Rect(barX, y + 4, bw, 10), 5, 5);
            Text(dc, Formatters.Duration(TimeSpan.FromMinutes(a.Minutes)), 11.5, w - 16, y + 1, 600, 0xCCFFFFFF, 0, 1, stat: true);
            dc.Pop();
        }
        double fy = y0 + Math.Max(1, d.Top.Count) * 24 + 4;
        dc.PushOpacity(Out((_t - 0.7) / 0.5));
        string focus = d.FocusSessions > 0 ? $"🎯 {d.FocusSessions} focus session{(d.FocusSessions == 1 ? "" : "s")} · {Formatters.Duration(TimeSpan.FromMinutes(d.FocusMinutes))} deep work" : "No focus sessions today - Ctrl+Alt+F starts one";
        Text(dc, focus, 11.5, 16, fy, 500, 0xB3FFFFFF, w - 32, stat: true);
        dc.Pop();
    }
}

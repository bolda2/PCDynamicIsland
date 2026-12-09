using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>"Ask your PC": type a question (Arabic or English) or tap one of the ready ones; the answers come from a reading of this
/// PC, with buttons that open the right Windows page.</summary>
public sealed class AskWindow : Window
{
    private readonly Func<string, Task<PcAnswer>> _answer;
    private readonly StackPanel _thread = new() { Margin = new Thickness(16, 4, 16, 8) };
    private readonly ScrollViewer _scroll;
    private readonly TextBox _input;

    private static readonly string[] Ready =
        { "ليه الجهاز بطيء؟", "إيه اللي واكل الرام؟", "الحرارة عاملة إيه؟", "المساحة", "النت", "بيفتح مع ويندوز", "ليه اللعبة قفلت؟", "التقرير الأسبوعي", "لخّص المقال", "لينكات النهارده", "فين الملف اللي نزلته امبارح؟" };

    public AskWindow(Func<string, Task<PcAnswer>> answer)
    {
        _answer = answer;
        Title = "اسأل جهازك"; Width = 520; Height = 700; MinWidth = 420; MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        DarkUi.Dress(this);

        var head = new StackPanel { Margin = new Thickness(18, 14, 18, 8) };
        head.Children.Add(DarkUi.T("اسأل جهازك", 20, DarkUi.GoldInk, FontWeights.Bold, true));
        head.Children.Add(DarkUi.T("كل حاجة بتتقرا من جهازك ومبتخرجش منه.", 11.5, DarkUi.Faint));
        var chips = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        foreach (var q in Ready)
        {
            var b = DarkUi.Button(q, () => Ask(q));
            b.Margin = new Thickness(6, 0, 0, 6);
            chips.Children.Add(b);
        }
        head.Children.Add(chips);

        _input = new TextBox
        {
            Background = DarkUi.Brush(0x14FFFFFF), Foreground = DarkUi.Ink, CaretBrush = DarkUi.GoldInk, BorderThickness = new Thickness(1),
            BorderBrush = DarkUi.Brush(0x40F2CE6B), FontSize = 14, Padding = new Thickness(10, 6, 10, 6), VerticalContentAlignment = VerticalAlignment.Center,
        };
        _input.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Send(); } };
        var send = DarkUi.Button("اسأل", Send, true, 70);
        send.Height = 34; send.Margin = new Thickness(8, 0, 0, 0);
        var bottom = new DockPanel { Margin = new Thickness(16, 6, 16, 14) };
        DockPanel.SetDock(send, Dock.Left); bottom.Children.Add(send);
        bottom.Children.Add(_input);

        _scroll = new ScrollViewer { Content = _thread, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var root = new DockPanel { FlowDirection = FlowDirection.RightToLeft };
        DockPanel.SetDock(head, Dock.Top); root.Children.Add(head);
        DockPanel.SetDock(bottom, Dock.Bottom); root.Children.Add(bottom);
        root.Children.Add(_scroll);
        Content = root;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Loaded += (_, _) => _input.Focus();
    }

    private void Send()
    {
        string q = _input.Text.Trim();
        if (q.Length == 0) return;
        _input.Clear();
        Ask(q);
    }

    public async void Ask(string question)
    {
        var mine = new Border
        {
            Background = DarkUi.Brush(0x33F2CE6B), CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0, 10, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left, Child = DarkUi.T(question, 13, DarkUi.Ink, FontWeights.SemiBold),
        };
        _thread.Children.Add(mine);
        var wait = DarkUi.T("بفحص…", 12.5, DarkUi.Soft);
        wait.Margin = new Thickness(4, 8, 0, 0);
        _thread.Children.Add(wait);
        _scroll.ScrollToEnd();
        PcAnswer a;
        try { a = await _answer(question); }
        catch (Exception ex) { Logger.Info("Ask: " + ex.GetType().Name); a = new PcAnswer("حصلت مشكلة وأنا بفحص", new[] { "جرّب تاني." }, Array.Empty<(string, string)>()); }
        _thread.Children.Remove(wait);
        Add(a);
    }

    /// <summary>An answer (or a report) added to the conversation.</summary>
    public void Add(PcAnswer a)
    {
        if (a.Card != null)
        {
            var report = new Border { Background = DarkUi.Card, CornerRadius = new CornerRadius(14), Padding = new Thickness(12), Margin = new Thickness(0, 8, 0, 0), Child = new CheckupView(a.Card, Open, roomy: true) };
            _thread.Children.Add(report);
            Dispatcher.BeginInvoke(new Action(() => report.BringIntoView()), System.Windows.Threading.DispatcherPriority.Loaded);
            return;
        }
        var body = new StackPanel();
        var title = DarkUi.T(a.Title, 15, DarkUi.GoldInk, FontWeights.Bold, true);
        title.TextWrapping = TextWrapping.Wrap;
        body.Children.Add(title);
        foreach (var line in a.Lines)
        {
            var t = new TextBox
            {
                Text = line, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                Foreground = line.StartsWith('⚠') ? DarkUi.Brush(0xFFFFD27A) : DarkUi.Ink, FontSize = 13, Margin = new Thickness(-2, 5, 0, 0), Padding = new Thickness(0),
                FlowDirection = Summarizer.IsArabic(line) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
            };
            body.Children.Add(t);
        }
        foreach (var hit in a.Hits ?? Array.Empty<MemoryHit>()) body.Children.Add(HitRow(hit));
        if (a.Actions.Count > 0)
        {
            var row = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            foreach (var (label, open) in a.Actions)
            {
                var b = DarkUi.Button(label, () => Open(open));
                b.Margin = new Thickness(6, 0, 0, 4);
                row.Children.Add(b);
            }
            body.Children.Add(row);
        }
        var card = new Border { Background = DarkUi.Card, CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 11, 14, 12), Margin = new Thickness(0, 8, 0, 0), Child = body };
        _thread.Children.Add(card);
        Dispatcher.BeginInvoke(new Action(() => card.BringIntoView()), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>Something found in the memory: what it is, when and from where, and buttons to open or copy it.</summary>
    private static UIElement HitRow(MemoryHit hit)
    {
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = DarkUi.T(hit.Title, 13, DarkUi.Ink, FontWeights.SemiBold);
        title.TextWrapping = TextWrapping.Wrap; title.MaxHeight = 38;
        title.FlowDirection = Summarizer.IsArabic(hit.Title) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        title.HorizontalAlignment = HorizontalAlignment.Left;      // the window is mirrored: this lines every title up on the right
        words.Children.Add(title);
        var detail = DarkUi.T(hit.Detail, 11.5, DarkUi.Faint);
        detail.Margin = new Thickness(0, 2, 0, 0);
        words.Children.Add(detail);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        if (hit.Open.Length > 0) buttons.Children.Add(DarkUi.Button("افتح", () => OpenFound(hit.Open), true, 48));
        var copy = DarkUi.Button("انسخ", () => { try { Clipboard.SetText(hit.Copy); } catch (Exception ex) { Logger.Info("Copy: " + ex.GetType().Name); } }, false, 48);
        copy.Margin = new Thickness(6, 0, 0, 0);
        buttons.Children.Add(copy);
        var row = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        DockPanel.SetDock(buttons, Dock.Right);          // the far side: the left edge in this right-to-left window
        row.Children.Add(buttons);
        row.Children.Add(words);
        return row;
    }

    /// <summary>A remembered web link opens in the browser; a file is shown selected in its folder (never run from here).</summary>
    private static void OpenFound(string what)
    {
        try
        {
            if (Uri.TryCreate(what, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps))
                Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true });
            else if (System.IO.File.Exists(what))
                Process.Start("explorer.exe", $"/select,\"{what}\"");
        }
        catch (Exception ex) { Logger.Info("Open from memory: " + ex.GetType().Name); }
    }

    private static void Open(string what)
    {
        try
        {
            if (what.StartsWith("copy:", StringComparison.Ordinal)) { Clipboard.SetText(what[5..]); return; }
            var psi = what.StartsWith("shell:", StringComparison.Ordinal) ? new ProcessStartInfo("explorer.exe", what) : new ProcessStartInfo(what) { UseShellExecute = true };
            Process.Start(psi);
        }
        catch (Exception ex) { Logger.Info("Open from Ask: " + ex.GetType().Name); }
    }
}

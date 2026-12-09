using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>A checked link: the card to show, the two-word answer, what it rests on, and where it ends up when it sends you elsewhere.</summary>
public sealed record LinkAnswer(LinkShow Show, string Word, string Note, string Final);

/// <summary>"Safe or not?": paste a link and read the answer. Checking starts by itself when a link is pasted or typed.</summary>
public sealed class LinkBoxWindow : Window
{
    private readonly Func<string, Task<LinkAnswer?>> _check;
    private readonly TextBox _input;
    private readonly TextBlock _hint;
    private readonly StackPanel _result = new() { Margin = new Thickness(20, 4, 20, 8) };
    private readonly DispatcherTimer _pause = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private string _checked = "";
    private int _run;

    public LinkBoxWindow(Func<string, Task<LinkAnswer?>> check)
    {
        _check = check;
        Title = "آمن ولا لأ؟"; Width = 520; Height = 600; MinWidth = 440; MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        DarkUi.Dress(this);

        var head = new StackPanel { Margin = new Thickness(20, 16, 20, 10) };
        head.Children.Add(DarkUi.T("آمن ولا لأ؟", 23, DarkUi.GoldInk, FontWeights.Bold, true));
        head.Children.Add(DarkUi.T("الصق أي لينك وأنا أفحصه قبل ما تفتحه.", 12.5, DarkUi.Soft));

        _input = new TextBox
        {
            Background = DarkUi.Brush(0x12FFFFFF), Foreground = DarkUi.Ink, CaretBrush = DarkUi.GoldInk, BorderThickness = new Thickness(1),
            BorderBrush = DarkUi.Brush(0x59F2CE6B), FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 13.5,
            Padding = new Thickness(10, 9, 10, 9), VerticalContentAlignment = VerticalAlignment.Center, FlowDirection = FlowDirection.LeftToRight,
        };
        _hint = new TextBlock { Text = "https://…", Foreground = DarkUi.Faint, FontFamily = _input.FontFamily, FontSize = 13.5, Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, FlowDirection = FlowDirection.LeftToRight };
        var field = new Grid { FlowDirection = FlowDirection.LeftToRight };
        field.Children.Add(_input);
        field.Children.Add(_hint);
        var paste = DarkUi.Button("الصق", Paste, true, 68);
        paste.Height = 38; paste.Margin = new Thickness(8, 0, 0, 0);
        var bar = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(paste, Dock.Right);        // the left end in this right-to-left window
        bar.Children.Add(paste);
        bar.Children.Add(field);
        head.Children.Add(bar);

        var foot = DarkUi.T("الفحص على جهازك. Cloudflare بياخد اسم الموقع بس، ولو اللينك مش باين إنه مزيف بشوف بيحوّلك على فين.", 11, DarkUi.Faint);
        foot.TextWrapping = TextWrapping.Wrap;
        foot.Margin = new Thickness(20, 4, 20, 14);

        var root = new DockPanel { FlowDirection = FlowDirection.RightToLeft };
        DockPanel.SetDock(head, Dock.Top); root.Children.Add(head);
        DockPanel.SetDock(foot, Dock.Bottom); root.Children.Add(foot);
        root.Children.Add(new ScrollViewer { Content = _result, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;

        _input.TextChanged += (_, _) =>
        {
            _hint.Visibility = _input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            _pause.Stop(); _pause.Start();
        };
        _input.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; _checked = ""; Run(); } };
        _pause.Tick += (_, _) => Run();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Loaded += (_, _) => _input.Focus();
        Closed += (_, _) => _pause.Stop();
    }

    /// <summary>Fills the box with a link and checks it.</summary>
    public void Put(string text)
    {
        _input.Text = text.Trim();
        _input.CaretIndex = _input.Text.Length;
        _checked = "";
        Run();
    }

    private void Paste()
    {
        try { if (Clipboard.ContainsText()) Put(Clipboard.GetText()); }
        catch (Exception ex) { Logger.Info("Paste: " + ex.GetType().Name); }
    }

    private async void Run()
    {
        _pause.Stop();
        string text = _input.Text.Trim();
        if (text == _checked) return;
        _checked = text;
        int run = ++_run;
        if (LinkCheck.Typed(text) == null)
        {
            _result.Children.Clear();
            if (text.Length > 3) _result.Children.Add(Plain("ده مش شكله لينك لسه."));
            return;
        }
        _result.Children.Clear();
        _result.Children.Add(Plain("بفحص…"));
        LinkAnswer? answer = null;
        try { answer = await _check(text); }
        catch (Exception ex) { Logger.Info("Link box: " + ex.GetType().Name); }
        if (run != _run) return;                       // something newer was typed meanwhile
        _result.Children.Clear();
        if (answer == null) { _result.Children.Add(Plain("معرفتش أقرا اللينك ده.")); return; }
        Show(answer);
    }

    private static TextBlock Plain(string s)
    {
        var t = DarkUi.T(s, 13, DarkUi.Soft);
        t.Margin = new Thickness(0, 18, 0, 0);
        return t;
    }

    private void Show(LinkAnswer a)
    {
        var v = a.Show.Verdict;
        var risk = a.Word == "مش موجود" ? LinkRisk.Short : v.Risk;
        var accent = LinkCardView.Accent(risk);
        var tone = new SolidColorBrush(accent);
        var badge = new Grid { Width = 66, Height = 66, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Top };
        badge.Children.Add(new Ellipse { Fill = new SolidColorBrush(Color.FromArgb(0x22, accent.R, accent.G, accent.B)), Stroke = tone, StrokeThickness = 2.4 });
        badge.Children.Add(new TextBlock { Text = LinkCardView.Glyph(risk), FontFamily = DarkUi.Icons, FontSize = 28, Foreground = tone, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(DarkUi.T(a.Word, 30, tone, FontWeights.Bold, true));
        var note = DarkUi.T(a.Note, 13, DarkUi.Soft);
        note.TextWrapping = TextWrapping.Wrap;
        words.Children.Add(note);
        var top = new DockPanel { Margin = new Thickness(0, 12, 0, 2) };
        DockPanel.SetDock(badge, Dock.Left);
        top.Children.Add(badge);
        top.Children.Add(words);
        _result.Children.Add(top);

        if (a.Final.Length > 0)
        {
            var goes = DarkUi.T("اللينك بيحوّلك على العنوان ده:", 12, DarkUi.Faint);
            goes.Margin = new Thickness(0, 12, 0, -4);
            _result.Children.Add(goes);
        }
        _result.Children.Add(new LinkCardView(a.Show, header: false));

        if (v.Risk != LinkRisk.Fine || a.Word != "شكله آمن") return;
        var open = DarkUi.Button("افتحه في المتصفح", () =>
        {
            try { Process.Start(new ProcessStartInfo(new Uri(v.Url).AbsoluteUri) { UseShellExecute = true }); }
            catch (Exception ex) { Logger.Info("Open checked link: " + ex.GetType().Name); }
        }, true, 150);
        open.Height = 32; open.Margin = new Thickness(0, 14, 0, 0); open.HorizontalAlignment = HorizontalAlignment.Left;
        _result.Children.Add(open);
    }
}

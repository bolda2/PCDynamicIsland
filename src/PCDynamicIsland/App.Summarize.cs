using System;
using System.Collections.Generic;
using System.Linq;
using PCDynamicIsland.Core;
using PCDynamicIsland.Modules;

namespace PCDynamicIsland;

/// <summary>"Sum up this article": the page in the browser in front, a copied link or copied text. The telling sentences at once, then a
/// summary written by the model on this PC when there is one.</summary>
public sealed partial class App
{
    private bool _summarizing;

    private async void SummarizeNow(string? url = null)
    {
        if (_summarizing) return;
        _summarizing = true;
        try
        {
            string? text = null;
            url ??= await BrowserPage.UrlAsync();
            if (url == null)
            {
                string clip = ClipboardText().Trim();
                if (Uri.TryCreate(clip, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https")) url = clip;
                else if (clip.Length >= 300 && !ClipboardClassifier.LooksSensitive(clip)) text = clip;
            }
            string key = "sum:" + (url ?? text ?? "").GetHashCode();
            if (url == null && text == null)
            {
                _mgr.Show(SummaryCard(key, "ألخّص إيه؟", "افتح المقال في المتصفح، أو انسخ رابطه أو كلامه، ودوس Ctrl+Alt+S", new List<string>(), url), false);
                return;
            }
            _mgr.Show(SummaryCard(key, "بقرا المقال…", url != null ? new Uri(url).Host : "الكلام اللي ناسخه", new List<string>(), url), false);
            string title = "";
            if (text == null)
            {
                var page = await ArticleReader.FetchAsync(url!);
                if (page == null || page.Value.Text.Length < 400)
                {
                    ShowSummary(SummaryCard(key, "مقدرتش أقرا الصفحة", "يمكن محتاجة تسجيل دخول. انسخ الكلام (Ctrl+A ثم Ctrl+C) ودوس Ctrl+Alt+S تاني", new List<string>(), url));
                    return;
                }
                (title, text) = page.Value;
            }
            if (title.Length == 0) title = "الخلاصة";
            var points = Summarizer.Summarize(text, title);
            bool model = _s.LocalAiSummaries && LocalAi.Available && _games.Current == null && !_gameLite;
            ShowSummary(SummaryCard(key, title, model ? "⏳ الموديل اللي على جهازك بيكتب خلاصة أحسن…" : "أهم الجمل من المقال", points, url));
            if (!model) return;
            var written = await _ai.AskAsync("لخّص المقال في 3 نقاط قصيرة وواضحة بالعربي. كل نقطة في سطر لوحدها وتبدأ بـ •. من غير أي مقدمة أو خاتمة.",
                title + "\n\n" + text[..Math.Min(text.Length, 9000)]);
            var lines = (written ?? "").Split('\n').Select(l => l.Trim().TrimStart('•', '-', '*', ' ')).Where(l => l.Length > 8).Take(4).ToList();
            if (lines.Count > 0) ShowSummary(SummaryCard(key, title, "ملخّص بموديل على جهازك", lines, url));
            else ShowSummary(SummaryCard(key, title, "أهم الجمل من المقال", points, url));
        }
        catch (Exception ex) { Logger.Info("Summary: " + ex.GetType().Name); }
        finally { _summarizing = false; }
    }

    private static string ClipboardText()
    {
        try { return System.Windows.Clipboard.ContainsText() ? System.Windows.Clipboard.GetText() : ""; }
        catch { return ""; }
    }

    private IslandRequest SummaryCard(string key, string title, string status, IReadOnlyList<string> points, string? url)
    {
        string body = Summarizer.Bullets(points);
        return new IslandRequest(IslandKind.Launcher, 3, key, 60, Formatters.Truncate(title, 60), status, Glyph: "\uE8A5", Body: body,
            Action1: points.Count > 0 ? "نسخ" : "", OnAction1: () => { try { _clip.CopyAgain(title + "\n" + body); } catch { } },
            Action2: url != null && points.Count > 0 ? "فتح" : "", OnAction2: url != null ? () => OpenUrl(url) : null,
            Tall: true, Rtl: Summarizer.IsArabic(status + body));
    }

    private void ShowSummary(IslandRequest card)
    {
        if (_island.ShowingKey == card.Key) { _island.RefreshWidget(card); _mgr.KeepOpen(card, card.Seconds); }
        else _mgr.Show(card, false);
    }

    /// <summary>Terminal preview (<c>--widget summary-demo</c>), with a made-up article.</summary>
    private void DemoSummary()
    {
        const string title = "A coating that keeps solar panels clean";
        const string text = "Researchers in Alexandria say a new coating keeps solar panels working better in dusty weather. In a six-month desert test, coated panels lost only 4 percent of their output between cleanings, while ordinary panels lost 19 percent.\nThe coating is made of silica particles that let dust slide off when the panel is tilted. It adds about 2 percent to the price of a panel.\nThe team plans a larger trial with a power company next spring, and says the same idea could work on car windows.";
        _mgr.Show(SummaryCard("sum:demo", title, "أهم الجمل من المقال", Summarizer.Summarize(text, title), null), false);
    }
}

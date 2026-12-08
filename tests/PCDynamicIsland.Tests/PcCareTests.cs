using System;
using System.Collections.Generic;
using System.Linq;
using PCDynamicIsland.Core;
using Xunit;

namespace PCDynamicIsland.Tests;

public class PcCareTests
{
    private static PcSnapshot Snap(double cpu = 10, double ramShare = 0.4, double? cpuTemp = 55, TimeSpan? up = null, params DriveUse[] drives) => new(
        cpu, (long)(16L * 1024 * 1024 * 1024 * ramShare), 16L * 1024 * 1024 * 1024,
        new[] { new ProcUse("Chrome", 3L << 30, 2, 14), new ProcUse("Discord", 1L << 30, 1, 5) }, new[] { new ProcUse("Chrome", 3L << 30, 61, 14) },
        drives.Length > 0 ? drives : new[] { new DriveUse("C:", 200L << 30, 500L << 30) }, up ?? TimeSpan.FromHours(5),
        new[] { new StartupApp("Steam", true), new StartupApp("Discord", true), new StartupApp("Spotify", false) }, cpuTemp, 60, 25, 100L << 20, 0, false);

    [Theory]
    [InlineData("ليه الجهاز بطيء؟", PcQuestion.Slow)]
    [InlineData("الكمبيوتر بيهنج", PcQuestion.Slow)]
    [InlineData("النت بطيء ليه", PcQuestion.Net)]
    [InlineData("إيه اللي واكل الرام", PcQuestion.Ram)]
    [InlineData("الحرارة عاملة ايه", PcQuestion.Heat)]
    [InlineData("الهارد مليان", PcQuestion.Disk)]
    [InlineData("اللعبة قفلت لوحدها", PcQuestion.Crash)]
    [InlineData("why did my game crash", PcQuestion.Crash)]
    [InlineData("التقرير الأسبوعي", PcQuestion.Report)]
    [InlineData("لخّص المقال", PcQuestion.Summarize)]
    [InlineData("بيفتح مع ويندوز ايه", PcQuestion.Startup)]
    [InlineData("what's your favourite colour", PcQuestion.Unknown)]
    public void QuestionsAreUnderstood(string q, PcQuestion expected) => Assert.Equal(expected, AskPc.Understand(q));

    [Fact]
    public void ASlowPcIsExplainedByWhatIsActuallyWrong()
    {
        var busy = AskPc.Answer(PcQuestion.Slow, Snap(cpu: 92, ramShare: 0.9, drives: new DriveUse("C:", 5L << 30, 500L << 30)));
        Assert.Contains(busy.Lines, l => l.Contains("Chrome") && l.Contains("61%"));
        Assert.Contains(busy.Lines, l => l.Contains("C:"));
        Assert.Contains(busy.Actions, a => a.Open == "taskmgr");
        var fine = AskPc.Answer(PcQuestion.Slow, Snap());
        Assert.Equal("الجهاز شكله كويس", fine.Title);
        Assert.Contains("Chrome", string.Join(" ", AskPc.Answer(PcQuestion.Ram, Snap()).Lines));
        Assert.Equal("مش قادر أقرا الحرارة", AskPc.Answer(PcQuestion.Heat, Snap(cpuTemp: null) with { GpuTemp = null }).Title);
        Assert.Contains("برنامج", AskPc.Answer(PcQuestion.Startup, Snap()).Title);
    }

    private static List<ThermalDay> Days(int count, Func<int, double> load, double outdoor = 20) => Enumerable.Range(0, count).Select(i =>
    {
        var d = new ThermalDay { Day = new DateTime(2026, 9, 1).AddDays(i).ToString("yyyy-MM-dd") };
        for (int j = 0; j < 8; j++) d.Add(load(i), 90, load(i) + 5, 95, outdoor);
        return d;
    }).ToList();

    [Fact]
    public void DustShowsAsHeatUnderTheSameLoad()
    {
        Assert.Equal(DustLevel.Collecting, ThermalTrend.Check(Days(10, _ => 65)).Level);
        Assert.Equal(DustLevel.Fine, ThermalTrend.Check(Days(45, _ => 65)).Level);
        var dusty = ThermalTrend.Check(Days(45, i => i > 30 ? 77 : 65));
        Assert.Equal(DustLevel.Dusty, dusty.Level);
        Assert.InRange(dusty.Rise, 11, 13);
        // a hotter summer explains part of it
        var hot = Days(14, _ => 65, 18).Concat(Days(45, _ => 70, 34).Skip(14)).ToList();
        Assert.Equal(DustLevel.Fine, ThermalTrend.Check(hot).Level);
        var rest = new ThermalDay();
        rest.Add(40, 10, 38, 5, null);
        Assert.Equal(1, rest.CpuIdleCount);
        Assert.Equal(0, rest.CpuLoadCount);
    }

    [Fact]
    public void TheDoctorPutsWhatNeedsYouFirst()
    {
        var items = PcDoctor.Check(Snap(up: TimeSpan.FromDays(9), drives: new DriveUse("D:", 10L << 30, 500L << 30)), Days(10, _ => 60),
            new DustCheck(DustLevel.Collecting, 0, "", 10), new[] { new CrashInfo(DateTime.UtcNow, CrashKind.Crash, "game.exe") });
        Assert.True(items[0].Attention);
        Assert.Contains(items, i => i.Kind == DoctorKind.Disk && i.Attention);
        Assert.Contains(items, i => i.Detail == "game");
        Assert.Contains("game", PcDoctor.Report(items).Lines);
        Assert.Equal(PcDoctor.Headline(items), PcDoctor.Report(items).Title.Replace("تقرير الأسبوع · ", ""));
        Assert.Equal("كله تمام الأسبوع ده", PcDoctor.Headline(new[] { new DoctorItem(false, DoctorKind.Ram, "x", "x") }));
        // the card: the most pressing three, one line each with its number and its fix; the rest of the good news in a quiet line
        var card = PcDoctor.Card(items);
        Assert.Equal(items.Count(i => i.Attention), card.Count);
        Assert.InRange(card.Rows.Count, 1, 3);
        Assert.Contains("D", card.Rows[0].Title);                         // a filling disk first
        Assert.Equal("98%", card.Rows[0].Value);                          // how full
        Assert.Contains("10 GB", card.Rows[0].Detail);
        Assert.InRange(card.Rows[0].Bar, 0.97, 0.99);
        Assert.Equal("ms-settings:storagesense", card.Rows[0].Open);
        Assert.Contains(card.Fine, f => f.StartsWith("برامج البدء"));
        Assert.Equal(card.Count, PcDoctor.Report(items).Card!.Rows.Count);
        Assert.Equal("تعريف الصوت (Realtek)", PcDoctor.FriendlyApp("RtkAudUService64.exe"));
        Assert.True(PcDoctor.Due("", DateTime.Today));
        Assert.True(PcDoctor.Due("2026-12-01", new DateTime(2026, 12, 8)));
        Assert.False(PcDoctor.Due("2026-12-02", new DateTime(2026, 12, 8)));
    }

    [Fact]
    public void AGameCrashIsExplainedFromWindowsOwnNotes()
    {
        var since = DateTime.UtcNow.AddHours(-1);
        var events = new[]
        {
            new CrashInfo(DateTime.UtcNow.AddMinutes(-3), CrashKind.Crash, "other.exe", "x.dll", "c0000005"),
            new CrashInfo(DateTime.UtcNow.AddMinutes(-2), CrashKind.Crash, "fc27.exe", "amdxc64.dll", "c0000005"),
            new CrashInfo(DateTime.UtcNow.AddHours(-5), CrashKind.Crash, "valorant.exe", "", ""),
        };
        var info = CrashReason.Explain(events, "FC27", since)!;
        Assert.Equal("fc27.exe", info.App);
        Assert.Contains("AMD", CrashReason.Describe(info).Cause);
        Assert.Null(CrashReason.Explain(events, "valorant", since));               // its crash was before the session
        var reset = new[] { new CrashInfo(DateTime.UtcNow, CrashKind.GpuReset, "", "amdkmdag") };
        Assert.Equal(CrashKind.GpuReset, CrashReason.Explain(reset, "valorant", since)!.Kind);
        Assert.Contains("Visual C++", CrashReason.Describe(new CrashInfo(DateTime.UtcNow, CrashKind.Crash, "g.exe", "VCRUNTIME140.dll", "c0000005")).Cause);
        Assert.Contains("الذاكرة", CrashReason.Describe(new CrashInfo(DateTime.UtcNow, CrashKind.Crash, "g.exe", "g.exe", "0xc0000005")).Cause);
        Assert.Contains("c0000005", CrashReason.Detail(new CrashInfo(DateTime.UtcNow, CrashKind.Crash, "g.exe", "g.exe", "c0000005")));
    }

    [Fact]
    public void AnArticleIsReadOutOfItsPageAndItsMainSentencesPicked()
    {
        string html = "<html><head><title>Site - ignored</title><meta property=\"og:title\" content=\"Dust and solar panels\"></head><body>" +
            "<nav><p>Home News Sport and many other links that should never appear in the article text at all</p></nav>" +
            "<article><h2>The coating</h2><p>Researchers say a new coating keeps solar panels clean in dusty weather &amp; wind for months.</p>" +
            "<p>In a desert test coated solar panels lost only four percent of output between cleanings this year.</p>" +
            "<p>The weather in the region was pleasant and visitors enjoyed their lunch near the river bank.</p>" +
            "<p>The coating lets dust slide off the panels when they are tilted, so cleaning panels happens less.</p>" +
            "<p>A power company will test the dust coating on thousands of solar panels next spring.</p></article>" +
            "<script>var x = '<p>not text, this is code that should be dropped entirely from the page</p>';</script></body></html>";
        var (title, text) = Summarizer.ExtractArticle(html);
        Assert.Equal("Dust and solar panels", title);
        Assert.DoesNotContain("Home News", text);
        Assert.DoesNotContain("this is code", text);
        Assert.Contains("& wind", text);
        var points = Summarizer.Summarize(text, title);
        Assert.Equal(3, points.Count);
        Assert.DoesNotContain(points, p => p.Contains("lunch"));
        Assert.True(points.Select(p => text.IndexOf(p, StringComparison.Ordinal)).SequenceEqual(points.Select(p => text.IndexOf(p, StringComparison.Ordinal)).OrderBy(i => i)));
        Assert.StartsWith("• ", Summarizer.Bullets(points));
        Assert.True(Summarizer.IsArabic("الدراسة بتقول إن الطلاء بيمنع التراب"));
        Assert.False(Summarizer.IsArabic(title));
    }

    [Theory]
    [InlineData("https://www.bbc.com/news/world-middle-east-12345678", true)]
    [InlineData("https://www.aljazeera.net/economy/2026/12/8/some-long-article-title", true)]
    [InlineData("https://www.youtube.com/watch?v=abc", false)]
    [InlineData("https://example.com/", false)]
    [InlineData("https://example.com/files/setup-tool-1.0.exe", false)]
    [InlineData("just some words https://a.com/b-c-d-e-f-g", false)]
    [InlineData("https://example.com/account/reset-password?token=abc123def456", false)]
    public void OnlyArticleLinksOfferASummary(string text, bool article)
    {
        Assert.Equal(article, Summarizer.LooksLikeArticle(text));
        Assert.Equal(article, SmartClip.Analyze(text).Kind == ClipKind.Article);
    }
}

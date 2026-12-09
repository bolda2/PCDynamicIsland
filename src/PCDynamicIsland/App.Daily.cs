using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using PCDynamicIsland.Core;
using PCDynamicIsland.Modules;
using PCDynamicIsland.Views;

namespace PCDynamicIsland;

/// <summary>Everyday helpers: fake links, the iftar cannon, the focus garden and the app's own download counts.</summary>
public sealed partial class App
{
    private readonly DispatcherTimer _iftarTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly DispatcherTimer _downloadTimer = new() { Interval = TimeSpan.FromHours(3) };
    private readonly HashSet<string> _iftarSaid = new();
    private LiveActivity? _iftarChip;
    private (double Lat, double Lon, string Place)? _iftarPlace;
    private DateTime _iftarPlaceAt = DateTime.MinValue;
    private bool _iftarBusy;
    private FocusGarden _gardenBook = new();
    private DownloadLog _downloadLog = new();
    private static string GardenPath => Path.Combine(Logger.Dir, "garden.json");
    private static string DownloadPath => Path.Combine(Logger.Dir, "downloads.json");

    private void InitDaily()
    {
        _gardenBook = FocusGarden.FromJson(ReadText(GardenPath));
        _downloadLog = DownloadLog.FromJson(ReadText(DownloadPath));
        _iftarTimer.Tick += (_, _) => CheckIftar();
        _iftarTimer.Start();
        _downloadTimer.Tick += (_, _) => WatchDownloads();
        _downloadTimer.Start();
        After(150, WatchDownloads);
        _bus.Subscribe<FocusTick>(f => UI(() => GardenTick(f)));
        _island.LinkBoxHotkey += () => OpenLinkBox();
        _island.RightClicked += () => { if (_s.LinkCheck) OpenLinkBox(); };
        _island.LinkDragEnter += () => { if (_island.ShowingKey != "link:drop") _mgr.Show(new IslandRequest(IslandKind.Clipboard, 3, "link:drop", 8, "سيبه هنا", "وأقولك آمن ولا لأ", Glyph: "\uE71B", Rtl: true), true); };
        _island.LinkDropped += CheckDropped;
        _bus.Subscribe<NotificationPosted>(n => UI(() =>
        {
            if (n.Source is "focus" or "reminder" or "reminder-set" or "timer" or "settings") return;
            CheckLinkIn(n.Title + " " + n.Message, n.Title);
        }));
    }

    private static string? ReadText(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path) : null; }
        catch (Exception ex) { Logger.Info("Reading " + Path.GetFileName(path) + ": " + ex.GetType().Name); return null; }
    }

    private static void WriteText(string path, string text)
    {
        try { Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, text); }
        catch (Exception ex) { Logger.Info("Saving " + Path.GetFileName(path) + ": " + ex.GetType().Name); }
    }

    // ------------------------------------------------------------------ fake links
    private readonly Dictionary<string, (CloudSays Says, DateTime At)> _cloudSaid = new();
    private LinkBoxWindow? _linkBox;

    /// <summary>A copied or received text with a link that looks wrong gets a warning; Cloudflare is asked about the site as well, and
    /// a site it blocks gets one even when the spelling looked fine. True when a card went out at once.</summary>
    private bool CheckLinkIn(string text, string from)
    {
        if (!_s.LinkCheck || LinkCheck.FirstLink(text) is not { } url || LinkCheck.Check(url) is not { } v) return false;
        // a long text that merely contains a link only speaks up when the link is really bad
        bool show = v.Risk != LinkRisk.Fine && (v.Risk == LinkRisk.Fake || text.Length <= 300);
        if (show)
        {
            _mgr.Submit(LinkCard(v, from));
            if (v.Risk == LinkRisk.Fake) Play(Cue.Pop);
        }
        CloudCheck(v, from, show);
        return show;
    }

    private async void CloudCheck(LinkVerdict v, string from, bool shown)
    {
        var says = await AskCloudAsync(v.Url);
        if (says is CloudSays.Off or CloudSays.Unknown) return;
        var card = LinkCard(CloudflareDns.Apply(v, says), from, says);
        if (_island.ShowingKey == card.Key) _island.RefreshWidget(card);
        else if (!shown && says == CloudSays.Blocked) { _mgr.Submit(card); Play(Cue.Pop); }
    }

    private async Task<CloudSays> AskCloudAsync(string url)
    {
        if (!_s.LinkCheckCloudflare || !CloudflareDns.Askable(url, out var host)) return CloudSays.Off;
        if (_cloudSaid.TryGetValue(host, out var known) && DateTime.UtcNow - known.At < TimeSpan.FromHours(1)) return known.Says;
        var says = await WebAsk.CloudflareAsync(host);
        if (says != CloudSays.Unknown)
        {
            if (_cloudSaid.Count > 200) _cloudSaid.Clear();
            _cloudSaid[host] = (says, DateTime.UtcNow);
        }
        return says;
    }

    /// <summary>A link you copied, on its own, that looks ordinary: when the clipboard shows what you copy, it says whether it is safe
    /// (after asking Cloudflare) instead. Anything doubtful is left to the warning. True when this took care of the copy.</summary>
    private bool AnswerCopiedLink(string text)
    {
        if (!_s.LinkCheck || !_s.ClipboardPreview) return false;
        string t = text.Trim();
        if (LinkCheck.FirstLink(t) is not { } url || (url != t && url != "https://" + t) || LinkCheck.Check(url) is not { Risk: LinkRisk.Fine } v) return false;
        if (_s.SmartClipboard && SmartClip.Analyze(t).Kind is ClipKind.Meeting or ClipKind.Article) return false;     // those have their own card
        SayAboutCopied(v);
        return true;
    }

    private async void SayAboutCopied(LinkVerdict v)
    {
        var says = await AskCloudAsync(v.Url);
        if (says == CloudSays.Blocked)
        {
            _mgr.Submit(LinkCard(CloudflareDns.Apply(v, says), "", says));
            Play(Cue.Pop);
            return;
        }
        var (word, _) = CloudflareDns.Answer(v, says);
        bool safe = says != CloudSays.NoSuchSite;
        _mgr.Submit(new IslandRequest(IslandKind.Clipboard, 2, "linkok:" + v.Url, 6, safe ? "اللينك " + word : "الموقع ده مش موجود",
            says == CloudSays.NotListed ? "Cloudflare مفيش عنده حاجة على " + v.Domain : v.Domain, Glyph: safe ? "\uE73E" : "\uE9CE", Rtl: true,
            Tint: safe ? Color.FromRgb(0x7F, 0xD4, 0xA0) : Color.FromRgb(0x92, 0xB8, 0xFF), Action1: "التفاصيل", OnAction1: () => OpenLinkBox(v.Url)));
    }

    /// <summary>A link dragged onto the island: the whole check, with the answer right there.</summary>
    private async void CheckDropped(string url)
    {
        _mgr.Show(new IslandRequest(IslandKind.Clipboard, 3, "link:checking", 15, "بفحصه…", Formatters.Truncate(url, 46), Glyph: "\uE71B", Rtl: true), false);
        var answer = await JudgeLinkAsync(url);
        if (answer == null) return;
        var v = answer.Show.Verdict;
        if (v.Risk == LinkRisk.Fine) v = v with { Headline = answer.Word == "شكله آمن" ? "اللينك شكله آمن" : "الموقع ده مش موجود" };
        var card = LinkCard(v, "", answer.Show.Cloud);
        _mgr.Show(card with
        {
            Action1 = "", OnAction1 = null,
            Key = "link:dropped:" + url, Seconds = 18, Link = card.Link! with { Label = answer.Final.Length > 0 ? "بيحوّلك على العنوان ده" : "اللينك اللي سحبته" },
        }, false);
    }

    // ------------------------------------------------------------------ "safe or not?"
    /// <summary>The window you paste a link into (tray, Ctrl+Alt+U, <c>--widget linkcheck</c>); a link already copied is filled in.</summary>
    private void OpenLinkBox(string? text = null)
    {
        if (_linkBox == null)
        {
            _linkBox = new LinkBoxWindow(JudgeLinkAsync);
            _linkBox.Closed += (s, _) => { if (ReferenceEquals(s, _linkBox)) _linkBox = null; };
            _linkBox.Show();
            if (text == null)
                try { if (Clipboard.ContainsText() && Clipboard.GetText() is { Length: < 2000 } copied && LinkCheck.FirstLink(copied) is { } link) text = link; }
                catch (Exception ex) { Logger.Info("Clipboard: " + ex.GetType().Name); }
        }
        _linkBox.Activate();
        if (text != null) _linkBox.Put(text);
    }

    /// <summary>The spelling, Cloudflare, and (unless it is already bad) where the link really ends up.</summary>
    private async Task<LinkAnswer?> JudgeLinkAsync(string text)
    {
        if (LinkCheck.Typed(text) is not { } url || LinkCheck.Check(url) is not { } first) return null;
        var cloud = await AskCloudAsync(url);
        var verdict = CloudflareDns.Apply(first, cloud);
        string final = "";
        if (verdict.Risk != LinkRisk.Fake && cloud != CloudSays.NoSuchSite)
        {
            var end = await WebAsk.FinalAddressAsync(url);
            if (end != null && !string.Equals(new Uri(end).Host, new Uri(url).Host, StringComparison.OrdinalIgnoreCase) && LinkCheck.Check(end) is { } landed)
            {
                var there = await AskCloudAsync(end);
                var judged = CloudflareDns.Apply(landed, there);
                // where you land is what counts for a short link; for any other, the worse of the two
                if (first.Risk == LinkRisk.Short || judged.Risk >= verdict.Risk) { verdict = judged; cloud = there; final = end; }
            }
        }
        var (word, note) = CloudflareDns.Answer(verdict, cloud);
        return new LinkAnswer(new LinkShow(verdict, "", cloud), word, note, final);
    }

    private IslandRequest LinkCard(LinkVerdict v, string from, CloudSays cloud = CloudSays.Off)
    {
        var tint = v.Risk switch { LinkRisk.Fake => Color.FromRgb(0xFF, 0x5A, 0x5F), LinkRisk.Odd => Color.FromRgb(0xFF, 0xB0, 0x20), LinkRisk.Short => Color.FromRgb(0x8A, 0xB4, 0xFF), _ => Color.FromRgb(0x6E, 0xE7, 0xB7) };
        string action = v.Risk == LinkRisk.Short ? "شوف رايح فين" : from.Length == 0 && v.Risk != LinkRisk.Fine ? "امسحه من الحافظة" : "";
        Action? act = v.Risk == LinkRisk.Short ? () => FollowLink(v.Url)
            : action.Length > 0 ? () => { try { Clipboard.Clear(); } catch { } _mgr.Show(null, false); _island.Collapse(); } : null;
        return new IslandRequest(IslandKind.Clipboard, 3, "link:" + v.Url, v.Risk == LinkRisk.Fine ? 8 : 18, v.Headline,
            (from.Length > 0 ? $"من {Formatters.Truncate(from, 18)} · " : "") + v.Domain,
            Glyph: v.Risk == LinkRisk.Fine ? "" : v.Risk == LinkRisk.Short ? "" : "",
            Rtl: true, Tint: tint, Action1: action, OnAction1: act, Action2: "تمام", OnAction2: () => { _mgr.Show(null, false); _island.Collapse(); },
            Motion: v.Risk == LinkRisk.Fake ? "shake" : "", Link: new LinkShow(v, from, cloud));
    }

    private async void FollowLink(string url)
    {
        _mgr.Show(new IslandRequest(IslandKind.Clipboard, 3, "link:follow", 12, "بشوف رايح فين…", Formatters.Truncate(url, 46), Glyph: "", Rtl: true), false);
        var final = await WebAsk.FinalAddressAsync(url);
        if (final == null || LinkCheck.Check(final) is not { } v)
        {
            _mgr.Show(new IslandRequest(IslandKind.Clipboard, 3, "link:fail", 8, "مقدرتش أعرف رايح فين", "الموقع مردّش", Glyph: "", Rtl: true), false);
            return;
        }
        var says = await AskCloudAsync(final);
        var judged = CloudflareDns.Apply(v, says);
        if (judged.Risk == LinkRisk.Fine) judged = judged with { Headline = "رايح على موقع عادي" };
        _mgr.Show(LinkCard(judged, "", says) with { Key = "link:final:" + final, Seconds = 16 }, false);
    }

    /// <summary><c>--widget link-demo</c> (a fake gift link), <c>link-demo-short</c>, or <c>link-demo-cloud</c> (Cloudflare's own
    /// public test name, which it really does block).</summary>
    private void DemoLink(string which)
    {
        // the two quick ways: what a copied ordinary link says, and a link dragged onto the island
        if (which == "link-demo-ok") { if (LinkCheck.Check("https://example.com/page") is { } fine) SayAboutCopied(fine); return; }
        if (which == "link-demo-drop") { CheckDropped("https://steamcomrnunity-gift.com/login"); return; }
        var v = LinkCheck.Check(which switch
        {
            "link-demo-short" => "https://bit.ly/3xYzAbC",
            "link-demo-cloud" => "https://phishing.testcategory.com/account/verify",
            _ => "https://steamcomrnunity-gift.com/login",
        });
        if (v == null) return;
        _mgr.Show(LinkCard(v, which == "link-demo-short" ? "" : "Discord"), false);
        if (which == "link-demo-cloud") CloudCheck(v, "Discord", true);
    }

    // ------------------------------------------------------------------ the iftar cannon
    private async Task<(double Lat, double Lon, string Place)> IftarPlaceAsync()
    {
        if (_iftarPlace == null || DateTime.UtcNow - _iftarPlaceAt > TimeSpan.FromHours(6))
        {
            _iftarPlace = await _weather.PlaceAsync() ?? _iftarPlace;
            _iftarPlaceAt = DateTime.UtcNow;
        }
        return _iftarPlace ?? (30.0444, 31.2357, "القاهرة");
    }

    /// <summary>A time inside an Arabic line: "4:55 م" (or 16:55).</summary>
    private static string ArabicTime(DateTime t) => Formatters.Use12h
        ? $"{(t.Hour + 11) % 12 + 1}:{t.Minute:00} {(t.Hour < 12 ? "ص" : "م")}"
        : $"{t.Hour:00}:{t.Minute:00}";

    private async void CheckIftar()
    {
        if (_iftarBusy) return;
        var now = DateTime.Now;
        if (!_s.RamadanCannon || Ramadan.Day(now, _s.RamadanDayShift) == 0) { SetIftarChip(null); return; }
        _iftarBusy = true;
        try
        {
            var place = await IftarPlaceAsync();
            var (fajrUtc, maghribUtc) = PrayerTimes.For(now.Date, place.Lat, place.Lon);
            DateTime fajr = fajrUtc.ToLocalTime(), maghrib = maghribUtc.ToLocalTime();
            var moment = Ramadan.Due(now, fajr, maghrib);
            double mins = (maghrib - now).TotalMinutes;
            SetIftarChip(moment == Ramadan.Moment.IftarSoon
                ? new LiveActivity("iftar", $"الفطار {Math.Max(1, (int)Math.Ceiling(mins))} د", Math.Clamp(1 - mins / 60, 0, 1), 0xFFF5C451, Glyph: "🌙")
                : null);
            if (moment is Ramadan.Moment.None or Ramadan.Moment.IftarSoon) return;
            if (!_iftarSaid.Add($"{moment}:{now:yyyyMMdd}")) return;
            if (moment == Ramadan.Moment.Iftar) FireCannon(fajr, maghrib, place.Place);
            else
            {
                string title = moment == Ramadan.Moment.Suhoor ? "وقت السحور" : "فاضل ١٠ دقايق على الفجر";
                _mgr.Submit(new IslandRequest(IslandKind.Summary, 3, "suhoor:" + moment, 20, title, $"الفجر {ArabicTime(fajr)} · {place.Place}",
                    Glyph: "🌙", EmojiGlyph: true, Rtl: true, Tint: Color.FromRgb(0x8A, 0xB4, 0xFF)));
                Play(Cue.Reminder);
            }
        }
        catch (Exception ex) { Logger.Info("Iftar: " + ex.GetType().Name); }
        finally { _iftarBusy = false; }
    }

    private void SetIftarChip(LiveActivity? chip)
    {
        if (_iftarChip == null && chip == null) return;
        _iftarChip = chip;
        UpdateBadge();
    }

    private void FireCannon(DateTime fajr, DateTime maghrib, string place)
    {
        var card = IftarCard(true, fajr, maghrib, place);
        _mgr.Show(card, false);
        Play(Cue.Cannon);
        _island.Glow(Color.FromRgb(0xF5, 0xC4, 0x51), GlowKind.Flash);
        if (_games.Current != null) AlertOverGame(card);
    }

    private IslandRequest IftarCard(bool fire, DateTime fajr, DateTime maghrib, string place)
    {
        var now = DateTime.Now;
        int day = Ramadan.Day(now, _s.RamadanDayShift), until = Ramadan.DaysUntil(now, _s.RamadanDayShift);
        string title = fire ? "مدفع الإفطار" : day > 0 ? $"{day} رمضان" : until > 0 ? $"رمضان بعد {until} يوم" : "مدفع الإفطار";
        var left = maghrib - now;
        string sub = fire ? "اضرب! صوماً مقبولاً وإفطاراً شهياً"
            : day > 0 && left > TimeSpan.Zero ? $"الفطار بعد {PcText.Span(left)}" : $"المغرب {ArabicTime(maghrib)}";
        return new IslandRequest(IslandKind.Summary, 3, (fire ? "iftar:fire:" : "iftar:look:") + now.ToString("HHmmss", CultureInfo.InvariantCulture), fire ? 30 : 14,
            title, sub, Glyph: "🌙", EmojiGlyph: true, Rtl: true, Tint: Color.FromRgb(0xF5, 0xC4, 0x51),
            Cannon: new CannonShow(fire, $"الفجر {ArabicTime(fajr)} · {place}", $"المغرب {ArabicTime(maghrib)}"));
    }

    /// <summary>Tray / <c>--widget iftar</c>: today's times; <c>iftar-demo</c> fires the cannon now.</summary>
    private async void ShowIftar(bool fire)
    {
        var place = await IftarPlaceAsync();
        var (fajr, maghrib) = PrayerTimes.For(DateTime.Today, place.Lat, place.Lon);
        if (fire) FireCannon(fajr.ToLocalTime(), maghrib.ToLocalTime(), place.Place);
        else _mgr.Show(IftarCard(false, fajr.ToLocalTime(), maghrib.ToLocalTime(), place.Place), false);
    }

    // ------------------------------------------------------------------ the focus garden
    private void GardenTick(FocusTick f)
    {
        if (!_s.FocusGarden || f.Reason != "completed" || f.Snapshot.Phase == FocusPhase.Work) return;      // a work session just ended
        _gardenBook.Add(DateTime.Now, _s.FocusWorkMinutes);
        WriteText(GardenPath, _gardenBook.ToJson());
        After(4, () => _mgr.Submit(GardenCard(true)));                                                         // after the "session complete" note
    }

    private IslandRequest GardenCard(bool celebrate)
    {
        var now = DateTime.Now;
        bool idle = _focusSnap is null or { Run: FocusRun.Idle };
        double growing = _focusSnap is { Run: not FocusRun.Idle, Phase: FocusPhase.Work } fs ? fs.Elapsed : 0;
        return new IslandRequest(IslandKind.Summary, celebrate ? 3 : 2, "garden:" + _gardenBook.Total + celebrate, 16,
            celebrate ? "نخلتك كبرت" : "جنينة التركيز", _gardenBook.Line(now), Glyph: "❀", EmojiGlyph: true, Rtl: true,
            Tint: Color.FromRgb(0x8F, 0xC9, 0x74), Garden: _gardenBook.View(now, growing, celebrate),
            Action1: idle && _s.FocusTimer ? "ابدأ جلسة" : "", OnAction1: () => { _focus.Toggle(); });
    }

    /// <summary><c>--widget garden-demo</c>: a made-up week with today's palm growing.</summary>
    private void DemoGarden()
    {
        var demo = new FocusGarden();
        var today = DateTime.Now;
        foreach (var (ago, sessions) in new[] { (6, 1), (5, 3), (4, 0), (3, 2), (2, 5), (1, 4), (0, 3) })
            for (int i = 0; i < sessions; i++) demo.Add(today.AddDays(-ago), 25);
        _mgr.Show(GardenCard(true) with { Key = "garden:demo", Subtitle = demo.Line(today), Garden = demo.View(today, 0, true) }, false);
    }

    // ------------------------------------------------------------------ the app's download counts
    private async Task<DownloadTotals?> ReadDownloadsAsync()
    {
        if (!UpdateLogic.IsValidRepo(_s.UpdateRepo)) return null;
        var releases = await WebAsk.ReleasesAsync(_s.UpdateRepo, _s.UpdateToken);
        if (releases == null || releases.Count == 0) return null;
        var totals = DownloadLog.Totals(releases);
        _downloadLog.Record(DateTime.Now, totals.Full);
        WriteText(DownloadPath, _downloadLog.ToJson());
        return totals;
    }

    private async void ShowDownloads()
    {
        var totals = await ReadDownloadsAsync();
        if (totals == null) { _mgr.Show(new IslandRequest(IslandKind.Summary, 2, "downloads:fail", 7, "تحميلات برنامجك", "مقدرتش أوصل لـ GitHub دلوقتي", Glyph: "", Rtl: true), false); return; }
        _downloadLog.Told = totals.Full;
        WriteText(DownloadPath, _downloadLog.ToJson());
        _mgr.Show(DownloadsCard(totals), false);
    }

    private IslandRequest DownloadsCard(DownloadTotals t) =>
        new(IslandKind.Summary, 2, "downloads:" + t.Full + ":" + _s.DownloadCounter, 18, "تحميلات برنامجك",
            (_downloadLog.Today(DateTime.Now) is var today and > 0 ? $"+{today} النهارده" : "مفيش جديد النهارده") + $" · {t.Full} تحميل كامل من الأول", Glyph: "", Rtl: true, Tall: true,
            Body: $"آخر إصدار {t.LatestTag}: {t.LatestFull} تحميل\nتحديثات النسخ المتسطبة: {t.Updates}\nأرقام GitHub: التحميل الكامل فيه الجداد، وأي مرة نزّلت فيها النسخة كلها من تاني",
            Tint: Color.FromRgb(0x6E, 0xE7, 0xB7), Action1: _s.DownloadCounter ? "بطّل المتابعة" : "قولّي أول ما يزيد",
            OnAction1: () => { _s.DownloadCounter = !_s.DownloadCounter; _s.Commit(); _island.RefreshWidget(DownloadsCard(t)); });

    /// <summary>Every few hours, when you asked for it: somebody new downloaded the app.</summary>
    private async void WatchDownloads()
    {
        if (!_s.DownloadCounter || _studio) return;
        var totals = await ReadDownloadsAsync();
        if (totals == null || _games.Current != null) return;
        int told = _downloadLog.Told;
        _downloadLog.Told = totals.Full;
        WriteText(DownloadPath, _downloadLog.ToJson());
        if (told < 0 || totals.Full <= told) return;
        int n = totals.Full - told;
        _mgr.Submit(DownloadsCard(totals) with { Key = "downloads:new:" + totals.Full, Title = n == 1 ? "حد نزّل برنامجك" : $"{n} تحميلات جديدة لبرنامجك" });
        Play(Cue.Pop);
    }
}

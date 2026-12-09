using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using PCDynamicIsland.Core;
using PCDynamicIsland.Modules;
using PCDynamicIsland.Views;

namespace PCDynamicIsland;

/// <summary>The PC's own doctor: ask it anything, a weekly check-up, dust showing in the temperatures, and why a game closed.</summary>
public sealed partial class App
{
    private ThermalLogModule _tempLog = null!;
    private readonly LocalAi _ai = new();
    private AskWindow? _askWin;
    private string _gameProcess = "";
    private DateTime _gameSinceUtc;
    private bool _doctorBusy;
    private readonly DateTime _appStartedUtc = DateTime.UtcNow;

    private void InitPc()
    {
        _bus.Subscribe<GameStarted>(g => UI(() => { _gameProcess = _games.CurrentProcess; _gameSinceUtc = DateTime.UtcNow; DashboardGameStarted(); }));
        _bus.Subscribe<GameEnded>(g => UI(() => { CloseDashboard(); _ = ExplainCrashAsync(); }));
        _island.AskHotkey += () => OpenAsk();
        _island.SummarizeHotkey += () => SummarizeNow();
    }

    // ------------------------------------------------------------------ ask your PC
    private void OpenAsk(string? question = null, PcAnswer? answer = null)
    {
        if (_askWin == null)
        {
            _askWin = new AskWindow(AnswerAsync);
            _askWin.Closed += (s, _) => { if (ReferenceEquals(s, _askWin)) _askWin = null; };
            _askWin.Show();
        }
        _askWin.Activate();
        if (answer != null) _askWin.Add(answer);
        if (question != null) _askWin.Ask(question);
    }

    private async Task<PcAnswer> AnswerAsync(string question)
    {
        var q = AskPc.Understand(question);
        // "where's the link from yesterday" is about the memory, whatever other words it has in it
        if (MemorySearch.IsMemoryQuestion(question) && q is not (PcQuestion.Summarize or PcQuestion.Report) && MemoryAnswer(question, false) is { } remembered) return remembered;
        switch (q)
        {
            case PcQuestion.Crash: return await CrashAnswerAsync();
            case PcQuestion.Report: return PcDoctor.Report(await CheckUpAsync());
            case PcQuestion.Summarize:
                SummarizeNow();
                return new PcAnswer("بلخّص…", new[] { "هلخّص الصفحة المفتوحة في المتصفح، أو الرابط / الكلام اللي ناسخه. الخلاصة هتظهر على الجزيرة." }, Array.Empty<(string, string)>());
        }
        var snap = await PcProbe.ReadAsync(_thermal.Latest);
        if (q != PcQuestion.Unknown) return AskPc.Answer(q, snap);
        if (MemoryAnswer(question, true) is { } found) return found;
        // not one of the questions it knows: the model on this PC answers from the same readings (never while a game runs)
        if (_s.LocalAiAnswers && LocalAi.Available && _games.Current == null)
        {
            var reply = await _ai.AskAsync("أنت مساعد على جهاز ويندوز. جاوب بالعربي البسيط في 4 سطور بالكتير، من البيانات دي بس. لو الإجابة مش فيها قول إنك مش عارف.\n\n" + Facts(snap), question);
            if (reply != null) return new PcAnswer("من الموديل اللي على جهازك", reply.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), Array.Empty<(string, string)>());
        }
        return AskPc.Answer(q, snap);
    }

    /// <summary>The readings as a few lines, for the local model.</summary>
    private static string Facts(PcSnapshot s) => string.Join("\n",
        $"المعالج: {PcText.Percent(s.Cpu / 100)}. الأكثر استهلاكا: {string.Join("، ", s.TopCpu.Take(4).Select(p => p.Name + " " + PcText.Percent(p.Cpu / 100)))}",
        $"الرام: {PcText.Size(s.RamUsed)} من {PcText.Size(s.RamTotal)}. الأكبر: {string.Join("، ", s.TopRam.Take(4).Select(p => p.Name + " " + PcText.Size(p.Bytes)))}",
        "الأقراص: " + string.Join("، ", s.Drives.Select(d => $"{d.Name} فاضي {PcText.Size(d.Free)} من {PcText.Size(d.Total)}")),
        $"الحرارة: المعالج {s.CpuTemp?.ToString("0", CultureInfo.InvariantCulture) ?? "غير معروف"}، الكارت {s.GpuTemp?.ToString("0", CultureInfo.InvariantCulture) ?? "غير معروف"}",
        $"البنج: {s.Ping?.ToString("0", CultureInfo.InvariantCulture) ?? "لا يوجد"} ms",
        $"شغال من: {PcText.Span(s.Uptime)}",
        "برامج البدء: " + string.Join("، ", s.Startup.Where(a => a.Enabled).Select(a => a.Name)));

    // ------------------------------------------------------------------ the weekly doctor
    private async Task<List<DoctorItem>> CheckUpAsync()
    {
        var snap = await PcProbe.ReadAsync(_thermal.Latest);
        var crashes = await Task.Run(() => CrashWatch.Since(DateTime.UtcNow.AddDays(-7)).Where(c => c.Kind is CrashKind.Crash or CrashKind.Hang && c.App.Length > 0).ToList());
        var days = _tempLog.Days;
        return PcDoctor.Check(snap, days, ThermalTrend.Check(days), crashes);
    }

    /// <summary>Once a week, around midday or later, when nothing else is going on: the check-up as a card with its report behind it.</summary>
    private async void CheckDoctor()
    {
        if (!_s.WeeklyDoctor || _doctorBusy || (DateTime.UtcNow - _appStartedUtc).TotalMinutes < 10) return;
        if (!PcDoctor.Due(_s.DoctorDay, DateTime.Now) || DateTime.Now.Hour < 12 || _games.Current != null || _fs?.IsFullscreen == true || _away || _studio) return;
        _doctorBusy = true;
        try
        {
            var items = await CheckUpAsync();
            _s.DoctorDay = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); _s.Commit();
            _mgr.Submit(DoctorCard(items));
        }
        catch (Exception ex) { Logger.Info("Weekly doctor: " + ex.GetType().Name); }
        finally { _doctorBusy = false; }
    }

    private IslandRequest DoctorCard(List<DoctorItem> items) =>
        new(IslandKind.Launcher, 2, "doctor:" + DateTime.Now.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture), 25, "دكتور الأسبوع", PcDoctor.Headline(items),
            Glyph: "\uE9D9", Action1: "التقرير كامل", OnAction1: () => OpenAsk(answer: PcDoctor.Report(items)), Check: PcDoctor.Card(items));

    /// <summary>Terminal preview (<c>--widget crash-demo</c>): a made-up graphics driver crash.</summary>
    private void DemoCrash() => _mgr.Show(CrashRequest("FC 27", new CrashInfo(DateTime.UtcNow, CrashKind.Crash, "fc27.exe", "amdxc64.dll", "c0000005")), false);

    /// <summary>Terminal preview (<c>--widget doctor</c>): this week's check-up now.</summary>
    private async void ShowDoctorNow()
    {
        try { _mgr.Show(DoctorCard(await CheckUpAsync()), false); }
        catch (Exception ex) { Logger.Info("Doctor: " + ex.GetType().Name); }
    }

    // ------------------------------------------------------------------ why the game closed
    private async Task ExplainCrashAsync()
    {
        if (!_s.CrashHelp || _gameProcess.Length == 0) return;
        string process = _gameProcess; var since = _gameSinceUtc.AddMinutes(-1); _gameProcess = "";
        try
        {
            await Task.Delay(9000);                                            // Windows writes the crash down a few seconds later
            var info = await Task.Run(() => CrashReason.Explain(CrashWatch.Since(since), process, since));
            if (info == null) return;
            _mgr.Submit(CrashRequest(GameCenter.Name(process), info));
            Play(Cue.Pop);
        }
        catch (Exception ex) { Logger.Info("Crash help: " + ex.GetType().Name); }
    }

    /// <summary>The game crashed: why, in a ring of red, and the first things to try as numbered steps.</summary>
    private IslandRequest CrashRequest(string game, CrashInfo info)
    {
        var (cause, fix) = CrashReason.Describe(info);
        string title = game + (info.Kind == CrashKind.Hang ? " علّقت" : " وقعت");
        var steps = fix.Take(2).Select((f, i) => new CheckRow((i + 1).ToString(CultureInfo.InvariantCulture), 0xFFFFC94A, f)).ToList();
        return new IslandRequest(IslandKind.Launcher, 3, "crash:" + info.At.Ticks, 30, title, cause, Glyph: "\uE783", Action1: "التفاصيل",
            OnAction1: () => OpenAsk(answer: CrashCard(game, info)), Tint: System.Windows.Media.Color.FromRgb(0xFF, 0x7A, 0x6B),
            Check: new CheckCard(title, cause, -1, 0xFFFF7A6B, steps, Array.Empty<string>(), "\uE783"));
    }

    private static PcAnswer CrashCard(string name, CrashInfo info)
    {
        var (cause, fix) = CrashReason.Describe(info);
        var lines = new List<string> { cause };
        lines.AddRange(fix.Select(f => "• " + f));
        lines.Add(CrashReason.Detail(info));
        return new PcAnswer(name, lines, new[] { ("سجل الأعطال", "eventvwr.msc") });
    }

    private async Task<PcAnswer> CrashAnswerAsync()
    {
        var events = await Task.Run(() => CrashWatch.Since(DateTime.UtcNow.AddDays(-14)));
        var newest = events.FirstOrDefault();
        if (newest == null) return new PcAnswer("مفيش أعطال متسجلة في آخر أسبوعين", new[] { "لو لعبة بتقفل من غير ما ويندوز يسجّل، شوف سجلات اللعبة نفسها أو الـ anti-cheat." }, Array.Empty<(string, string)>());
        string name = newest.App.Length > 0 ? System.IO.Path.GetFileNameWithoutExtension(newest.App) : "الجهاز";
        var answer = CrashCard($"آخر عطل: {name}", newest);
        int others = events.Count - 1;
        return others > 0 ? answer with { Lines = answer.Lines.Append($"وفي {others} أحداث تانية في آخر أسبوعين.").ToList() } : answer;
    }
}

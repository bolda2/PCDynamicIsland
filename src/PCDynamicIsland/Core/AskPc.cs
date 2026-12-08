using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace PCDynamicIsland.Core;

public enum PcQuestion { Slow, Ram, Cpu, Heat, Disk, Net, Startup, Crash, Uptime, Report, Summarize, Unknown }

/// <summary>"Ask your PC": understands a question typed in Egyptian Arabic or English and answers it from a reading of the PC. Pure.</summary>
public static class AskPc
{
    // the words that point at a question, most specific first ("النت بطيء" is about the net, not a slow PC)
    private static readonly (PcQuestion Q, string[] Words)[] Words =
    {
        (PcQuestion.Summarize, new[] { "لخص", "تلخيص", "ملخص المقال", "summar" }),
        (PcQuestion.Report, new[] { "تقرير", "دكتور", "افحص", "فحص", "report", "doctor", "checkup", "check up" }),
        (PcQuestion.Crash, new[] { "قفلت", "وقعت", "كراش", "بتقفل", "طلعتني", "وقفت لوحدها", "crash", "closed by itself", "stopped working" }),
        (PcQuestion.Net, new[] { "نت", "انترنت", "بنج", "بينج", "واي فاي", "الشبكه", "ping", "internet", "wifi", "network", "lag online" }),
        (PcQuestion.Heat, new[] { "حراره", "سخن", "سخنه", "مروحه", "المراوح", "تراب", "كيسه", "temp", "hot", "heat", "fan", "dust" }),
        (PcQuestion.Disk, new[] { "مساحه", "هارد", "ssd", "disk", "space", "storage", "مليان", "ممتلي", "امتلا", "drive full" }),
        (PcQuestion.Ram, new[] { "رام", "الرامات", "ذاكره", "ram", "memory", "واكل" }),
        (PcQuestion.Startup, new[] { "مع الويندوز", "مع ويندوز", "بدء التشغيل", "اقلاع", "بيفتح لوحده", "startup", "boot" }),
        (PcQuestion.Cpu, new[] { "معالج", "بروسيسور", "cpu", "processor" }),
        (PcQuestion.Slow, new[] { "بطي", "تقيل", "تقيله", "هنج", "بيهنج", "لاج", "بيقطع", "slow", "lag", "stutter", "freez" }),
        (PcQuestion.Uptime, new[] { "شغال من", "ريستارت", "اعاده تشغيل", "uptime", "restart", "reboot" }),
    };

    /// <summary>The same letter however it was typed: hamzas on alef, taa marbuta, alef maqsura, no harakat.</summary>
    public static string Normalize(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s.ToLowerInvariant())
        {
            if (c is >= 'ً' and <= 'ْ' or 'ـ') continue;
            sb.Append(c switch { 'أ' or 'إ' or 'آ' => 'ا', 'ة' => 'ه', 'ى' => 'ي', 'ؤ' => 'و', 'ئ' => 'ي', _ => c });
        }
        return sb.ToString();
    }

    public static PcQuestion Understand(string question)
    {
        string q = " " + Normalize(question) + " ";
        foreach (var (kind, words) in Words)
            if (words.Any(w => q.Contains(Normalize(w), StringComparison.Ordinal))) return kind;
        return PcQuestion.Unknown;
    }

    public static PcAnswer Answer(PcQuestion q, PcSnapshot s) => q switch
    {
        PcQuestion.Slow => Slow(s),
        PcQuestion.Ram => Ram(s),
        PcQuestion.Cpu => Cpu(s),
        PcQuestion.Heat => Heat(s),
        PcQuestion.Disk => Disk(s),
        PcQuestion.Net => Net(s),
        PcQuestion.Startup => Startup(s),
        PcQuestion.Uptime => Up(s),
        _ => new PcAnswer("مش متأكد إني فهمت السؤال", new[]
        {
            "جرّب مثلاً: «ليه الجهاز بطيء؟»، «إيه اللي واكل الرام؟»، «الحرارة عاملة إيه؟»،",
            "«المساحة؟»، «النت بطيء ليه؟»، «ليه اللعبة قفلت؟»، «التقرير الأسبوعي».",
        }, Array.Empty<(string, string)>()),
    };

    private static string Top(IEnumerable<ProcUse> list, Func<ProcUse, string> value) => string.Join("، ", list.Take(3).Select(p => $"{p.Name} ({value(p)})"));

    private static PcAnswer Slow(PcSnapshot s)
    {
        var found = new List<string>();
        var actions = new List<(string, string)>();
        if (s.Cpu >= 70) { found.Add($"المعالج مضغوط ({PcText.Percent(s.Cpu / 100)}). أكتر حاجة بتستهلكه: {Top(s.TopCpu, p => PcText.Percent(p.Cpu / 100))}"); actions.Add(("Task Manager", "taskmgr")); }
        if (s.RamShare >= 0.8) { found.Add($"الرام شبه مليانة ({PcText.Size(s.RamUsed)} من {PcText.Size(s.RamTotal)}). الأكبر: {Top(s.TopRam, p => PcText.Size(p.Bytes))}"); actions.Add(("Task Manager", "taskmgr")); }
        if ((s.CpuTemp ?? 0) >= 85 || (s.GpuTemp ?? 0) >= 85) found.Add($"الحرارة عالية ({Temps(s)})، والجهاز ممكن يبطّأ نفسه عشان يبرد. شوف التهوية والتراب.");
        foreach (var d in s.Drives.Where(d => d.FreeShare < 0.08)) { found.Add($"قرص {PcText.Ltr(d.Name)} فاضل فيه {PcText.Size(d.Free)} بس، وده بيبطّأ ويندوز."); actions.Add(("نضّف المساحة", "ms-settings:storagesense")); }
        if (s.Uptime.TotalDays >= 5) found.Add($"الجهاز شغال من {PcText.Span(s.Uptime)} من غير ريستارت. ريستارت واحد ممكن يفرق.");
        if (s.RestartPending) found.Add("في تحديث ويندوز مستني ريستارت.");
        if (s.Startup.Count(a => a.Enabled) >= 9) { found.Add($"{s.Startup.Count(a => a.Enabled)} برنامج بيفتحوا مع ويندوز. اقفل اللي مش محتاجه."); actions.Add(("برامج البدء", "ms-settings:startupapps")); }
        bool clean = found.Count == 0;
        if (clean)
        {
            found.Add($"مفيش سبب واضح دلوقتي: المعالج {PcText.Percent(s.Cpu / 100)}، الرام {PcText.Percent(s.RamShare)}{(s.CpuTemp != null ? "، " + Temps(s) : "")}.");
            found.Add("لو البطء بيحصل في لعبة معينة، اسألني والبطء شغال عشان أشوف مين بياكل.");
        }
        return new PcAnswer(clean ? "الجهاز شكله كويس" : "لقيت الحاجات دي", found, actions.Distinct().ToList());
    }

    private static PcAnswer Ram(PcSnapshot s) => new($"الرام: {PcText.Size(s.RamUsed)} من {PcText.Size(s.RamTotal)} ({PcText.Percent(s.RamShare)})",
        s.TopRam.Take(5).Select(p => $"{p.Name}: {PcText.Size(p.Bytes)}{(p.Count > 1 ? $" في {p.Count} عملية" : "")}").ToList(),
        new[] { ("Task Manager", "taskmgr") });

    private static PcAnswer Cpu(PcSnapshot s) => new($"المعالج شغال {PcText.Percent(s.Cpu / 100)}",
        s.TopCpu.Where(p => p.Cpu >= 1).Take(5).Select(p => $"{p.Name}: {PcText.Percent(p.Cpu / 100)}").DefaultIfEmpty("مفيش حاجة بتضغط عليه دلوقتي.").ToList(),
        new[] { ("Task Manager", "taskmgr") });

    private static string Temps(PcSnapshot s) => string.Join("، ", new[] { s.CpuTemp is { } c ? "المعالج " + PcText.Degrees(c) : null, s.GpuTemp is { } g ? "كارت الشاشة " + PcText.Degrees(g) : null }.Where(x => x != null));

    private static PcAnswer Heat(PcSnapshot s)
    {
        if (s.CpuTemp == null && s.GpuTemp == null)
            return new PcAnswer("مش قادر أقرا الحرارة", new[] { "محتاج Argus Monitor شغال ومسجّل في ملف (Settings > Logging)." }, Array.Empty<(string, string)>());
        double worst = Math.Max(s.CpuTemp ?? 0, s.GpuTemp ?? 0);
        return new PcAnswer(worst >= 85 ? "الحرارة عالية" : worst >= 70 ? "الحرارة دافية بس مقبولة" : "الحرارة كويسة",
            new[] { Temps(s) + ".", worst >= 85 ? "نضّف المراوح والفلاتر، وسيب مسافة ورا الكيسة، وشوف المعجون الحراري لو عدّى عليه كام سنة." : "الدكتور الأسبوعي بيقارنها بالأسابيع اللي فاتت وينبهك لو التراب بدأ يأثر." },
            Array.Empty<(string, string)>());
    }

    private static PcAnswer Disk(PcSnapshot s)
    {
        var lines = s.Drives.Select(d => $"{d.Name}  فاضي {PcText.Size(d.Free)} من {PcText.Size(d.Total)}{(d.FreeShare < 0.1 ? "  ⚠" : "")}").ToList();
        if (s.TempFiles > 500L << 20) lines.Add($"ملفات مؤقتة: {PcText.Size(s.TempFiles)} ممكن تتمسح.");
        if (s.OldDownloads > 1L << 30) lines.Add($"في التنزيلات {PcText.Size(s.OldDownloads)} ما اتفتحتش من شهر.");
        return new PcAnswer("المساحة", lines, new[] { ("نضّف المساحة", "ms-settings:storagesense"), ("التنزيلات", "shell:Downloads") });
    }

    private static PcAnswer Net(PcSnapshot s)
    {
        string ping = s.Ping is { } p ? $"البنج دلوقتي {p:0} ms{(p > 80 ? " (عالي)" : p > 40 ? " (متوسط)" : " (ممتاز)")}." : "مفيش رد من الإنترنت دلوقتي.";
        var lines = new List<string> { ping };
        if (s.Ping is null) lines.Add("جرّب تقفل الراوتر دقيقة وتشغّله، ولو لسه، يبقى من الشركة.");
        else if (s.Ping > 80) lines.Add("حد على نفس الشبكة بينزّل؟ شوف «مين بيستخدم النت» في الجزيرة.");
        else lines.Add("الاتصال كويس من هنا. لو لعبة معينة فيها لاج، غالباً السيرفر.");
        return new PcAnswer("الإنترنت", lines, new[] { ("إعدادات الشبكة", "ms-settings:network") });
    }

    private static PcAnswer Startup(PcSnapshot s)
    {
        var on = s.Startup.Where(a => a.Enabled).Select(a => a.Name).ToList();
        return new PcAnswer($"{on.Count} برنامج بيفتحوا مع ويندوز", on.Count > 0 ? new[] { string.Join("، ", on) } : new[] { "ولا برنامج." },
            new[] { ("برامج البدء", "ms-settings:startupapps") });
    }

    private static PcAnswer Up(PcSnapshot s) => new($"الجهاز شغال من {PcText.Span(s.Uptime)}",
        new[] { s.RestartPending ? "وفي تحديث ويندوز مستني ريستارت." : s.Uptime.TotalDays >= 5 ? "ريستارت من وقت للتاني بيخلي ويندوز أخف." : "كله تمام." },
        Array.Empty<(string, string)>());
}

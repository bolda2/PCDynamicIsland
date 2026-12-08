using System;
using System.Collections.Generic;
using System.Linq;

namespace PCDynamicIsland.Core;

public enum CrashKind { Crash, Hang, GpuReset, PowerLoss }

/// <summary>What Windows wrote down when something went wrong: the program, the part of it that failed and the error code.</summary>
public sealed record CrashInfo(DateTime At, CrashKind Kind, string App, string Module = "", string Code = "");

/// <summary>Why the game closed, in plain Egyptian Arabic with what to try. Pure.</summary>
public static class CrashReason
{
    /// <summary>The event that explains a game ending: a crash or a freeze of that game, else the graphics card resetting or the power
    /// going during the session.</summary>
    public static CrashInfo? Explain(IEnumerable<CrashInfo> events, string process, DateTime since)
    {
        var mine = events.Where(e => e.At >= since).OrderByDescending(e => e.At).ToList();
        string exe = process.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? process : process + ".exe";
        return mine.FirstOrDefault(e => e.Kind is CrashKind.Crash or CrashKind.Hang && string.Equals(e.App, exe, StringComparison.OrdinalIgnoreCase))
            ?? mine.FirstOrDefault(e => e.Kind is CrashKind.GpuReset or CrashKind.PowerLoss);
    }

    public static (string Cause, string[] Fix) Describe(CrashInfo c)
    {
        string module = c.Module.ToLowerInvariant(), code = c.Code.ToLowerInvariant().Replace("0x", "");
        if (c.Kind == CrashKind.PowerLoss)
            return ("الجهاز قفل أو عمل ريستارت فجأة.", new[] { "شوف الباور (PSU) والوصلات، والحرارة.", "لو بيتكرر في الألعاب التقيلة بس، الباور ممكن يكون ضعيف." });
        if (c.Kind == CrashKind.GpuReset || IsGpu(module) || code is "887a0006" or "887a0005")
        {
            bool nvidia = module.StartsWith("nv", StringComparison.Ordinal), amd = module.StartsWith("amd", StringComparison.Ordinal) || module.StartsWith("ati", StringComparison.Ordinal);
            return (nvidia ? "تعريف كارت NVIDIA وقف أو علّق." : amd ? "تعريف كارت AMD وقف أو علّق." : "كارت الشاشة علّق وويندوز رجّعه.",
                new[] { (nvidia ? "حدّث التعريف من برنامج NVIDIA" : amd ? "حدّث التعريف من برنامج Adrenalin" : "حدّث تعريف كارت الشاشة") + "، ولو المشكلة بدأت بعد تحديث ارجع للي قبله.",
                        "لو عامل overclock أو undervolt للكارت، رجّعه للافتراضي.", "قلّل إعدادات الجرافيك درجة وشوف." });
        }
        if (c.Kind == CrashKind.Hang)
            return ("اللعبة وقفت عن الاستجابة (علّقت).", new[] { "اقفل الـ overlays (ديسكورد، Xbox Game Bar، برامج التسجيل).", "اتأكد إن اللعبة على SSD وملفاتها سليمة (Repair / Verify)." });
        if (module.StartsWith("vcruntime", StringComparison.Ordinal) || module.StartsWith("msvcp", StringComparison.Ordinal) || module.StartsWith("ucrtbase", StringComparison.Ordinal))
            return ("مشكلة في مكتبات Visual C++ اللي اللعبة محتاجاها.", new[] { "صلّح أو ثبّت Microsoft Visual C++ Redistributable (x64).", "اعمل Repair لملفات اللعبة." });
        if (code is "c000001d" or "c0000096")
            return ("المعالج نفّذ أمر غلط، غالباً استقرار (overclock).", new[] { "رجّع إعدادات المعالج والرام في الـ BIOS للافتراضي (أو XMP أهدى).", "حدّث الـ BIOS." });
        if (code is "c0000374" or "c0000409")
            return ("ذاكرة البرنامج اتلخبطت (غالباً ملف تالف أو برنامج بيتدخل).", new[] { "اعمل Repair / Verify لملفات اللعبة.", "اقفل الـ overlays وبرامج التعديل وشوف." });
        if (code == "c0000005")
            return ("اللعبة حاولت توصل لمكان غلط في الذاكرة.", new[] { "اعمل Repair / Verify لملفات اللعبة وحدّثها.", "لو بتقع ألعاب مختلفة: جرّب «Windows Memory Diagnostic» للرام." });
        if (code == "e0434352")
            return ("خطأ برمجي (.NET) جوّه البرنامج.", new[] { "حدّث البرنامج، أو ثبّت .NET من مايكروسوفت." });
        return ("اللعبة وقعت من جوّاها.", new[] { "حدّث اللعبة واعمل Repair / Verify.", "حدّث تعريف كارت الشاشة." });
    }

    private static bool IsGpu(string module) =>
        new[] { "amdkmdag", "amduw", "atidxx", "atig6", "amdxc", "amdxx", "amdvlk", "amfrt", "nvwgf2", "nvlddm", "nvd3d", "nvoglv", "d3d10warp" }
            .Any(p => module.StartsWith(p, StringComparison.Ordinal));

    /// <summary>The event's technical line, for whoever wants it.</summary>
    public static string Detail(CrashInfo c) => string.Join(" · ", new[]
    {
        c.App, c.Module.Length > 0 && !string.Equals(c.Module, c.App, StringComparison.OrdinalIgnoreCase) ? c.Module : "", c.Code.Length > 0 ? "0x" + c.Code.Replace("0x", "") : "",
        c.At.ToLocalTime().ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture),
    }.Where(x => x.Length > 0));
}

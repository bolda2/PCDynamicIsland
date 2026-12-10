using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace PCDynamicIsland.Core;

/// <summary>How the PC feels, in one word.</summary>
public enum Mood { Comfortable, Busy, Hot, Choked, Tired }

/// <summary>What the mood is read from: the processor and memory load, the hottest temperature (null without Argus), the free share of the
/// system drive, and the app that holds the most memory.</summary>
public sealed record MoodInputs(double? Cpu, double Ram, double? CpuTemp, double? GpuTemp, double? DiskFreePct, string Drive = "C", string TopApp = "", long TopAppBytes = 0);

/// <summary>The mood with its word, the reason in one line, the figures, what to do about it, and its colour.</summary>
public sealed record MoodState(Mood Mood, string Word, string Why, string Figures, string Advice, uint Argb, string Emoji)
{
    public string Title => "الجهاز " + Word;
}

/// <summary>The word the resting island shows (and its colour).</summary>
public sealed record MoodChip(string Word, uint Argb);

/// <summary>
/// "Comfortable", "busy", "hot", "choked" or "tired", from what the PC is doing: the worst of the temperature, the memory and the free space on
/// the system drive decides, two of them at once (or one far gone) make it tired, and a busy processor alone is only "busy". Pure.
/// </summary>
public static class DeviceMood
{
    public const double CpuBusy = 75, RamChoked = 90, RamTired = 95, TempHot = 85, TempTired = 93, DiskLow = 10, DiskTired = 5;

    public static string Word(Mood m) => m switch { Mood.Comfortable => "مرتاح", Mood.Busy => "مشغول", Mood.Hot => "سخن", Mood.Choked => "مخنوق", _ => "تعبان" };

    public static uint Colour(Mood m) => m switch
    {
        Mood.Comfortable => 0xFF30D158,
        Mood.Busy => 0xFF0A84FF,
        Mood.Hot => 0xFFFF9F0A,
        Mood.Choked => 0xFFFF9F0A,
        _ => 0xFFFF453A,
    };

    public static string Emoji(Mood m) => m switch { Mood.Comfortable => "\U0001F60C", Mood.Busy => "⚡", Mood.Hot => "\U0001F975", Mood.Choked => "\U0001F62E", _ => "\U0001F912" };

    private static string N(double v) => Math.Round(v).ToString("0", CultureInfo.InvariantCulture);
    private static string Size(long bytes) => bytes >= 1L << 30 ? (bytes / (double)(1L << 30)).ToString("0.0", CultureInfo.InvariantCulture) + " جيجا" : (bytes >> 20) + " ميجا";

    public const uint Green = 0xFF30D158, Orange = 0xFFFF9F0A, Red = 0xFFFF453A, Blue = 0xFF0A84FF;

    private static int SevTemp(double? t) => t >= TempTired ? 2 : t >= TempHot ? 1 : 0;
    private static int SevRam(double r) => r >= RamTired ? 2 : r >= RamChoked ? 1 : 0;
    private static int SevDisk(double? d) => d is { } v ? (v <= DiskTired ? 2 : v <= DiskLow ? 1 : 0) : 0;
    private static uint Sev(int sev) => sev >= 2 ? Red : sev == 1 ? Orange : Green;

    /// <summary>The card that says why, in the island's check-up look: a ring with the mood, then a row for each vital with its figure and a bar,
    /// the worst first, and the advice in the row that needs it.</summary>
    public static CheckCard Card(MoodState s, MoodInputs i)
    {
        var rows = new List<(int Sev, CheckRow Row)>();
        if (i.Cpu is { } cpu)
        {
            bool busy = cpu >= CpuBusy;
            rows.Add((cpu >= 90 ? 1 : 0, new CheckRow("\u2699", cpu >= 90 ? Orange : busy ? Blue : Green, "المعالج", busy ? "شغال جامد دلوقتي، وده عادي لحد ما الشغل يخلص" : "هادي", N(cpu) + "%", Bar: cpu / 100)));
        }
        int sr = SevRam(i.Ram);
        string ramNote = sr == 0 ? "عادي" : i.TopApp.Length > 0 ? $"أكتر واحد: {i.TopApp} واخد {Size(i.TopAppBytes)} — قفله يرجّعله النفس" : "قفل البرامج اللي مش محتاجها";
        rows.Add((sr, new CheckRow("\U0001F9E0", Sev(sr), "الرام", ramNote, N(i.Ram) + "%", Bar: i.Ram / 100)));
        double? temp = i.CpuTemp is { } c ? (i.GpuTemp is { } g ? Math.Max(c, g) : c) : i.GpuTemp;
        if (temp is { } tv)
        {
            int st = SevTemp(tv);
            string both = i.CpuTemp is { } ct && i.GpuTemp is { } gt ? $"المعالج {N(ct)}° · الكارت {N(gt)}°" : i.CpuTemp is { } c1 ? $"المعالج {N(c1)}°" : $"الكارت {N(i.GpuTemp!.Value)}°";
            rows.Add((st, new CheckRow("\U0001F321", Sev(st), "الحرارة", st > 0 ? both + " — لو بقت عادة نضّف التراب" : both, N(tv) + "°", Bar: Math.Clamp(tv / 100, 0, 1))));
        }
        if (i.DiskFreePct is { } free)
        {
            int sd = SevDisk(free);
            rows.Add((sd, new CheckRow("\U0001F4BE", Sev(sd), $"الهارد {i.Drive}:", sd > 0 ? $"فاضل {N(free)}% — ابدأ بالتنضيف" : $"فاضل {N(free)}%", N(free) + "%", Bar: Math.Clamp(free / 100, 0, 1))));
        }
        var ordered = new List<CheckRow>();
        foreach (var r in rows.OrderByDescending(r => r.Sev)) ordered.Add(r.Row);
        return new CheckCard(s.Title, s.Why, -1, s.Argb, ordered, Array.Empty<string>(), s.Emoji);
    }

    public static MoodState Evaluate(MoodInputs i)
    {
        double? temp = i.CpuTemp is { } c ? (i.GpuTemp is { } g ? Math.Max(c, g) : c) : i.GpuTemp;
        string hotPart = i.CpuTemp is { } ct && (i.GpuTemp is not { } gt || ct >= gt) ? "المعالج" : "الكارت";
        int sevTemp = temp >= TempTired ? 2 : temp >= TempHot ? 1 : 0;
        int sevRam = i.Ram >= RamTired ? 2 : i.Ram >= RamChoked ? 1 : 0;
        int sevDisk = i.DiskFreePct is { } d ? (d <= DiskTired ? 2 : d <= DiskLow ? 1 : 0) : 0;
        int cats = (sevTemp > 0 ? 1 : 0) + (sevRam > 0 ? 1 : 0) + (sevDisk > 0 ? 1 : 0);
        Mood mood = cats >= 2 || sevTemp == 2 || sevRam == 2 || sevDisk == 2 ? Mood.Tired        // two troubles at once, or one far gone
            : sevTemp > 0 ? Mood.Hot
            : sevRam > 0 || sevDisk > 0 ? Mood.Choked
            : i.Cpu >= CpuBusy ? Mood.Busy : Mood.Comfortable;

        // with several troubles each is short; alone, the memory names the app that holds it
        bool alone = cats == 1;
        string ramWhy = $"الرام {N(i.Ram)}%" + (alone && i.TopApp.Length > 0 && i.Ram >= RamChoked ? $" — {i.TopApp} واخد {Size(i.TopAppBytes)}" : "");
        var reasons = new List<string>();
        if (sevTemp > 0) reasons.Add($"{hotPart} {N(temp!.Value)}°");
        if (sevRam > 0) reasons.Add(ramWhy);
        if (sevDisk > 0) reasons.Add($"الهارد {i.Drive}: فاضل {N(i.DiskFreePct!.Value)}%");
        string why = mood switch
        {
            Mood.Comfortable => "كل حاجة هادية",
            Mood.Busy => $"المعالج شغال {N(i.Cpu!.Value)}%",
            Mood.Tired when reasons.Count > 1 => reasons[0] + " · " + reasons[1],
            _ => reasons.Count > 0 ? reasons[0] : "فيه حاجة مش مظبوطة",
        };

        var figs = new List<string>();
        if (i.Cpu is { } cpu) figs.Add($"المعالج {N(cpu)}%");
        figs.Add($"الرام {N(i.Ram)}%");
        if (temp is { } tt) figs.Add($"الحرارة {N(tt)}°");
        if (i.DiskFreePct is { } df) figs.Add($"الهارد {i.Drive}: فاضل {N(df)}%");

        string advice = mood switch
        {
            Mood.Comfortable => "",
            Mood.Busy => "عادي لحد ما الشغل يخلص",
            Mood.Hot => "لو بقت عادة نضّف التراب من الجهاز",
            Mood.Choked => sevRam > 0 ? (i.TopApp.Length > 0 ? $"قفل {i.TopApp} يرجّعله النفس" : "قفل البرامج اللي مش محتاجها") : "فضّي مساحة على الهارد",
            _ => sevDisk > 0 ? "ابدأ بتنضيف الهارد" : sevRam > 0 ? "قفل البرامج اللي مش محتاجها" : "سيبه يهدى شوية",
        };
        return new MoodState(mood, Word(mood), why, string.Join(" · ", figs), advice, Colour(mood), Emoji(mood));
    }
}

/// <summary>The mood that is shown: it changes only after the new one has held for a while (20 seconds, 30 to calm down), so the word
/// never flickers with a spike.</summary>
public sealed class MoodTracker
{
    public const double ChangeAfterSeconds = 20, CalmAfterSeconds = 30;
    private MoodState? _shown, _candidate;
    private DateTime _since;

    public MoodState? Shown => _shown;

    /// <summary>Takes the latest reading; true when the shown mood changed (the first reading counts).</summary>
    public bool Update(MoodState now, DateTime utc)
    {
        if (_shown == null) { _shown = now; return true; }
        if (now.Mood == _shown.Mood) { _shown = now; _candidate = null; return false; }      // the same mood: its figures stay fresh
        if (_candidate == null || _candidate.Mood != now.Mood) { _candidate = now; _since = utc; return false; }
        _candidate = now;
        double need = now.Mood == Mood.Comfortable ? CalmAfterSeconds : ChangeAfterSeconds;
        if ((utc - _since).TotalSeconds < need) return false;
        _shown = now; _candidate = null;
        return true;
    }

    public void Reset() { _shown = null; _candidate = null; }
}

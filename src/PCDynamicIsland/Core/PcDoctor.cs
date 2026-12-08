using System;
using System.Collections.Generic;
using System.Linq;

namespace PCDynamicIsland.Core;

public enum DoctorKind { Startup, Disk, TempFiles, Downloads, Heat, Dust, Crash, Ram, Restart }

/// <summary>One finding of the weekly check-up: fine or worth attention, a few words, a full sentence, the number that matters, what
/// opens to fix it, the names behind it and (for a disk) how full it is.</summary>
public sealed record DoctorItem(bool Attention, DoctorKind Kind, string Title, string Text, string Value = "", string Open = "", string Detail = "", double Bar = -1);

/// <summary>The weekly doctor: start-up programs, disk space, temperatures and dust, memory, restarts and crashes, with what to do about
/// each. Pure.</summary>
public static class PcDoctor
{
    public static List<DoctorItem> Check(PcSnapshot s, IReadOnlyList<ThermalDay> history, DustCheck dust, IReadOnlyList<CrashInfo> weekCrashes)
    {
        var items = new List<DoctorItem>();
        var on = s.Startup.Where(a => a.Enabled).Select(a => a.Name).ToList();
        items.Add(on.Count >= 9
            ? new DoctorItem(true, DoctorKind.Startup, "برامج كتير بتفتح مع ويندوز", $"{on.Count} برنامج بيفتحوا مع ويندوز. اقفل اللي مش محتاجه.", $"{on.Count}", "ms-settings:startupapps", string.Join(", ", on))
            : new DoctorItem(false, DoctorKind.Startup, "برامج البدء", $"برامج البدء معقولة ({on.Count}).", $"{on.Count}", "ms-settings:startupapps"));
        foreach (var d in s.Drives.Where(d => d.FreeShare < 0.15))
            items.Add(new DoctorItem(true, DoctorKind.Disk, $"قرص {PcText.Ltr(d.Name.TrimEnd(':'))} قرّب يتملي", $"قرص {PcText.Ltr(d.Name.TrimEnd(':'))} فاضل فيه {PcText.Size(d.Free)} بس ({PcText.Percent(d.FreeShare)}).",
                PcText.Plain(PcText.Percent(1 - d.FreeShare)), "ms-settings:storagesense", $"فاضل {PcText.Size(d.Free)} من {PcText.Size(d.Total)}", 1 - d.FreeShare));
        if (s.TempFiles > 2L << 30) items.Add(new DoctorItem(true, DoctorKind.TempFiles, "ملفات مؤقتة متكوّمة", $"ملفات مؤقتة متكوّمة: {PcText.Size(s.TempFiles)}.", PcText.Plain(PcText.Size(s.TempFiles)), "ms-settings:storagesense"));
        if (s.OldDownloads > 3L << 30) items.Add(new DoctorItem(true, DoctorKind.Downloads, "تنزيلات قديمة", $"في التنزيلات {PcText.Size(s.OldDownloads)} ما اتفتحتش من شهر.", PcText.Plain(PcText.Size(s.OldDownloads)), "shell:Downloads"));
        if (s.Drives.All(d => d.FreeShare >= 0.15) && s.TempFiles <= 2L << 30) items.Add(new DoctorItem(false, DoctorKind.Disk, "المساحة", "المساحة كويسة."));
        var week = history.OrderByDescending(d => d.Day, StringComparer.Ordinal).Take(7).ToList();
        double max = week.Count > 0 ? week.Max(d => d.Max) : Math.Max(s.CpuTemp ?? 0, s.GpuTemp ?? 0);
        if (max > 0) items.Add(max >= 88
            ? new DoctorItem(true, DoctorKind.Heat, "الحرارة عالية", $"أعلى حرارة الأسبوع ده {PcText.Degrees(max)}. شوف التهوية.", $"{max:0}°")
            : new DoctorItem(false, DoctorKind.Heat, "الحرارة", $"أعلى حرارة الأسبوع ده {PcText.Degrees(max)}.", $"{max:0}°"));
        bool dusty = dust.Level is DustLevel.Dusty or DustLevel.Warming;
        items.Add(new DoctorItem(dusty, DoctorKind.Dust, dusty ? "التراب بدأ يأثر" : dust.Level == DustLevel.Collecting ? "التراب (بجمّع قراءات)" : "التراب",
            ThermalTrend.Line(dust), dusty ? $"+{dust.Rise:0}°" : ""));
        if (weekCrashes.Count > 0)
        {
            var apps = weekCrashes.GroupBy(c => FriendlyApp(c.App), StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).Take(3)
                .Select(g => g.Count() > 1 ? $"{g.Key} ×{g.Count()}" : g.Key).ToList();
            string title = weekCrashes.Count == 1 ? "برنامج وقع الأسبوع ده" : "برامج وقعت الأسبوع ده";
            items.Add(new DoctorItem(true, DoctorKind.Crash, title, weekCrashes.Count == 1 ? "برنامج وقع الأسبوع ده." : $"برامج وقعت {weekCrashes.Count} مرات الأسبوع ده.",
                $"{weekCrashes.Count}×", "eventvwr.msc", string.Join("، ", apps)));
        }
        if (s.RamShare >= 0.8) items.Add(new DoctorItem(true, DoctorKind.Ram, "الرام شبه مليانة", $"الرام {PcText.Percent(s.RamShare)} دلوقتي.", PcText.Plain(PcText.Percent(s.RamShare)), "taskmgr", string.Join(", ", s.TopRam.Take(3).Select(p => p.Name)), s.RamShare));
        else items.Add(new DoctorItem(false, DoctorKind.Ram, "الرام", $"الرام {PcText.Percent(s.RamShare)}.", PcText.Plain(PcText.Percent(s.RamShare))));
        if (s.RestartPending) items.Add(new DoctorItem(true, DoctorKind.Restart, "تحديث مستني ريستارت", "تحديث ويندوز مستني ريستارت.", "", "ms-settings:windowsupdate"));
        else if (s.Uptime.TotalDays >= 7) items.Add(new DoctorItem(true, DoctorKind.Restart, "محتاج ريستارت", $"الجهاز شغال من {PcText.Span(s.Uptime)} من غير ريستارت.", PcText.Days((int)s.Uptime.TotalDays)));
        // what needs you first, the most pressing at the top
        int Weight(DoctorItem i) => i.Kind switch { DoctorKind.Disk => 0, DoctorKind.Heat => 1, DoctorKind.Dust => 2, DoctorKind.Crash => 3, DoctorKind.Ram => 4, DoctorKind.Restart => 5, _ => 6 };
        return items.OrderByDescending(i => i.Attention).ThenBy(Weight).ToList();
    }

    /// <summary>A crashed program's name as a person would say it.</summary>
    public static string FriendlyApp(string exe)
    {
        string n = exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? exe[..^4] : exe;
        return n.ToLowerInvariant() switch
        {
            var x when x.StartsWith("rtkaud", StringComparison.Ordinal) => "تعريف الصوت (Realtek)",
            "audiodg" => "صوت ويندوز", "explorer" => "مستكشف الملفات", "dwm" => "عرض النوافذ", "searchhost" => "بحث ويندوز", "startmenuexperiencehost" => "قايمة ابدأ",
            "chrome" => "Chrome", "msedge" => "Edge", "brave" => "Brave", "discord" => "Discord", "steam" or "steamwebhelper" => "Steam", "spotify" => "Spotify",
            _ => n,
        };
    }

    /// <summary>"حاجتين محتاجين منك" / "كله تمام".</summary>
    public static string Headline(IReadOnlyList<DoctorItem> items)
    {
        int n = items.Count(i => i.Attention);
        return n == 0 ? "كله تمام الأسبوع ده" : n == 1 ? "حاجة واحدة محتاجة منك" : n == 2 ? "حاجتين محتاجين منك" : $"{n} حاجات محتاجة منك";
    }

    private static (string Icon, uint Argb) Look(DoctorKind k) => k switch
    {
        DoctorKind.Startup => ("", 0xFFB18CFF), DoctorKind.Disk => ("", 0xFFFFB454), DoctorKind.TempFiles => ("", 0xFF7CC7FF),
        DoctorKind.Downloads => ("", 0xFF7CC7FF), DoctorKind.Heat => ("", 0xFFFF7A6B), DoctorKind.Dust => ("", 0xFFFFB454),
        DoctorKind.Crash => ("", 0xFFFF7A6B), DoctorKind.Ram => ("", 0xFFFFB454), _ => ("", 0xFF6EE7B7),
    };

    private static string Button(DoctorKind k) => k switch { DoctorKind.Crash => "شوف", DoctorKind.Downloads => "افتح", _ => "صلّح" };

    /// <summary>The check-up as a card: what needs you, one line each, and what's fine at the bottom. <paramref name="full"/> = every one,
    /// with the names behind it (the report); otherwise the three most pressing.</summary>
    public static CheckCard Card(IReadOnlyList<DoctorItem> items, bool full = false)
    {
        var need = items.Where(i => i.Attention).ToList();
        var rows = need.Take(full ? 12 : 3).Select(i =>
        {
            var (icon, argb) = Look(i.Kind);
            string detail = i.Kind switch
            {
                DoctorKind.Startup => full ? i.Detail : "اقفل اللي مش محتاجه وهيفتح أسرع",
                DoctorKind.Disk => i.Detail,
                DoctorKind.Crash => i.Detail,
                DoctorKind.TempFiles => "امسحها وهتفضّي مساحة",
                DoctorKind.Downloads => "ما اتفتحتش من شهر",
                DoctorKind.Heat => "شوف التهوية والتراب",
                DoctorKind.Dust => "نضّف المراوح والفلاتر",
                DoctorKind.Ram => i.Detail,
                _ => i.Open.Length > 0 ? "اعمل ريستارت لما تفضى" : "ريستارت واحد بيخليه أخف",
            };
            return new CheckRow(icon, argb, i.Title, detail, i.Value, i.Open.Length > 0 ? Button(i.Kind) : "", i.Open, i.Bar);
        }).ToList();
        var fine = items.Where(i => !i.Attention).Select(i => i.Title + (i.Kind == DoctorKind.Heat && i.Value.Length > 0 ? " " + PcText.Ltr(i.Value) : "")).ToList();
        string subtitle = need.Count > rows.Count ? $"{Headline(items)} · أهم {rows.Count} هنا" : Headline(items);
        uint accent = need.Count == 0 ? 0xFF6EE7B7 : need.Count <= 2 ? 0xFFFFC94A : 0xFFFF8A65;
        return new CheckCard("دكتور الأسبوع", subtitle, need.Count, accent, rows, fine);
    }

    public static PcAnswer Report(IReadOnlyList<DoctorItem> items) => new("تقرير الأسبوع · " + Headline(items),
        items.SelectMany(i => new[] { (i.Attention ? "⚠ " : "✓ ") + i.Text, i.Kind == DoctorKind.Disk ? "" : i.Detail }).Where(l => l.Length > 0).ToList(),
        items.Where(i => i.Attention && i.Open.Length > 0).Select(i => (i.Kind == DoctorKind.Startup ? "برامج البدء" : i.Title, i.Open)).Distinct().ToList(),
        Card(items, full: true));

    /// <summary>A week since the last check-up (or never): due.</summary>
    public static bool Due(string lastDay, DateTime today) =>
        !DateTime.TryParseExact(lastDay, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d) || (today.Date - d).TotalDays >= 7;
}

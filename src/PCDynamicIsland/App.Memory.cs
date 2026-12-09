using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Threading;
using PCDynamicIsland.Core;
using PCDynamicIsland.Modules;
using PCDynamicIsland.Views;

namespace PCDynamicIsland;

/// <summary>"Your PC's memory": what the island showed (messages, copied links, downloads) can be asked about later. Kept encrypted for
/// your Windows account, for 30 days, and can be switched off or wiped in Settings.</summary>
public sealed partial class App
{
    private MemoryBook _memory = new();
    private readonly DispatcherTimer _memorySave = new() { Interval = TimeSpan.FromSeconds(5) };
    private static string MemoryPath => Path.Combine(Logger.Dir, "memory.dat");

    private void InitMemory()
    {
        if (_s.DeviceMemory) _memory = MemoryBook.FromJson(SecretProtector.Unprotect(ReadText(MemoryPath)));
        _memory.Trim(DateTime.Now);
        _memorySave.Tick += (_, _) => SaveMemory();
        _bus.Subscribe<NotificationPosted>(n => UI(() =>
        {
            if (n.Source is "focus" or "reminder" or "reminder-set" or "timer" or "settings") return;
            Remember(new MemoryItem { Kind = MemoryKind.Message, Title = n.Title, Text = n.Message, From = n.Source, Link = LinkCheck.FirstLink(n.Title + " " + n.Message) ?? "" });
        }));
        _bus.Subscribe<ClipboardCopied>(c => UI(() =>
        {
            // only links are remembered from the clipboard, never other copied text
            if (c.Text.Length <= 600 && LinkCheck.FirstLink(c.Text) is { } link)
                Remember(new MemoryItem { Kind = MemoryKind.Link, Title = link, Text = c.Text.Trim() == link ? "" : c.Text.Trim(), From = "نسخته", Link = link });
        }));
        _bus.Subscribe<DownloadFinished>(d => UI(() => Remember(new MemoryItem { Kind = MemoryKind.Download, Title = Path.GetFileName(d.Path), From = "التحميلات", Path = d.Path })));
        SettingsWindow.ForgetMemory = ForgetMemory;
        _island.MemoryHotkey += OpenMemory;
    }

    private void Remember(MemoryItem item)
    {
        if (!_s.DeviceMemory || _studio) return;
        item.At = DateTime.Now;
        if (_memory.Add(item)) _memorySave.Start();
    }

    private void SaveMemory()
    {
        _memorySave.Stop();
        WriteText(MemoryPath, SecretProtector.Protect(_memory.ToJson()));
    }

    private void ForgetMemory()
    {
        _memory = new MemoryBook();
        _memorySave.Stop();
        try { File.Delete(MemoryPath); } catch (Exception ex) { Logger.Info("Forget memory: " + ex.GetType().Name); }
    }

    private void OpenMemory()
    {
        if (!_s.DeviceMemory) return;
        OpenAsk(answer: new PcAnswer("ذاكرة جهازك", new[]
        {
            "اسأل عن أي حاجة الجزيرة شافتها في آخر ٣٠ يوم: رسالة، لينك نسخته، ملف نزل، نوتة.",
            "مثلاً: «فين اللينك اللي وصلني امبارح؟» أو «الملف اللي نزلته الخميس» أو «رسالة احمد على واتساب».",
        }, Array.Empty<(string, string)>()));
    }

    /// <summary><c>--widget memory-demo</c>: made-up entries, nothing of yours.</summary>
    private void DemoMemory()
    {
        var now = DateTime.Now;
        var items = new List<MemoryItem>
        {
            new() { At = now.AddDays(-1), Kind = MemoryKind.Message, Title = "أحمد", Text = "بص على التشكيل https://www.realmadrid.com/ar/news", From = "WhatsApp", Link = "https://www.realmadrid.com/ar/news" },
            new() { At = now.AddDays(-1).AddHours(-2), Kind = MemoryKind.Link, Title = "https://youtu.be/dQw4w9WgXcQ", From = "نسخته", Link = "https://youtu.be/dQw4w9WgXcQ" },
            new() { At = now.AddDays(-1).AddHours(-5), Kind = MemoryKind.Message, Title = "Mido", Text = "السيرفر بتاع الليلة discord.gg/abc123", From = "Discord", Link = "https://discord.gg/abc123" },
        };
        var (hits, loose) = MemorySearch.Search(items, MemorySearch.Parse("فين اللينك اللي وصلني امبارح؟", now));
        OpenAsk(answer: Found(hits, loose));
    }

    /// <summary>Everything searchable right now: the memory itself, the quick notes and the reminders waiting.</summary>
    private List<MemoryItem> Everything()
    {
        var items = new List<MemoryItem>(_memory.Items);
        try { if (File.Exists(NotesPath)) items.AddRange(MemorySearch.Notes(File.ReadLines(NotesPath))); }
        catch (Exception ex) { Logger.Info("Notes: " + ex.GetType().Name); }
        items.AddRange(_reminders.Pending.Select(r => new MemoryItem { At = r.Due, Kind = MemoryKind.Reminder, Title = r.Text, From = "تذكير" }));
        return items;
    }

    /// <summary>The answer from the memory, or null when the question isn't about it.</summary>
    private PcAnswer? MemoryAnswer(string question, bool onlyIfFound)
    {
        if (!_s.DeviceMemory) return null;
        var q = MemorySearch.Parse(question, DateTime.Now);
        if (onlyIfFound && q.Words.Count == 0) return null;
        var (hits, loose) = MemorySearch.Search(Everything(), q);
        if (onlyIfFound && (hits.Count == 0 || loose)) return null;
        return Found(hits, loose);
    }

    private static PcAnswer Found(IReadOnlyList<MemoryItem> hits, bool loose)
    {
        if (hits.Count == 0)
            return new PcAnswer("ملقتش حاجة", new[] { "الذاكرة فيها اللي عدّى على الجزيرة بس: إشعارات، لينكات نسختها، تحميلات، نوتات. وبتتمسح بعد ٣٠ يوم." }, Array.Empty<(string, string)>());
        var now = DateTime.Now;
        var rows = hits.Select(h => new MemoryHit(
            Formatters.Truncate(h.Kind == MemoryKind.Link && h.Text.Length > 0 ? h.Text : h.Title, 120),
            (h.Kind == MemoryKind.Message && h.Text.Length > 0 ? Formatters.Truncate(h.Text, 90) + "\n" : "") + $"{MemorySearch.When(h.At, now)} · {h.From}",
            h.Link.Length > 0 ? h.Link : h.Path,
            h.Link.Length > 0 ? h.Link : h.Path.Length > 0 ? h.Path : (h.Title + " " + h.Text).Trim())).ToList();
        return new PcAnswer(loose ? "ملقتش الكلمة دي، بس ده أقرب حاجة" : rows.Count == 1 ? "لقيتها" : $"لقيت {rows.Count}", Array.Empty<string>(), Array.Empty<(string, string)>(), Hits: rows);
    }
}

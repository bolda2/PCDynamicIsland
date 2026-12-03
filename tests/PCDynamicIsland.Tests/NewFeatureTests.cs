using System;
using System.IO;
using System.Linq;
using PCDynamicIsland.Core;
using Xunit;

namespace PCDynamicIsland.Tests;

// Pure-logic tests only (no WPF/WinRT types), so this file is also compiled by tools/logic-check on Linux.

public class SystemStatsTests
{
    [Fact]
    public void CpuPercentUsesKernelIncludingIdle()
    {
        // delta idle 50, delta kernel 100 (includes idle), delta user 100 -> total 200, busy 150 -> 75 %
        var prev = new CpuTimes(100, 200, 100);
        var cur = new CpuTimes(150, 300, 200);
        Assert.Equal(75.0, SystemStatsCalculator.CpuPercent(prev, cur), 3);
    }

    [Fact]
    public void FirstSampleHasNoCpuValueThenValues()
    {
        var c = new SystemStatsCalculator();
        Assert.Null(c.Update(new CpuTimes(0, 0, 0)));
        Assert.Equal(50.0, c.Update(new CpuTimes(50, 100, 0)) ?? -1, 3);
        c.Reset();
        Assert.Null(c.Update(new CpuTimes(10, 20, 0)));
    }

    [Fact]
    public void CounterGoingBackwardsOrNoProgressIsZeroNotNegative()
    {
        Assert.Equal(0.0, SystemStatsCalculator.CpuPercent(new CpuTimes(100, 200, 100), new CpuTimes(50, 100, 50)), 3);
        Assert.Equal(0.0, SystemStatsCalculator.CpuPercent(new CpuTimes(1, 2, 3), new CpuTimes(1, 2, 3)), 3);
    }

    [Fact]
    public void RamPercentHandlesZeroTotal()
    {
        Assert.Equal(50.0, SystemStatsCalculator.RamPercent(4, 8), 3);
        Assert.Equal(0.0, SystemStatsCalculator.RamPercent(4, 0), 3);
    }

    [Fact]
    public void SizeFormatting()
    {
        Assert.Equal("8.0 GB", Formatters.Size(8.0 * 1024 * 1024 * 1024));
        Assert.Equal("500 MB", Formatters.Size(500.0 * 1024 * 1024));
        Assert.Equal("16 GB", Formatters.Size(16.0 * 1024 * 1024 * 1024));
        Assert.Equal("0 B", Formatters.Size(-5));
    }

    [Fact]
    public void SystemCardShowsCpuRamAndProgress()
    {
        var c = WidgetCards.SystemStats(new SystemStatsChanged(50, 25, 4UL * 1024 * 1024 * 1024, 16UL * 1024 * 1024 * 1024));
        Assert.True(c.Kind == IslandKind.SystemStats);
        Assert.Contains("CPU 50%", c.Title);
        Assert.Contains("RAM 25%", c.Title);
        Assert.Contains("4.0 GB of 16 GB", c.Subtitle);
        Assert.Equal(0.5, c.Progress, 3);
        var first = WidgetCards.SystemStats(new SystemStatsChanged(null, 10, 1, 10));
        Assert.Contains("CPU --%", first.Title);
        Assert.Equal(0.0, first.Progress, 3);
        Assert.Equal(IslandKind.SystemStats, WidgetCards.SystemMeasuring().Kind);
    }
}

public class PrivacyTests
{
    [Fact]
    public void InUseOnlyWhenStartedAndNotStopped()
    {
        Assert.True(PrivacyLogic.IsInUse(5, 0));
        Assert.False(PrivacyLogic.IsInUse(5, 7));
        Assert.False(PrivacyLogic.IsInUse(0, 0));
    }

    [Fact]
    public void AppNamesFromConsentStoreKeys()
    {
        Assert.Equal("Zoom", PrivacyLogic.AppName("C:#Program Files#Zoom#bin#Zoom.exe"));
        Assert.Equal("Microsoft.WindowsCamera", PrivacyLogic.AppName("Microsoft.WindowsCamera_8wekyb3d8bbwe"));
        Assert.Equal("An app", PrivacyLogic.AppName(""));
    }

    [Fact]
    public void PrivacyCardTitles()
    {
        var mic = WidgetCards.Privacy(new PrivacyChanged(true, false, "Zoom", ""));
        Assert.Equal("Microphone in use", mic.Title);
        Assert.Equal("Zoom", mic.Subtitle);
        Assert.True(mic.Kind == IslandKind.Notification && mic.Priority == 3);
        var both = WidgetCards.Privacy(new PrivacyChanged(true, true, "Teams", "Zoom"));
        Assert.Equal("Microphone and camera in use", both.Title);
        Assert.Contains("Teams", both.Subtitle);
        Assert.Contains("Zoom", both.Subtitle);
        Assert.Equal("Camera in use", WidgetCards.Privacy(new PrivacyChanged(false, true, "", "Zoom")).Title);
    }
}

public class NotificationHistoryTests
{
    [Fact]
    public void KeepsOnlyTheNewestAndReturnsNewestFirst()
    {
        var h = new NotificationHistory(20);
        for (int i = 0; i < 25; i++) h.Add("T" + i, "m", "src");
        Assert.Equal(20, h.Count);
        var r = h.Recent(3);
        Assert.Equal(new[] { "T24", "T23", "T22" }, r.Select(x => x.Title).ToArray());
    }

    [Fact]
    public void IgnoresEmptyAndConsecutiveDuplicatesAndClears()
    {
        var h = new NotificationHistory();
        h.Add("", "  ", "x");
        h.Add("A", "b", "cli"); h.Add("A", "b", "cli");
        Assert.Equal(1, h.Count);
        h.Add("A", "b", "settings");
        Assert.Equal(2, h.Count);
        h.Clear();
        Assert.Equal(0, h.Count);
    }

    [Fact]
    public void HistoryCardListsItemsAndClearAction()
    {
        bool cleared = false;
        var empty = WidgetCards.History(new NotificationHistory().Recent(6), 0, () => { });
        Assert.Equal("No notifications yet", empty.Subtitle);

        var h = new NotificationHistory();
        h.Add("Build done", "All green", "cli", new DateTime(2026, 1, 1, 9, 5, 0));
        h.Add("Mail", "", "cli", new DateTime(2026, 1, 1, 9, 6, 0));
        h.Add("Update", "ready", "cli", new DateTime(2026, 1, 1, 9, 7, 0));
        var card = WidgetCards.History(h.Recent(6), h.Count, () => cleared = true);
        Assert.True(card.Kind == IslandKind.History);
        Assert.Contains("09:05  Build done", card.Body);
        Assert.Contains("09:07  Update", card.Body);
        Assert.Equal("Clear", card.Action1);
        Assert.True(card.Expandable);
        card.OnAction1!();
        Assert.True(cleared);
    }

    [Fact]
    public void BodyLinesCountsWrappedRows()
    {
        Assert.Equal(1, WidgetCards.BodyLines(""));
        Assert.Equal(2, WidgetCards.BodyLines("a\nb"));
        Assert.Equal(2, WidgetCards.BodyLines(new string('x', 104)));
        Assert.Equal(3, WidgetCards.BodyLines(new string('x', 53) + "\r\nshort"));
    }
}

public class SecretProtectorTests
{
    [Fact]
    public void RoundTripsAndDoesNotStorePlainText()
    {
        var stored = SecretProtector.Protect("s3cret-pw");
        Assert.True(stored != "s3cret-pw" && !stored.Contains("s3cret-pw"));
        Assert.Equal("s3cret-pw", SecretProtector.Unprotect(stored));
        Assert.Equal("", SecretProtector.Protect(""));
        Assert.Equal("", SecretProtector.Unprotect(""));
    }

    [Fact]
    public void UnprefixedValueIsTreatedAsLegacyPlainText()
    {
        Assert.Equal("old", SecretProtector.Unprotect("old"));
        Assert.Equal("", SecretProtector.Unprotect("b64:%%%not-base64%%%"));
    }

    [Fact]
    public void PlainTextPasswordInOldSettingsFileIsMigratedAndRemoved()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pcdi-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "settings.json");
        File.WriteAllText(file, "{ \"VlcPort\": 9090, \"VlcPassword\": \"old-secret\" }");
        var s = AppSettings.Load(file);
        Assert.Equal("old-secret", s.VlcSecret);
        Assert.Equal(9090, s.VlcPort);
        var text = File.ReadAllText(file);
        Assert.False(text.Contains("old-secret"));
        Assert.False(text.Contains("\"VlcPassword\""));
        Assert.Equal("old-secret", AppSettings.Load(file).VlcSecret);
    }
}

public class ReminderTests
{
    private static readonly DateTime Now = new(2026, 11, 2, 10, 0, 0);

    private static ReminderItem Parse(string s)
    {
        Assert.True(ReminderParser.TryParse(s, Now, out var r));
        return r!;
    }

    [Fact]
    public void RelativeDurations()
    {
        var a = Parse("10m stretch");
        Assert.Equal(Now.AddMinutes(10), a.Due);
        Assert.Equal("stretch", a.Text);
        Assert.Equal(Now.AddMinutes(90), Parse("1h30m call mum").Due);
        Assert.Equal(Now.AddSeconds(45), Parse("45s tea").Due);
        Assert.Equal(Now.AddMinutes(15), Parse("15 tea").Due);
        var inForm = Parse("in 5m check oven");
        Assert.Equal(Now.AddMinutes(5), inForm.Due);
        Assert.Equal("check oven", inForm.Text);
        Assert.Equal("Reminder", Parse("10m").Text);
    }

    [Fact]
    public void ClockTimesUseNextOccurrence()
    {
        Assert.Equal(new DateTime(2026, 11, 2, 14, 30, 0), Parse("14:30 stand-up").Due);
        Assert.Equal(new DateTime(2026, 11, 3, 9, 0, 0), Parse("09:00 early").Due);
        var at = Parse("at 9:05 train");
        Assert.Equal(new DateTime(2026, 11, 3, 9, 5, 0), at.Due);
        Assert.Equal("train", at.Text);
    }

    [Fact]
    public void RejectsNonsenseZeroAndTooFarAway()
    {
        foreach (var bad in new[] { "", "   ", "soon stretch", "0m x", "m x", "8d x", "200h x", "in", "25:00 x" })
        {
            Assert.False(ReminderParser.TryParse(bad, Now, out _));
        }
    }

    [Fact]
    public void StorePersistsOrdersAndTakesDue()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pcdi-test-" + Guid.NewGuid().ToString("N"));
        var file = Path.Combine(dir, "reminders.json");
        var store = new ReminderStore(file);
        var late = new ReminderItem(new DateTime(2026, 11, 2, 12, 0, 0), "late");
        var soon = new ReminderItem(new DateTime(2026, 11, 2, 10, 5, 0), "soon");
        store.Add(late); store.Add(soon);
        Assert.Equal(new[] { "soon", "late" }, store.Items.Select(i => i.Text).ToArray());

        var reloaded = new ReminderStore(file);
        Assert.Equal(2, reloaded.Items.Count);

        Assert.Equal(0, reloaded.TakeDue(new DateTime(2026, 11, 2, 10, 0, 0)).Count);
        var due = reloaded.TakeDue(new DateTime(2026, 11, 2, 10, 6, 0));
        Assert.Equal(1, due.Count);
        Assert.Equal("soon", due[0].Text);
        Assert.Equal(1, new ReminderStore(file).Items.Count);
        Assert.True(reloaded.Remove(late));
        Assert.Equal(0, new ReminderStore(file).Items.Count);
    }
}

public class AdaptiveAndAppAudioTests
{
    private static BatterySnapshot Bat(int pct, bool plugged, bool has = true) => new(has, pct, plugged, false, null);

    [Fact]
    public void EffectsAreReducedOnlyOnLowBatteryWhileUnplugged()
    {
        Assert.True(AdaptivePolicy.ShouldReduceEffects(true, Bat(20, false), 30));
        Assert.True(AdaptivePolicy.ShouldReduceEffects(true, Bat(30, false), 30));
        Assert.False(AdaptivePolicy.ShouldReduceEffects(true, Bat(31, false), 30));
        Assert.False(AdaptivePolicy.ShouldReduceEffects(true, Bat(10, true), 30));
        Assert.False(AdaptivePolicy.ShouldReduceEffects(false, Bat(10, false), 30));
        Assert.False(AdaptivePolicy.ShouldReduceEffects(true, null, 30));
        Assert.False(AdaptivePolicy.ShouldReduceEffects(true, Bat(10, false, has: false), 30));
    }

    [Fact]
    public void ProcessNamesPerSource()
    {
        Assert.True(MediaSourceCatalog.ProcessNames(MediaSource.Spotify).Contains("Spotify"));
        Assert.True(MediaSourceCatalog.ProcessNames(MediaSource.Brave).Contains("brave"));
        Assert.True(MediaSourceCatalog.ProcessNames(MediaSource.YouTubeMusic).Contains("chrome"));
        Assert.Equal(0, MediaSourceCatalog.ProcessNames(MediaSource.Other).Length);
    }
}

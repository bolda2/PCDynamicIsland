using System;
using PCDynamicIsland.Core;
using Xunit;

namespace PCDynamicIsland.Tests;

/// <summary>The PC's mood in one word: what decides it, what it says, and that it never flickers.</summary>
public class DeviceMoodTests
{
    private static MoodInputs In(double cpu = 12, double ram = 46, double? cpuT = 52, double? gpuT = 48, double? disk = 38, string app = "", long bytes = 0) =>
        new(cpu, ram, cpuT, gpuT, disk, "C", app, bytes);

    [Fact]
    public void AQuietPcIsComfortable()
    {
        var s = DeviceMood.Evaluate(In());
        Assert.Equal(Mood.Comfortable, s.Mood);
        Assert.Equal("مرتاح", s.Word);
        Assert.Equal("كل حاجة هادية", s.Why);
        Assert.Equal("", s.Advice);
        Assert.Contains("المعالج 12%", s.Figures);
    }

    [Fact]
    public void AProcessorWorkingHardOnItsOwnIsOnlyBusy()
    {
        var s = DeviceMood.Evaluate(In(cpu: 82));
        Assert.Equal(Mood.Busy, s.Mood);
        Assert.Equal("المعالج شغال 82%", s.Why);
    }

    [Fact]
    public void HeatMakesItHotAndNamesThePart()
    {
        var s = DeviceMood.Evaluate(In(cpuT: 88, gpuT: 60));
        Assert.Equal(Mood.Hot, s.Mood);
        Assert.Equal("المعالج 88°", s.Why);
        Assert.Equal("الكارت 90°", DeviceMood.Evaluate(In(cpuT: 60, gpuT: 90)).Why);
    }

    [Fact]
    public void FullMemoryMakesItChokedAndNamesTheHungriestApp()
    {
        var s = DeviceMood.Evaluate(In(ram: 93, app: "Chrome", bytes: 4400L << 20));
        Assert.Equal(Mood.Choked, s.Mood);
        Assert.Contains("الرام 93%", s.Why); Assert.Contains("Chrome", s.Why); Assert.Contains("4.3 جيجا", s.Why);
        Assert.Contains("قفل Chrome", s.Advice);
    }

    [Fact]
    public void ANearlyFullDriveIsChokedThenTired()
    {
        Assert.Equal(Mood.Choked, DeviceMood.Evaluate(In(disk: 8)).Mood);
        var s = DeviceMood.Evaluate(In(disk: 4));
        Assert.Equal(Mood.Tired, s.Mood);
        Assert.Contains("الهارد C: فاضل 4%", s.Why);
    }

    [Fact]
    public void TwoTroublesAtOnceMakeItTired()
    {
        var s = DeviceMood.Evaluate(In(ram: 92, disk: 5));
        Assert.Equal(Mood.Tired, s.Mood);
        Assert.Contains("الرام 92%", s.Why); Assert.Contains("الهارد C: فاضل 5%", s.Why);
        Assert.Equal(Mood.Tired, DeviceMood.Evaluate(In(ram: 97)).Mood);          // one trouble far gone is enough
        Assert.Equal(Mood.Tired, DeviceMood.Evaluate(In(cpuT: 95)).Mood);
    }

    [Fact]
    public void WithoutTemperaturesOrDiskTheRestStillDecides()
    {
        var s = DeviceMood.Evaluate(new MoodInputs(null, 50, null, null, null));
        Assert.Equal(Mood.Comfortable, s.Mood);
        Assert.DoesNotContain("الحرارة", s.Figures);
        Assert.DoesNotContain("الهارد", s.Figures);
    }

    [Fact]
    public void EveryMoodHasItsOwnWordAndColourOrEmoji()
    {
        var words = new System.Collections.Generic.HashSet<string>(); var emojis = new System.Collections.Generic.HashSet<string>();
        foreach (Mood m in Enum.GetValues<Mood>()) { Assert.True(words.Add(DeviceMood.Word(m))); Assert.True(emojis.Add(DeviceMood.Emoji(m))); }
        Assert.NotEqual(DeviceMood.Colour(Mood.Comfortable), DeviceMood.Colour(Mood.Tired));
    }

    [Fact]
    public void TheWordChangesOnlyAfterTheNewMoodHeldForAWhile()
    {
        var t = new MoodTracker(); var t0 = new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
        var calm = DeviceMood.Evaluate(In()); var busy = DeviceMood.Evaluate(In(cpu: 90));
        Assert.True(t.Update(calm, t0));                                          // the first reading shows
        Assert.False(t.Update(busy, t0.AddSeconds(5)));                           // a spike
        Assert.False(t.Update(busy, t0.AddSeconds(20)));                          // 15 s in: still the old word
        Assert.Equal(Mood.Comfortable, t.Shown!.Mood);
        Assert.True(t.Update(busy, t0.AddSeconds(26)));                           // 21 s: it changes
        Assert.Equal(Mood.Busy, t.Shown!.Mood);
        Assert.False(t.Update(calm, t0.AddSeconds(30)));
        Assert.False(t.Update(calm, t0.AddSeconds(55)));                          // calming down takes 30 s
        Assert.True(t.Update(calm, t0.AddSeconds(61)));
    }

    [Fact]
    public void ASpikeThatGoesAwayNeverChangesTheWord()
    {
        var t = new MoodTracker(); var t0 = DateTime.UtcNow;
        t.Update(DeviceMood.Evaluate(In()), t0);
        t.Update(DeviceMood.Evaluate(In(cpu: 95)), t0.AddSeconds(5));
        t.Update(DeviceMood.Evaluate(In()), t0.AddSeconds(10));                   // calm again before the 20 s
        Assert.False(t.Update(DeviceMood.Evaluate(In(cpu: 95)), t0.AddSeconds(15)));
        Assert.Equal(Mood.Comfortable, t.Shown!.Mood);
    }
}

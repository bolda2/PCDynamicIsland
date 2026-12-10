using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Threading;
using PCDynamicIsland.Core;
using PCDynamicIsland.Modules;

namespace PCDynamicIsland;

public partial class App
{
    private readonly MoodTracker _moodTracker = new();
    private readonly CpuMeter _moodCpu = new();
    private DispatcherTimer? _moodTimer;
    private bool _moodShownOnce;
    private DateTime _moodDiskAt = DateTime.MinValue, _moodAppAt = DateTime.MinValue;
    private double? _moodDiskFree;
    private string _moodDrive = "C", _moodTopApp = "", _moodTopProcess = "";
    private long _moodTopBytes;

    /// <summary>How the PC feels, in one word in the resting island: read every 5 seconds from numbers that cost nothing to read (processor and
    /// memory load, the temperatures Argus already gives, the free space of the system drive). It stops while a game is being played.</summary>
    private void InitMood()
    {
        _island.MoodRequested += ShowMoodCard;
        _moodTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(5) };
        _moodTimer.Tick += (_, _) => MoodTick();
        _moodTimer.Start();
        After(6, MoodTick);
    }

    private void MoodTick()
    {
        try
        {
            if (!_s.DeviceMood) { if (_moodShownOnce) { _island.SetCompactMood(null); _moodShownOnce = false; _moodTracker.Reset(); } return; }
            if (_gameLite || _studio) return;
            var now = DeviceMood.Evaluate(ReadMoodInputs());
            bool changed = _moodTracker.Update(now, DateTime.UtcNow);
            var shown = _moodTracker.Shown!;
            _island.SetCompactMood(new MoodChip(shown.Word, shown.Argb), flash: changed && _moodShownOnce);
            if (changed) Logger.Info($"PC mood: {shown.Word} ({shown.Why})");
            _moodShownOnce = true;
        }
        catch (Exception ex) { Logger.Error("Mood tick failed", ex); }
    }

    private MoodInputs ReadMoodInputs()
    {
        double? cpu = NativeMethods.GetSystemTimes(out var idle, out var kernel, out var user) ? _moodCpu.Sample(new CpuTimes(idle, kernel, user)) : null;
        var mem = new NativeMethods.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<NativeMethods.MEMORYSTATUSEX>() };
        double ram = NativeMethods.GlobalMemoryStatusEx(ref mem) ? mem.dwMemoryLoad : 0;
        var t = _thermal.Latest;
        if ((DateTime.UtcNow - _moodDiskAt).TotalSeconds > 60)
        {
            _moodDiskAt = DateTime.UtcNow;
            try
            {
                var d = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\");
                _moodDiskFree = d.TotalSize > 0 ? 100.0 * d.AvailableFreeSpace / d.TotalSize : null;
                _moodDrive = d.Name.TrimEnd('\\', ':', '/');
            }
            catch { _moodDiskFree = null; }
        }
        // who holds the memory: looked up only while it is short, at most every 30 seconds, off the screen's thread
        if (ram >= DeviceMood.RamChoked - 5 && (DateTime.UtcNow - _moodAppAt).TotalSeconds > 30)
        {
            _moodAppAt = DateTime.UtcNow;
            _ = Task.Run(() =>
            {
                var heavy = GameCenterModule.HeavyApps();
                var top = heavy.OrderByDescending(h => h.Bytes).Cast<(string Name, long Bytes)?>().FirstOrDefault();
                _moodTopProcess = top?.Name ?? ""; _moodTopApp = top is { } h ? GameCenter.Name(h.Name) : ""; _moodTopBytes = top?.Bytes ?? 0;
            });
        }
        else if (ram < DeviceMood.RamChoked - 5) { _moodTopApp = ""; _moodTopProcess = ""; _moodTopBytes = 0; }
        return new MoodInputs(cpu, ram, t?.CpuTemp, t?.GpuTemp, _moodDiskFree, _moodDrive, _moodTopApp, _moodTopBytes);
    }

    /// <summary>The card that says why the PC feels the way it does, with what to do about it.</summary>
    private void ShowMoodCard()
    {
        var m = _moodTracker.Shown ?? DeviceMood.Evaluate(ReadMoodInputs());
        string body = m.Figures + (m.Advice.Length > 0 ? "\n" + m.Advice : "");
        string a1 = "", a2 = "التفاصيل";
        Action? o1 = null;
        if (m.Mood is Mood.Choked or Mood.Tired && _moodTopApp.Length > 0 && _moodTopProcess.Length > 0)
        {
            string app = _moodTopApp, proc = _moodTopProcess;
            a1 = "اقفل " + app;
            o1 = () =>
            {
                int n = GameCenterModule.CloseApps(new[] { proc });
                _mgr.Submit(new IslandRequest(IslandKind.Notification, 2, "mood-closed:" + DateTime.Now.Ticks, 4, n > 0 ? "اتقفل " + app : "ماقدرتش أقفل " + app,
                    "ممكن يسألك تحفظ الأول", Glyph: "\uE73E", Tint: Color.FromRgb(0x30, 0xD1, 0x58), Motion: "check", Rtl: true));
            };
        }
        _mgr.Show(new IslandRequest(IslandKind.Summary, 2, "mood:" + DateTime.Now.Ticks, 12, m.Title, m.Why, Glyph: m.Emoji, EmojiGlyph: true, Body: body, Tall: true,
            Tint: Color.FromRgb((byte)(m.Argb >> 16), (byte)(m.Argb >> 8), (byte)m.Argb), Rtl: true,
            Action1: a1, OnAction1: o1, Action2: a2, OnAction2: () => _mgr.Show(BuildCard(IslandKind.SystemStats), true)), true);
    }

    /// <summary>Preview (<c>--widget mood-ok | mood-busy | mood-hot | mood-ram | mood-tired</c>): the resting island's word and the card, with made-up readings.</summary>
    private void DemoMood(string what)
    {
        _studio = true;
        _island.SetShown(true);
        var i = what switch
        {
            "mood-busy" => new MoodInputs(82, 61, 71, 55, 38),
            "mood-hot" => new MoodInputs(60, 55, 91, 70, 38),
            "mood-ram" => new MoodInputs(40, 94, 62, 55, 38, "C", "Chrome", 4400L << 20),
            "mood-tired" => new MoodInputs(30, 92, 70, 60, 5, "C", "Chrome", 4100L << 20),
            _ => new MoodInputs(12, 46, 52, 48, 38),
        };
        var m = DeviceMood.Evaluate(i);
        _island.SetCompactMood(new MoodChip(m.Word, m.Argb));
        After(1.2, () => _mgr.Show(new IslandRequest(IslandKind.Summary, 2, "mood-demo", 12, m.Title, m.Why, Glyph: m.Emoji, EmojiGlyph: true,
            Body: m.Figures + (m.Advice.Length > 0 ? "\n" + m.Advice : ""), Tall: true, Tint: Color.FromRgb((byte)(m.Argb >> 16), (byte)(m.Argb >> 8), (byte)m.Argb), Rtl: true,
            Action1: i.TopApp.Length > 0 ? "اقفل " + i.TopApp : "", Action2: "التفاصيل"), true));
    }
}

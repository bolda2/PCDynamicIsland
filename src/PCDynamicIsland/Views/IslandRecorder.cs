using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>
/// Records the island itself (not the screen) for promo videos: every time the island draws a frame (up to
/// <see cref="MaxFps"/> a second) it is rendered off-screen and saved with the exact animation time WPF drew it for, plus where the
/// pill was and an optional extra line (the RGB colours), so the video can be rebuilt at a steady 60 fps with every frame in its true
/// place in time. Frames are raw premultiplied BGRA, zlib-compressed on worker threads (much faster than PNG); nothing behind the
/// island (your desktop, your windows) is ever captured.
/// </summary>
public sealed class IslandRecorder
{
    public const int MaxFps = 60;
    private readonly int _maxFps;
    private readonly FrameworkElement _target;
    private readonly Func<Rect>? _pill;
    private readonly string _dir;
    private readonly double _scale;
    private readonly double _seconds;
    private readonly Func<double, string>? _extra;
    private readonly Action? _beforeFrame;
    private readonly BlockingCollection<(int Index, byte[] Pixels, int W, int H)> _queue = new(boundedCapacity: 48);
    private StreamWriter? _side;
    private TimeSpan _t0 = TimeSpan.MinValue, _last = TimeSpan.MinValue;
    private int _n;
    private Task[] _workers = Array.Empty<Task>();
    private TaskCompletionSource<int>? _done;
    private double _renderMs;
    private bool _finishing;
    private readonly System.Collections.Generic.Dictionary<(int, int), RenderTargetBitmap> _rtbs = new();

    /// <param name="pill">Where the pill is (in the target's coordinates), written per frame so the video can centre it.</param>
    /// <param name="extra">Optional line written per frame to frames.csv (for example the RGB colours at that moment).</param>
    /// <param name="beforeFrame">Runs right before each capture (to bring things up to date that normally wait for a quiet moment).</param>
    public IslandRecorder(FrameworkElement target, string dir, double seconds, double scale = 2.4, Func<Rect>? pill = null, Func<double, string>? extra = null,
        Action? beforeFrame = null, int maxFps = MaxFps)
    {
        _target = target; _dir = dir; _seconds = seconds; _scale = scale; _pill = pill; _extra = extra; _beforeFrame = beforeFrame;
        _maxFps = Math.Clamp(maxFps, 10, MaxFps);
    }

    /// <summary>Starts now; the task ends with the number of frames written.</summary>
    public Task<int> Start()
    {
        Directory.CreateDirectory(_dir);
        foreach (var f in Directory.GetFiles(_dir, "f*.*")) File.Delete(f);
        _side = new StreamWriter(Path.Combine(_dir, "frames.csv"));
        _side.WriteLine("index,t,pill_x,pill_y,pill_w,pill_h,extra");
        _done = new TaskCompletionSource<int>();
        _workers = new Task[Math.Clamp(Environment.ProcessorCount / 2, 2, 6)];
        for (int i = 0; i < _workers.Length; i++) _workers[i] = Task.Run(Write);
        CompositionTarget.Rendering += OnFrame;
        return _done.Task;
    }

    private void OnFrame(object? s, EventArgs e)
    {
        if (_finishing) return;
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (_t0 == TimeSpan.MinValue) _t0 = now;
        // one frame per island frame: the island draws at 60 fps even on a 240 Hz screen
        if (_last != TimeSpan.MinValue && (now - _last).TotalMilliseconds < 1000.0 / _maxFps - 1.5) return;
        _last = now;
        double t = (now - _t0).TotalSeconds;
        if (t > _seconds) { Finish(); return; }
        double w = _target.ActualWidth, h = _target.ActualHeight;
        if (w < 2 || h < 2) return;
        var sw = Stopwatch.StartNew();
        _beforeFrame?.Invoke();
        _target.UpdateLayout();          // this frame's sizes, not the last frame's: the image and the pill's place always match
        var r = _pill?.Invoke() ?? Rect.Empty;
        // only the pill and what spills below it (glow, shadow, confetti): the empty rest of the window costs nothing to skip
        double ch = r.IsEmpty ? h : Math.Min(h, r.Bottom + 110);
        int pw = (int)Math.Ceiling(w * _scale), ph = Math.Min((int)Math.Ceiling(h * _scale), ((int)Math.Ceiling(ch * _scale) + 63) / 64 * 64);
        if (!_rtbs.TryGetValue((pw, ph), out var rtb))
            _rtbs[(pw, ph)] = rtb = new RenderTargetBitmap(pw, ph, 96 * _scale, 96 * _scale, PixelFormats.Pbgra32);
        else rtb.Clear();
        rtb.Render(_target);
        var buf = ArrayPool<byte>.Shared.Rent(pw * ph * 4);
        rtb.CopyPixels(buf, pw * 4, 0);
        _renderMs += sw.Elapsed.TotalMilliseconds;
        string pill = r.IsEmpty ? ",,," : FormattableString.Invariant($"{r.X:0.###},{r.Y:0.###},{r.Width:0.###},{r.Height:0.###}");
        _side?.WriteLine(FormattableString.Invariant($"{_n},{t:0.00000},{pill},{_extra?.Invoke(t) ?? ""}"));
        _queue.Add((_n, buf, pw, ph));
        _n++;
    }

    private void Write()
    {
        var head = new byte[8];
        foreach (var (i, px, w, h) in _queue.GetConsumingEnumerable())
        {
            try
            {
                using var fs = File.Create(Path.Combine(_dir, $"f{i:D5}.bgra.z"));
                using var z = new ZLibStream(fs, CompressionLevel.Fastest);
                BitConverter.TryWriteBytes(head, w); BitConverter.TryWriteBytes(head.AsSpan(4), h);
                z.Write(head);
                z.Write(px, 0, w * h * 4);
            }
            catch (Exception ex) { Logger.Error("Recorder frame failed", ex); }
            finally { ArrayPool<byte>.Shared.Return(px); }
        }
    }

    private async void Finish()
    {
        if (_finishing) return;
        _finishing = true;
        CompositionTarget.Rendering -= OnFrame;
        _side?.Dispose(); _side = null;
        _queue.CompleteAdding();
        await Task.WhenAll(_workers);
        Logger.Info($"Recorder: {_n} frames in {_dir} ({_n / Math.Max(0.001, _seconds):0.0} fps, render {_renderMs / Math.Max(1, _n):0.0} ms per frame)");
        _done?.TrySetResult(_n);
    }
}

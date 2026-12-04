using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Views;

/// <summary>
/// Records the island itself (not the screen) as transparent PNG frames at a steady frame rate, for promo videos: each screen
/// refresh renders the island when the next frame is due; if a frame comes late the previous image is repeated so the timing
/// stays true. Nothing behind the island (your desktop, your windows) is ever captured. PNGs are written on worker threads.
/// </summary>
public sealed class IslandRecorder
{
    private readonly FrameworkElement _target;
    private readonly string _dir;
    private readonly double _scale;
    private readonly int _fps;
    private readonly double _seconds;
    private readonly Func<double, string>? _extra;
    private readonly BlockingCollection<(int Index, BitmapSource Frame)> _queue = new(boundedCapacity: 90);
    private readonly Stopwatch _clock = new();
    private StreamWriter? _side;
    private int _next;
    private BitmapSource? _last;
    private Task[] _workers = Array.Empty<Task>();
    private TaskCompletionSource<int>? _done;
    private double _renderMs;
    private int _late;

    /// <param name="extra">Optional line written per frame to frames.csv (for example the RGB colours at that moment).</param>
    public IslandRecorder(FrameworkElement target, string dir, double seconds, int fps = 30, double scale = 2, Func<double, string>? extra = null)
    {
        _target = target; _dir = dir; _seconds = seconds; _fps = fps; _scale = scale; _extra = extra;
    }

    /// <summary>Starts now; the task ends with the number of frames written.</summary>
    public Task<int> Start()
    {
        Directory.CreateDirectory(_dir);
        foreach (var f in Directory.GetFiles(_dir, "f*.png")) File.Delete(f);
        _side = new StreamWriter(Path.Combine(_dir, "frames.csv"));
        _done = new TaskCompletionSource<int>();
        _workers = new Task[3];
        for (int i = 0; i < _workers.Length; i++) _workers[i] = Task.Run(Write);
        _clock.Start();
        CompositionTarget.Rendering += OnFrame;
        return _done.Task;
    }

    private void OnFrame(object? s, EventArgs e)
    {
        double t = _clock.Elapsed.TotalSeconds;
        int total = (int)Math.Round(_seconds * _fps);
        int due = Math.Min(total - 1, (int)Math.Floor(t * _fps));
        if (_next <= due)
        {
            var sw = Stopwatch.StartNew();
            var img = Capture();
            _renderMs += sw.Elapsed.TotalMilliseconds;
            if (due > _next) _late += due - _next;
            for (; _next <= due; _next++)
            {
                var f = img ?? _last;
                if (f != null) _queue.Add((_next, f));
                _side?.WriteLine($"{_next},{t:0.000},{_extra?.Invoke(t) ?? ""}");
            }
            if (img != null) _last = img;
        }
        if (_next >= total) Finish();
    }

    private BitmapSource? Capture()
    {
        double w = _target.ActualWidth, h = _target.ActualHeight;
        if (w < 2 || h < 2) return null;
        var rtb = new RenderTargetBitmap((int)Math.Ceiling(w * _scale), (int)Math.Ceiling(h * _scale), 96 * _scale, 96 * _scale, PixelFormats.Pbgra32);
        rtb.Render(_target);
        rtb.Freeze();
        return rtb;
    }

    private void Write()
    {
        foreach (var (i, f) in _queue.GetConsumingEnumerable())
        {
            try
            {
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(f));
                using var fs = File.Create(Path.Combine(_dir, $"f{i:D5}.png"));
                enc.Save(fs);
            }
            catch (Exception ex) { Logger.Error("Recorder frame failed", ex); }
        }
    }

    private async void Finish()
    {
        CompositionTarget.Rendering -= OnFrame;
        _side?.Dispose(); _side = null;
        _queue.CompleteAdding();
        await Task.WhenAll(_workers);
        Logger.Info($"Recorder: {_next} frames in {_dir} (render {_renderMs / Math.Max(1, _next):0.0} ms per frame, {_late} repeated)");
        _done?.TrySetResult(_next);
    }
}

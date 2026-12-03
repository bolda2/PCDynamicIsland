using System;
using NAudio.Wave;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>
/// Real music bars: while music plays and the visualizer is on screen, listens to what the speakers play (Windows loopback) and splits it
/// into bass / mids / treble with <see cref="SpectrumAnalyzer"/>. The sound only passes through memory for the analysis: nothing is
/// recorded, saved or sent. Stops as soon as the bars are not needed.
/// </summary>
public sealed class SpectrumModule : IIslandModule
{
    public string Name => "Music bars (spectrum)";
    private IslandContext _ctx = null!;
    private WasapiLoopbackCapture? _cap;
    private readonly SpectrumAnalyzer _an = new();
    private readonly object _gate = new();
    private bool _want;
    private int _channels = 2;
    private bool _float = true;
    private DateTime _failedUtc = DateTime.MinValue, _lastData = DateTime.MinValue;

    public void Start(IslandContext ctx)
    {
        _ctx = ctx;
        ctx.Bus.Subscribe<DeviceChanged>(d => { if (d.Kind == "default") Restart(); });
        ctx.Settings.Changed += () => { if (!_ctx.Settings.SpectrumVisualizer) SetActive(false); };
    }

    /// <summary>Bands 0..1 (bass first), or null while not listening.</summary>
    public float[]? Bands(int n)
    {
        if (_cap == null) return null;
        // the speakers went quiet (Windows sends no packets in silence): no stale bars
        if ((DateTime.UtcNow - _lastData).TotalMilliseconds > 350) return new float[n];
        return _an.Bands(n);
    }

    public void SetActive(bool on)
    {
        lock (_gate)
        {
            _want = on;
            if (on && _cap == null && _ctx.Settings.SpectrumVisualizer && (DateTime.UtcNow - _failedUtc).TotalSeconds > 30) Open();
            else if (!on) Close();
        }
    }

    private void Restart() { lock (_gate) { if (_cap == null) return; Close(); if (_want) Open(); } }

    private void Open()
    {
        try
        {
            var cap = new WasapiLoopbackCapture();
            var f = cap.WaveFormat;
            _channels = Math.Max(1, f.Channels);
            _float = f.Encoding == WaveFormatEncoding.IeeeFloat || (f.Encoding == WaveFormatEncoding.Extensible && f.BitsPerSample == 32);
            if (!_float && f.BitsPerSample != 16) { cap.Dispose(); Logger.Info($"Spectrum: unsupported format {f}"); _failedUtc = DateTime.UtcNow; return; }
            _an.SampleRate = f.SampleRate;
            _an.Clear();
            cap.DataAvailable += OnData;
            cap.RecordingStopped += (_, e) =>
            {
                if (e.Exception == null) return;
                Logger.Info("Spectrum capture stopped: " + e.Exception.GetType().Name);
                lock (_gate) { if (ReferenceEquals(_cap, cap)) { _cap = null; _failedUtc = DateTime.UtcNow; } }
                try { cap.Dispose(); } catch { }
            };
            cap.StartRecording();
            _cap = cap;
        }
        catch (Exception ex) { Logger.Info("Spectrum capture unavailable: " + ex.GetType().Name); _cap = null; _failedUtc = DateTime.UtcNow; }
    }

    private void Close()
    {
        var cap = _cap; _cap = null;
        if (cap == null) return;
        try { cap.DataAvailable -= OnData; cap.StopRecording(); } catch { }
        try { cap.Dispose(); } catch { }
        _an.Clear();
    }

    private void OnData(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded <= 0) return;
        _lastData = DateTime.UtcNow;
        try
        {
            int ch = _channels;
            if (_float)
            {
                int frames = e.BytesRecorded / 4 / ch;
                Span<float> mono = frames <= 4096 ? stackalloc float[frames] : new float[frames];
                for (int i = 0; i < frames; i++)
                {
                    float sum = 0;
                    for (int c = 0; c < ch; c++) sum += BitConverter.ToSingle(e.Buffer, (i * ch + c) * 4);
                    mono[i] = sum / ch;
                }
                _an.Push(mono);
            }
            else
            {
                int frames = e.BytesRecorded / 2 / ch;
                Span<float> mono = frames <= 4096 ? stackalloc float[frames] : new float[frames];
                for (int i = 0; i < frames; i++)
                {
                    float sum = 0;
                    for (int c = 0; c < ch; c++) sum += BitConverter.ToInt16(e.Buffer, (i * ch + c) * 2) / 32768f;
                    mono[i] = sum / ch;
                }
                _an.Push(mono);
            }
        }
        catch { /* a malformed buffer is skipped */ }
    }

    public void Dispose() { lock (_gate) Close(); }
}

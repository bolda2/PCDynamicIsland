using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>A way to reach RGB lights: OpenRGB (almost any brand: motherboard, RAM, GPU, keyboards, mice, strips) or Logitech G HUB.</summary>
public interface ILightBackend : IDisposable
{
    string Name { get; }
    bool Ready { get; }
    IReadOnlyList<string> Devices { get; }
    /// <summary>Tries to connect (cheap when the program isn't running). Called from the lighting thread only.</summary>
    bool Connect();
    /// <summary>The island takes the lights (remembering how they were).</summary>
    void Begin();
    void Show(LightShow show, double now);
    /// <summary>The lights go back to how they were.</summary>
    void End();
}

/// <summary>
/// RGB lighting: the island's moments light up your keyboard, mouse and PC. A goal sweeps your team's colours, a notification
/// flashes its app's colour, a ping spike blinks red, heat breathes orange, a finished download sweeps green, and music breathes
/// with the bass in the album's colour. Talks to OpenRGB's SDK server (localhost:6742) and to Logitech G HUB; when the moment
/// ends your own lighting comes back. Windows' own Dynamic Lighting is not used: it only lets a background app drive the lights
/// when the app is installed as a signed package. Everything runs on its own thread.
/// </summary>
public sealed class LightingModule : IIslandModule
{
    public string Name => "RGB lighting";
    private IslandContext _ctx = null!;
    private readonly LightShow _show = new();
    private readonly List<ILightBackend> _backends = new();
    private Thread? _thread;
    private volatile bool _stop;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private DateTime _nextConnect = DateTime.MinValue;
    private bool _lit;
    private readonly AutoResetEvent _wake = new(false);

    /// <summary>Music now: playing (and allowed to light), the album colour (ARGB) and the bass 0..1 (or null when not measured).</summary>
    public Func<(bool Playing, uint Argb, float? Bass)>? Music { get; set; }

    public double Now => _clock.Elapsed.TotalSeconds;
    public LightShow Show => _show;

    public void Start(IslandContext ctx)
    {
        _ctx = ctx;
        _backends.Add(new OpenRgbBackend(() => _ctx.Settings.OpenRgbPort));
        _backends.Add(new GHubLightBackend());
        _thread = new Thread(Loop) { IsBackground = true, Name = "RGB lighting", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    /// <summary>Plays a moment on the lights (ignored when RGB lighting is off).</summary>
    public void Trigger(LightCue cue, params Rgb[] colors) => Trigger(cue, 0, colors);

    /// <param name="value">Penalty: 1 scored, 0 missed. Full time: 1 won, 0 draw, -1 lost. Level: 0..1.</param>
    public void Trigger(LightCue cue, double value, params Rgb[] colors)
    {
        if (!_ctx.Settings.RgbLighting) return;
        if (_show.Trigger(cue, Now, value, colors)) _wake.Set();
    }

    /// <summary>Connected devices, for Settings ("OpenRGB: MSI B450 · G.Skill RAM").</summary>
    public string Status
    {
        get
        {
            var parts = _backends.Where(b => b.Ready).Select(b => b.Devices.Count > 0 ? $"{b.Name}: {string.Join(" · ", b.Devices)}" : $"{b.Name}: connected (lights the Logitech devices that have RGB)").ToList();
            return parts.Count > 0 ? string.Join("\n", parts) : "No RGB program found. Install OpenRGB (free) and turn on its SDK server, or open Logitech G HUB.";
        }
    }

    /// <summary>Connect again now (Settings: Test the lights).</summary>
    public void Reconnect() { _nextConnect = DateTime.MinValue; _wake.Set(); }

    private void Loop()
    {
        double last = Now;
        while (!_stop)
        {
            try
            {
                var s = _ctx.Settings;
                if (!s.RgbLighting)
                {
                    if (_lit) Release();
                    _wake.WaitOne(1000);
                    continue;
                }
                if (DateTime.UtcNow >= _nextConnect)
                {
                    _nextConnect = DateTime.UtcNow.AddSeconds(20);
                    foreach (var b in _backends)
                        if (!b.Ready)
                        {
                            try { if (b.Connect()) Logger.Info($"RGB: {b.Name} connected ({(b.Devices.Count > 0 ? string.Join(", ", b.Devices) : "no device list")})"); }
                            catch (Exception ex) { Logger.Info($"RGB: {b.Name} not available ({ex.GetType().Name})"); }
                        }
                }
                double now = Now, dt = Math.Clamp(now - last, 0, 0.2); last = now;
                // music: the album colour breathes with the bass
                var m = s.RgbMusic ? Music?.Invoke() : null;
                if (m is { Playing: true } mm) _show.SetMusic(true, Rgb.FromArgb(mm.Argb), mm.Bass ?? 0.45 + 0.35 * Math.Sin(now * Math.PI));
                else _show.SetMusic(false, Rgb.Black, 0);
                _show.Step(dt);
                bool active = _show.Active(now) && _backends.Any(b => b.Ready);
                if (active)
                {
                    if (!_lit) { foreach (var b in _backends.Where(b => b.Ready)) Safe(b, b.Begin); _lit = true; }
                    foreach (var b in _backends.Where(b => b.Ready)) Safe(b, () => b.Show(_show, now));
                    _wake.WaitOne(33);
                }
                else
                {
                    if (_lit) Release();
                    _wake.WaitOne(250);
                }
            }
            catch (Exception ex) { Logger.Error("RGB lighting loop", ex); Thread.Sleep(1000); }
        }
    }

    private void Release()
    {
        foreach (var b in _backends.Where(b => b.Ready)) Safe(b, b.End);
        _lit = false;
    }

    private static void Safe(ILightBackend b, Action a)
    {
        try { a(); }
        catch (Exception ex)
        {
            Logger.Info($"RGB: {b.Name} dropped ({ex.GetType().Name}: {ex.Message})");
            try { b.Dispose(); } catch { }
        }
    }

    public void Dispose()
    {
        _stop = true; _wake.Set();
        try { _thread?.Join(1500); } catch { }
        if (_lit) Release();
        foreach (var b in _backends) { try { b.Dispose(); } catch { } }
    }
}

/// <summary>OpenRGB's SDK server: every device it found (it needs to run, with "Start Server" on; it can run as administrator itself).</summary>
public sealed class OpenRgbBackend : ILightBackend
{
    private readonly Func<int> _port;
    private TcpClient? _tcp;
    private NetworkStream? _net;
    private uint _version;
    private List<OpenRgbController> _devices = new();
    private readonly Dictionary<int, (int Mode, byte[] Raw, uint ColorMode, uint[] Colors)> _saved = new();
    private readonly Dictionary<int, uint[]> _lastSent = new();
    private readonly Dictionary<int, double> _lastStatic = new();
    private bool _rescan;
    private readonly bool _needProcess;

    /// <param name="needProcess">Only try the port when OpenRGB.exe runs (off in tests with a stand-in server).</param>
    public OpenRgbBackend(Func<int> port, bool needProcess = true) { _port = port; _needProcess = needProcess; }
    public string Name => "OpenRGB";
    public bool Ready => _tcp?.Connected == true && _devices.Count > 0;
    public IReadOnlyList<string> Devices => _devices.Select(d => d.Name).ToList();

    public bool Connect()
    {
        Dispose();
        if (_needProcess && !Process.GetProcessesByName("OpenRGB").Any()) return false;     // nothing to talk to: don't even try the port
        var tcp = new TcpClient { NoDelay = true, ReceiveTimeout = 1500, SendTimeout = 1500 };
        try { if (!tcp.ConnectAsync("127.0.0.1", _port()).Wait(400)) { tcp.Dispose(); return false; } }
        catch (AggregateException) { tcp.Dispose(); return false; }        // refused: OpenRGB runs without its SDK server
        _tcp = tcp; _net = tcp.GetStream();
        // version: ours is 3; a very old server never answers (then it's 0)
        Send(0, OpenRgb.RequestProtocolVersion, OpenRgb.UInt(OpenRgb.ClientProtocol));
        _version = Read(OpenRgb.RequestProtocolVersion, 600) is { Length: >= 4 } v ? Math.Min(OpenRgb.ClientProtocol, BitConverter.ToUInt32(v)) : 0;
        Send(0, OpenRgb.SetClientName, OpenRgb.Name("PC Dynamic Island"));
        Scan();
        return Ready;
    }

    private void Scan()
    {
        Send(0, OpenRgb.RequestControllerCount);
        var c = Read(OpenRgb.RequestControllerCount, 1500) ?? throw new IOException("no controller count");
        int count = (int)Math.Min(64, BitConverter.ToUInt32(c));
        var list = new List<OpenRgbController>();
        for (int i = 0; i < count; i++)
        {
            Send((uint)i, OpenRgb.RequestControllerData, _version >= 1 ? OpenRgb.UInt(_version) : null);
            var d = Read(OpenRgb.RequestControllerData, 2500) ?? throw new IOException("no controller data");
            var ctl = OpenRgb.ParseController(i, d, _version);
            if (ctl.LedCount > 0 && (ctl.DirectMode >= 0 || ctl.StaticMode >= 0)) list.Add(ctl);
            else Logger.Info($"RGB: OpenRGB device '{ctl.Name}' can't be set live (no Direct / Static mode) - skipped");
        }
        _devices = list;
        _rescan = false;
    }

    public void Begin()
    {
        if (_rescan) Scan();
        _saved.Clear(); _lastSent.Clear(); _lastStatic.Clear();
        var fresh = new List<OpenRgbController>();
        foreach (var d in _devices)
        {
            // re-read the device so we give back exactly what it shows now (you may have changed it in OpenRGB)
            Send((uint)d.Index, OpenRgb.RequestControllerData, _version >= 1 ? OpenRgb.UInt(_version) : null);
            var now = Read(OpenRgb.RequestControllerData, 2500) is { } data ? OpenRgb.ParseController(d.Index, data, _version) : d;
            fresh.Add(now);
            if (now.ActiveMode >= 0 && now.ActiveMode < now.Modes.Count)
            {
                var m = now.Modes[now.ActiveMode];
                _saved[d.Index] = (now.ActiveMode, m.Raw, m.ColorMode, now.Colors);
            }
            int direct = now.DirectMode;
            if (direct >= 0) Send((uint)d.Index, OpenRgb.UpdateMode, OpenRgb.Mode(direct, now.Modes[direct].Raw));
        }
        _devices = fresh;
    }

    public void Show(LightShow show, double now)
    {
        foreach (var d in _devices)
        {
            int direct = d.DirectMode;
            if (direct >= 0)
            {
                var frame = d.Places.Count == d.LedCount ? show.Frame(now, d.Places) : show.Frame(now, d.LedCount);
                if (frame == null) continue;
                var cols = frame.Select(OpenRgb.Color).ToArray();
                if (_lastSent.TryGetValue(d.Index, out var prev) && prev.AsSpan().SequenceEqual(cols)) continue;
                _lastSent[d.Index] = cols;
                Send((uint)d.Index, OpenRgb.UpdateLeds, OpenRgb.Leds(cols));
            }
            else
            {
                // one colour through the Static mode, at most 10 times a second (these write to the device's memory)
                int st = d.StaticMode;
                if (st < 0 || (_lastStatic.TryGetValue(d.Index, out var t) && now - t < 0.1)) continue;
                var c = show.At(now, 0.5);
                if (c == null) continue;
                _lastStatic[d.Index] = now;
                Send((uint)d.Index, OpenRgb.UpdateMode, OpenRgb.Mode(st, OpenRgb.Recolor(d.Modes[st], c.Value)));
            }
        }
    }

    public void End()
    {
        foreach (var d in _devices)
        {
            if (!_saved.TryGetValue(d.Index, out var s)) continue;
            Send((uint)d.Index, OpenRgb.UpdateMode, OpenRgb.Mode(s.Mode, s.Raw));
            if (s.ColorMode == OpenRgb.ModeColorsPerLed && s.Colors.Length > 0) Send((uint)d.Index, OpenRgb.UpdateLeds, OpenRgb.Leds(s.Colors));
        }
        _saved.Clear(); _lastSent.Clear();
    }

    private void Send(uint device, uint id, byte[]? data = null)
    {
        var net = _net ?? throw new IOException("not connected");
        var p = OpenRgb.Packet(device, id, data);
        net.Write(p, 0, p.Length);
    }

    /// <summary>Reads packets until the one we asked for (a device-list change on the way marks a rescan).</summary>
    private byte[]? Read(uint wanted, int timeoutMs)
    {
        var net = _net ?? throw new IOException("not connected");
        var sw = Stopwatch.StartNew();
        net.ReadTimeout = timeoutMs;
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            var head = new byte[16];
            try { ReadExactly(net, head); }
            catch (IOException) when (wanted == OpenRgb.RequestProtocolVersion) { return null; }   // old server: no answer
            var h = OpenRgb.Header(head) ?? throw new IOException("bad packet from OpenRGB");
            if (h.Size > 8_000_000) throw new IOException("packet too big");
            var body = new byte[h.Size];
            ReadExactly(net, body);
            if (h.Id == wanted) return body;
            if (h.Id == OpenRgb.DeviceListUpdated) _rescan = true;
        }
        return null;
    }

    private static void ReadExactly(NetworkStream s, byte[] b)
    {
        int got = 0;
        while (got < b.Length)
        {
            int n = s.Read(b, got, b.Length - got);
            if (n <= 0) throw new IOException("OpenRGB closed the connection");
            got += n;
        }
    }

    public void Dispose()
    {
        try { _net?.Dispose(); } catch { }
        try { _tcp?.Dispose(); } catch { }
        _net = null; _tcp = null; _devices = new();
    }
}

/// <summary>Logitech G HUB's lighting SDK (the copy G HUB installs and registers; nothing is bundled). Lights every Logitech device
/// with RGB in one colour. G HUB's "Allow games and applications to control my lighting" must be on.</summary>
internal sealed class GHubLightBackend : ILightBackend
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)]
    private delegate bool InitWithNameFn([MarshalAs(UnmanagedType.LPStr)] string name);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)]
    private delegate bool IntFn(int v);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)]
    private delegate bool VoidBoolFn();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)]
    private delegate bool RgbFn(int r, int g, int b);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void VoidFn();

    private const string Clsid = @"CLSID\{a6519e67-7632-4375-afdf-caa889744403}\ServerBinary";
    private IntPtr _lib;
    private InitWithNameFn? _init; private IntFn? _target; private VoidBoolFn? _save, _restore; private RgbFn? _set; private VoidFn? _shutdown;
    private bool _ready;
    private (int, int, int) _last = (-1, -1, -1);

    public string Name => "Logitech G HUB";
    public bool Ready => _ready;
    public IReadOnlyList<string> Devices => Array.Empty<string>();

    /// <summary>Where G HUB registered its lighting SDK (null when G HUB isn't installed).</summary>
    public static string? SdkPath()
    {
        try
        {
            using var k = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(Clsid);
            return k?.GetValue(null) is string p && File.Exists(p) ? p : null;
        }
        catch { return null; }
    }

    public bool Connect()
    {
        if (_ready) return true;
        if (!Process.GetProcessesByName("lghub_agent").Any() && !Process.GetProcessesByName("lghub").Any()) return false;
        var path = SdkPath();
        if (path == null) return false;
        if (_lib == IntPtr.Zero)
        {
            _lib = NativeLibrary.Load(path);
            T Fn<T>(string n) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(_lib, n));
            _init = Fn<InitWithNameFn>("LogiLedInitWithName"); _target = Fn<IntFn>("LogiLedSetTargetDevice");
            _save = Fn<VoidBoolFn>("LogiLedSaveCurrentLighting"); _restore = Fn<VoidBoolFn>("LogiLedRestoreLighting");
            _set = Fn<RgbFn>("LogiLedSetLighting"); _shutdown = Fn<VoidFn>("LogiLedShutdown");
        }
        _ready = _init!("PC Dynamic Island");
        if (_ready) _target!(0x7);      // every kind of Logitech light: single colour, RGB, per key
        return _ready;
    }

    public void Begin() { _save?.Invoke(); _last = (-1, -1, -1); }

    public void Show(LightShow show, double now)
    {
        var c = show.At(now, 0.5);
        if (c == null) return;
        var p = LedPercent.Of(c.Value);
        if (p == _last) return;
        _last = p;
        _set?.Invoke(p.R, p.G, p.B);
    }

    public void End() { _restore?.Invoke(); _last = (-1, -1, -1); }

    public void Dispose()
    {
        if (_ready) { try { _shutdown?.Invoke(); } catch { } }
        _ready = false;
        // the library stays loaded: unloading G HUB's SDK while its threads may still run is not safe
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using PCDynamicIsland.Core;

namespace PCDynamicIsland.Modules;

/// <summary>
/// Frames per second of the game in front, the way PresentMon measures it: a small real-time Windows event trace (ETW) of DirectX's own
/// "present" events (DXGI for DirectX 10/11/12, D3D9 for older games), counted per process. No driver, no injection, no overlay hook:
/// nothing touches the game. Starting a trace needs administrator rights or the "Performance Log Users" group; without either it
/// reports <see cref="Error"/> and the bar leaves FPS out. Runs only while the in-game bar is on screen. Vulkan and OpenGL games are not
/// counted. x64 struct layouts.
/// </summary>
public sealed class FpsMeter : IDisposable
{
    private const string SessionName = "PCDynamicIsland-FPS";
    private static readonly Guid Dxgi = new("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");
    private static readonly Guid D3D9 = new("783ACA0A-790E-4D7F-8451-AA850511C6B9");
    private const ushort DxgiPresent = 42, DxgiPresentMpo = 55, D3D9Present = 1;

    private readonly object _gate = new();
    private readonly Dictionary<int, List<long>> _stamps = new();
    private readonly EventRecordCallback _callback;
    private ulong _session, _trace = InvalidHandle;
    private IntPtr _props, _logfile, _name;
    private Thread? _thread;
    private static readonly ulong InvalidHandle = ulong.MaxValue;

    public bool Running { get; private set; }
    private long _events;
    /// <summary>Events received since start (diagnostics).</summary>
    public long Events => System.Threading.Interlocked.Read(ref _events);
    public int Tracked { get { lock (_gate) return _stamps.Count; } }
    /// <summary>Why it isn't counting ("" when fine).</summary>
    public string Error { get; private set; } = "";

    public FpsMeter() { _callback = OnEvent; }

    public bool Start()
    {
        lock (_gate)
        {
            if (Running) return true;
            try
            {
                StopNamed();   // a session left over from a crash
                _props = Props();
                uint r = StartTraceW(out _session, SessionName, _props);
                if (r != 0) { Error = r == 5 ? "FPS needs administrator rights or the Performance Log Users group" : $"FPS trace failed ({r})"; Free(); return false; }
                Enable(Dxgi, new[] { DxgiPresent, DxgiPresentMpo });
                Enable(D3D9, new[] { D3D9Present });

                _name = Marshal.StringToHGlobalUni(SessionName);
                _logfile = Marshal.AllocHGlobal(LogfileSize);
                Zero(_logfile, LogfileSize);
                Marshal.WriteIntPtr(_logfile, 8, _name);                                              // LoggerName
                Marshal.WriteInt32(_logfile, 28, unchecked((int)(0x100 | 0x10000000)));              // REAL_TIME | EVENT_RECORD
                Marshal.WriteIntPtr(_logfile, 424, Marshal.GetFunctionPointerForDelegate(_callback)); // EventRecordCallback
                _trace = OpenTraceW(_logfile);
                if (_trace == InvalidHandle) { Error = $"FPS trace could not be opened ({Marshal.GetLastWin32Error()})"; StopSession(); Free(); return false; }

                ulong h = _trace;
                _thread = new Thread(() => { try { ProcessTrace(new[] { h }, 1, IntPtr.Zero, IntPtr.Zero); } catch (Exception ex) { Logger.Error("FPS trace stopped", ex); } })
                { IsBackground = true, Name = "FPS trace", Priority = ThreadPriority.BelowNormal };
                _thread.Start();
                Running = true; Error = "";
                Logger.Info("FPS meter on");
                return true;
            }
            catch (Exception ex) { Error = "FPS trace failed"; Logger.Error("FPS meter start failed", ex); StopSession(); Free(); return false; }
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (!Running) return;
            Running = false;
            StopSession();
            if (_trace != InvalidHandle) { CloseTrace(_trace); _trace = InvalidHandle; }
            _stamps.Clear();
        }
        _thread?.Join(1500);
        _thread = null;
        lock (_gate) Free();
        Logger.Info("FPS meter off");
    }

    /// <summary>Frames per second of the game: the process in front when it draws, else the busiest one; null when nothing draws.</summary>
    public int? Fps(int foregroundPid)
    {
        long now = DateTime.UtcNow.ToFileTimeUtc(), freq = TimeSpan.TicksPerSecond;
        var byPid = new Dictionary<int, int>();
        lock (_gate)
        {
            if (!Running) return null;
            var dead = new List<int>();
            foreach (var (pid, list) in _stamps)
            {
                if (GameBarLogic.FpsFrom(list, now, freq) is int f) byPid[pid] = f; else dead.Add(pid);
            }
            foreach (var d in dead) _stamps.Remove(d);
        }
        return GameBarLogic.PickProcess(byPid, foregroundPid) is int p ? byPid[p] : null;
    }

    // ------------------------------------------------------------------ events (trace thread)
    private static readonly long DxgiA = BitConverter.ToInt64(Dxgi.ToByteArray(), 0), DxgiB = BitConverter.ToInt64(Dxgi.ToByteArray(), 8);
    private static readonly long D9A = BitConverter.ToInt64(D3D9.ToByteArray(), 0), D9B = BitConverter.ToInt64(D3D9.ToByteArray(), 8);

    private void OnEvent(IntPtr rec)
    {
        try
        {
            // EVENT_HEADER: ProcessId @12, TimeStamp @16 (converted to FILETIME by ETW), ProviderId @24, EventDescriptor.Id @40
            System.Threading.Interlocked.Increment(ref _events);
            ushort id = unchecked((ushort)Marshal.ReadInt16(rec, 40));
            long g0 = Marshal.ReadInt64(rec, 24), g1 = Marshal.ReadInt64(rec, 32);
            bool present = (g0 == DxgiA && g1 == DxgiB && id is DxgiPresent or DxgiPresentMpo) || (g0 == D9A && g1 == D9B && id == D3D9Present);
            if (!present) return;
            int pid = Marshal.ReadInt32(rec, 12);
            long ts = Marshal.ReadInt64(rec, 16);
            lock (_gate)
            {
                if (!_stamps.TryGetValue(pid, out var l)) _stamps[pid] = l = new List<long>(512);
                l.Add(ts);
                if (l.Count > 256)
                {
                    // keep the last two seconds
                    long keepFrom = ts - 2 * TimeSpan.TicksPerSecond;
                    int cut = 0;
                    while (cut < l.Count && l[cut] < keepFrom) cut++;
                    if (cut > 0) l.RemoveRange(0, cut);
                }
            }
        }
        catch { }
    }

    // ------------------------------------------------------------------ setup helpers
    private void Enable(Guid provider, ushort[] ids)
    {
        // only the present events (an event-id filter keeps the trace tiny); older Windows without filters get all and we filter
        int filterSize = 4 + 2 * ids.Length;
        IntPtr filter = Marshal.AllocHGlobal(filterSize), desc = Marshal.AllocHGlobal(16), parms = Marshal.AllocHGlobal(48);
        try
        {
            Zero(filter, filterSize); Zero(desc, 16); Zero(parms, 48);
            Marshal.WriteByte(filter, 0, 1);                                   // FilterIn
            Marshal.WriteInt16(filter, 2, (short)ids.Length);
            for (int i = 0; i < ids.Length; i++) Marshal.WriteInt16(filter, 4 + 2 * i, (short)ids[i]);
            Marshal.WriteInt64(desc, 0, filter.ToInt64());
            Marshal.WriteInt32(desc, 8, filterSize);
            Marshal.WriteInt32(desc, 12, unchecked((int)0x80000200));        // EVENT_FILTER_TYPE_EVENT_ID
            Marshal.WriteInt32(parms, 0, 2);                                   // ENABLE_TRACE_PARAMETERS_VERSION_2
            Marshal.WriteIntPtr(parms, 32, desc);
            Marshal.WriteInt32(parms, 40, 1);
            uint r = EnableTraceEx2(_session, provider, 1, 4, 0, 0, 0, parms);
            if (r != 0) r = EnableTraceEx2(_session, provider, 1, 4, 0, 0, 0, IntPtr.Zero);
            if (r != 0) Logger.Info($"FPS: provider {provider} not enabled ({r})");
        }
        finally { Marshal.FreeHGlobal(filter); Marshal.FreeHGlobal(desc); Marshal.FreeHGlobal(parms); }
    }

    private const int PropsSize = 120 + 1024 * 2, LogfileSize = 448;

    /// <summary>EVENT_TRACE_PROPERTIES for a small real-time session (1 s flush), the session name after it.</summary>
    private static IntPtr Props()
    {
        IntPtr p = Marshal.AllocHGlobal(PropsSize);
        Zero(p, PropsSize);
        Marshal.WriteInt32(p, 0, PropsSize);              // Wnode.BufferSize
        Marshal.WriteInt32(p, 40, 1);                     // Wnode.ClientContext = QPC
        Marshal.WriteInt32(p, 44, 0x00020000);            // WNODE_FLAG_TRACED_GUID
        Marshal.WriteInt32(p, 48, 16);                    // BufferSize (KB)
        Marshal.WriteInt32(p, 52, 2);                     // MinimumBuffers
        Marshal.WriteInt32(p, 56, 8);                     // MaximumBuffers
        Marshal.WriteInt32(p, 64, 0x100);                 // EVENT_TRACE_REAL_TIME_MODE
        Marshal.WriteInt32(p, 68, 1);                     // FlushTimer (s)
        Marshal.WriteInt32(p, 116, 120);                  // LoggerNameOffset
        return p;
    }

    private static void StopNamed()
    {
        IntPtr p = Props();
        try { ControlTraceW(0, SessionName, p, 1); } finally { Marshal.FreeHGlobal(p); }
    }

    private void StopSession()
    {
        if (_session == 0) return;
        IntPtr p = Props();
        try { ControlTraceW(_session, null, p, 1); } finally { Marshal.FreeHGlobal(p); }
        _session = 0;
    }

    private void Free()
    {
        if (_props != IntPtr.Zero) { Marshal.FreeHGlobal(_props); _props = IntPtr.Zero; }
        if (_logfile != IntPtr.Zero) { Marshal.FreeHGlobal(_logfile); _logfile = IntPtr.Zero; }
        if (_name != IntPtr.Zero) { Marshal.FreeHGlobal(_name); _name = IntPtr.Zero; }
    }

    private static void Zero(IntPtr p, int n) { for (int i = 0; i < n; i += 8) Marshal.WriteInt64(p, i, 0); }

    public void Dispose() => Stop();

    // ------------------------------------------------------------------ advapi32
    private delegate void EventRecordCallback(IntPtr record);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern uint StartTraceW(out ulong handle, string name, IntPtr props);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern uint ControlTraceW(ulong handle, string? name, IntPtr props, uint code);
    [DllImport("advapi32.dll")] private static extern uint EnableTraceEx2(ulong handle, in Guid provider, uint control, byte level, ulong any, ulong all, uint timeout, IntPtr parms);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern ulong OpenTraceW(IntPtr logfile);
    [DllImport("advapi32.dll")] private static extern uint ProcessTrace(ulong[] handles, uint count, IntPtr start, IntPtr end);
    [DllImport("advapi32.dll")] private static extern uint CloseTrace(ulong handle);
}

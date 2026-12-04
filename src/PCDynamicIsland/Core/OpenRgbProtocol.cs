using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace PCDynamicIsland.Core;

/// <summary>One mode of an OpenRGB device, with its bytes as the server sent them (sent back unchanged to restore it).</summary>
public sealed record OpenRgbMode(string Name, int Value, uint Flags, uint ColorsMin, uint ColorsMax, uint ColorMode, byte[] Raw, int ColorsOffset);

/// <summary>An OpenRGB device: its modes, the active one, its LED count and the LED colours it had.</summary>
public sealed record OpenRgbController(int Index, string Name, int Type, int ActiveMode, IReadOnlyList<OpenRgbMode> Modes, int LedCount, uint[] Colors)
{
    /// <summary>Where each LED sits, x and y 0..1: from the zone's key grid on keyboards, a line through the middle otherwise.</summary>
    public IReadOnlyList<(double X, double Y)> Places { get; init; } = Array.Empty<(double, double)>();

    /// <summary>The mode where every LED is set live ("Direct"), or -1.</summary>
    public int DirectMode
    {
        get
        {
            for (int i = 0; i < Modes.Count; i++) if (Modes[i].Name.Equals("Direct", StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }
    }

    /// <summary>A single-colour mode ("Static") the island can recolour when there is no Direct mode, or -1.</summary>
    public int StaticMode
    {
        get
        {
            for (int i = 0; i < Modes.Count; i++)
                if (Modes[i].Name.Equals("Static", StringComparison.OrdinalIgnoreCase) && Modes[i].ColorMode == OpenRgb.ModeColorsModeSpecific && Modes[i].ColorsMax >= 1) return i;
            return -1;
        }
    }
}

/// <summary>
/// OpenRGB's network SDK (localhost:6742): a 16-byte header ("ORGB", device index, packet id, payload size, little-endian) and
/// binary payloads. The island speaks protocol 3 at most (enough to read devices and modes and set colours). Pure encode / decode.
/// </summary>
public static class OpenRgb
{
    public const int DefaultPort = 6742;
    public const uint ClientProtocol = 3;
    public const uint RequestControllerCount = 0, RequestControllerData = 1, RequestProtocolVersion = 40, SetClientName = 50,
        DeviceListUpdated = 100, UpdateLeds = 1050, SetCustomMode = 1100, UpdateMode = 1101;
    public const uint ModeColorsNone = 0, ModeColorsPerLed = 1, ModeColorsModeSpecific = 2, ModeColorsRandom = 3;

    public static byte[] Packet(uint device, uint id, byte[]? data = null)
    {
        data ??= Array.Empty<byte>();
        var b = new byte[16 + data.Length];
        b[0] = (byte)'O'; b[1] = (byte)'R'; b[2] = (byte)'G'; b[3] = (byte)'B';
        BitConverter.TryWriteBytes(b.AsSpan(4), device);
        BitConverter.TryWriteBytes(b.AsSpan(8), id);
        BitConverter.TryWriteBytes(b.AsSpan(12), (uint)data.Length);
        data.CopyTo(b, 16);
        return b;
    }

    /// <summary>Reads a header: (device, packet id, payload size), or null if the magic is wrong.</summary>
    public static (uint Device, uint Id, uint Size)? Header(ReadOnlySpan<byte> h)
    {
        if (h.Length < 16 || h[0] != 'O' || h[1] != 'R' || h[2] != 'G' || h[3] != 'B') return null;
        return (BitConverter.ToUInt32(h[4..]), BitConverter.ToUInt32(h[8..]), BitConverter.ToUInt32(h[12..]));
    }

    public static byte[] UInt(uint v) => BitConverter.GetBytes(v);

    public static byte[] Name(string name)
    {
        var s = Encoding.ASCII.GetBytes(name);
        var b = new byte[s.Length + 1];
        s.CopyTo(b, 0);
        return b;
    }

    /// <summary>An RGBColor: red, green, blue, padding.</summary>
    public static uint Color(Rgb c) => (uint)(c.R | (c.G << 8) | (c.B << 16));
    public static Rgb ToRgb(uint c) => new((byte)c, (byte)(c >> 8), (byte)(c >> 16));

    /// <summary>UPDATELEDS payload: data size (counting itself), the number of colours, the colours.</summary>
    public static byte[] Leds(IReadOnlyList<uint> colors)
    {
        int size = 4 + 2 + 4 * colors.Count;
        var b = new byte[size];
        BitConverter.TryWriteBytes(b.AsSpan(0), (uint)size);
        BitConverter.TryWriteBytes(b.AsSpan(4), (ushort)colors.Count);
        for (int i = 0; i < colors.Count; i++) BitConverter.TryWriteBytes(b.AsSpan(6 + 4 * i), colors[i]);
        return b;
    }

    /// <summary>UPDATEMODE payload: data size (counting itself), the mode's index, then the mode's bytes.</summary>
    public static byte[] Mode(int index, byte[] raw)
    {
        var b = new byte[8 + raw.Length];
        BitConverter.TryWriteBytes(b.AsSpan(0), (uint)b.Length);
        BitConverter.TryWriteBytes(b.AsSpan(4), index);
        raw.CopyTo(b, 8);
        return b;
    }

    /// <summary>The mode's bytes with its colour list replaced by one colour (repeated up to the mode's minimum).</summary>
    public static byte[] Recolor(OpenRgbMode m, Rgb c)
    {
        int n = (int)Math.Clamp(Math.Max(1, m.ColorsMin), 1, Math.Max(1, m.ColorsMax));
        var b = new byte[m.ColorsOffset + 2 + 4 * n];
        Array.Copy(m.Raw, b, m.ColorsOffset);
        BitConverter.TryWriteBytes(b.AsSpan(m.ColorsOffset), (ushort)n);
        for (int i = 0; i < n; i++) BitConverter.TryWriteBytes(b.AsSpan(m.ColorsOffset + 2 + 4 * i), Color(c));
        return b;
    }

    /// <summary>Parses REQUEST_CONTROLLER_DATA's payload (starting with its data size) for the agreed protocol version.</summary>
    public static OpenRgbController ParseController(int index, byte[] data, uint version)
    {
        var r = new Reader(data);
        r.U32();                                   // data size
        int type = r.I32();
        string name = r.Str();
        if (version >= 1) r.Str();                 // vendor
        r.Str(); r.Str(); r.Str(); r.Str();        // description, version, serial, location
        int numModes = r.U16();
        int active = r.I32();
        var modes = new List<OpenRgbMode>(numModes);
        for (int i = 0; i < numModes; i++)
        {
            int start = r.Pos;
            string mname = r.Str();
            int value = r.I32();
            uint flags = r.U32();
            r.U32(); r.U32();                      // speed min / max
            if (version >= 3) { r.U32(); r.U32(); } // brightness min / max
            uint cmin = r.U32(), cmax = r.U32();
            r.U32();                               // speed
            if (version >= 3) r.U32();             // brightness
            r.U32();                               // direction
            uint colorMode = r.U32();
            int colorsOffset = r.Pos - start;
            int nc = r.U16();
            r.Skip(4 * nc);
            modes.Add(new OpenRgbMode(mname, value, flags, cmin, cmax, colorMode, r.Slice(start, r.Pos - start), colorsOffset));
        }
        int numZones = r.U16();
        var zones = new List<(int Count, int H, int W, uint[]? Map)>();
        for (int z = 0; z < numZones; z++)
        {
            r.Str(); r.I32(); r.U32(); r.U32();             // name, type, leds min / max
            int zcount = (int)r.U32();
            int matrixLen = r.U16();
            uint[]? map = null; int mh = 0, mw = 0;
            if (matrixLen >= 8)
            {
                int start = r.Pos;
                mh = (int)r.U32(); mw = (int)r.U32();
                if ((long)mh * mw * 4 == matrixLen - 8 && mh * mw <= 4096)
                {
                    map = new uint[mh * mw];
                    for (int i = 0; i < map.Length; i++) map[i] = r.U32();
                }
                r.Pos = start; r.Skip(matrixLen);
            }
            else r.Skip(matrixLen);
            zones.Add((zcount, mh, mw, map));
            if (version >= 4)
            {
                int segs = r.U16();
                for (int s = 0; s < segs; s++) { r.Str(); r.I32(); r.U32(); r.U32(); }
            }
            if (version >= 5) r.U32();                      // zone flags
        }
        int numLeds = r.U16();
        for (int i = 0; i < numLeds; i++) { r.Str(); r.U32(); }
        int numColors = r.U16();
        var colors = new uint[numColors];
        for (int i = 0; i < numColors; i++) colors[i] = r.U32();
        return new OpenRgbController(index, name, type, active, modes, numLeds, colors) { Places = Places(zones, numLeds) };
    }

    /// <summary>Each LED's place: a keyboard zone's grid gives column / row; other zones are a line across the middle.</summary>
    public static (double X, double Y)[] Places(IReadOnlyList<(int Count, int H, int W, uint[]? Map)> zones, int numLeds)
    {
        var p = new (double X, double Y)[numLeds];
        var set = new bool[numLeds];
        int start = 0;
        foreach (var z in zones)
        {
            if (z.Map != null && z.H > 0 && z.W > 0)
                for (int row = 0; row < z.H; row++)
                    for (int col = 0; col < z.W; col++)
                    {
                        uint v = z.Map[row * z.W + col];
                        if (v == 0xFFFFFFFF || v >= z.Count || start + v >= numLeds) continue;
                        p[start + v] = (z.W == 1 ? 0.5 : (double)col / (z.W - 1), z.H == 1 ? 0.5 : (double)row / (z.H - 1));
                        set[start + v] = true;
                    }
            for (int i = 0; i < z.Count && start + i < numLeds; i++)
                if (!set[start + i]) { p[start + i] = (z.Count == 1 ? 0.5 : (double)i / (z.Count - 1), 0.5); set[start + i] = true; }
            start += z.Count;
        }
        for (int i = 0; i < numLeds; i++) if (!set[i]) p[i] = (numLeds == 1 ? 0.5 : (double)i / (numLeds - 1), 0.5);
        return p;
    }

    private sealed class Reader
    {
        private readonly byte[] _b;
        public int Pos;
        public Reader(byte[] b) { _b = b; }
        private void Need(int n) { if (Pos + n > _b.Length) throw new InvalidDataException("OpenRGB data ended early"); }
        public uint U32() { Need(4); var v = BitConverter.ToUInt32(_b, Pos); Pos += 4; return v; }
        public int I32() { Need(4); var v = BitConverter.ToInt32(_b, Pos); Pos += 4; return v; }
        public ushort U16() { Need(2); var v = BitConverter.ToUInt16(_b, Pos); Pos += 2; return v; }
        public void Skip(int n) { Need(n); Pos += n; }
        public string Str()
        {
            int n = U16(); Need(n);
            var s = Encoding.UTF8.GetString(_b, Pos, n).TrimEnd('\0');
            Pos += n;
            return s;
        }
        public byte[] Slice(int start, int len) { var s = new byte[len]; Array.Copy(_b, start, s, 0, len); return s; }
    }
}

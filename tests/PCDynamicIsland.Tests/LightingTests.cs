using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using PCDynamicIsland.Core;
using PCDynamicIsland.Modules;
using Xunit;

namespace PCDynamicIsland.Tests;

// RGB lighting: the light show's moments, and OpenRGB's network protocol against a stand-in server.
public class LightShowTests
{
    [Fact]
    public void Nothing_playing_gives_the_lights_back()
    {
        var s = new LightShow();
        Assert.Null(s.At(0, 0.5));
        Assert.False(s.Active(0));
        Assert.Null(s.Frame(0, 10));
    }

    [Fact]
    public void A_notice_flashes_once_then_lets_go()
    {
        var s = new LightShow();
        s.Trigger(LightCue.Notice, 10, new Rgb(0, 132, 255));
        var peak = s.At(10.12, 0.5)!.Value;
        Assert.True(peak.B > 200, $"peak {peak}");
        var late = s.At(10.8, 0.5)!.Value;
        Assert.True(late.B < peak.B / 2, $"should fade, {late}");
        Assert.Null(s.At(10 + LightShow.DurationOf(LightCue.Notice) + 0.01, 0.5));
    }

    [Fact]
    public void A_goal_starts_white_then_sweeps_the_team_colours_along_the_strip()
    {
        var s = new LightShow();
        s.Trigger(LightCue.Goal, 0, LightShow.GoalColors(0xFFC8102E));
        Assert.Equal(Rgb.White, s.At(0.22, 0.3));
        var frame = s.Frame(1.5, 30)!;
        Assert.Contains(frame, c => c.R > 120 && c.G < 60);                 // red bands
        Assert.Contains(frame, c => c.R > 120 && c.G > 120 && c.B > 120);   // white bands
        // it moves: the same LED changes colour a moment later
        var a = s.Frame(1.5, 30)!; var b = s.Frame(1.8, 30)!;
        Assert.True(a.Zip(b).Count(p => p.First != p.Second) > 10);
    }

    [Fact]
    public void A_white_kit_gets_gold_so_the_sweep_shows()
    {
        var c = LightShow.GoalColors(0xFFFFFFFF);
        Assert.Equal(Rgb.White, c[0]);
        Assert.True(c[1].R > 200 && c[1].B < 80);
        Assert.Equal(new Rgb(0xC8, 0x10, 0x2E), LightShow.GoalColors(0xFFC8102E)[0]);      // (brightened only when played)
    }

    [Fact]
    public void A_notice_never_cuts_a_goal_short_but_a_goal_cuts_a_notice()
    {
        var s = new LightShow();
        s.Trigger(LightCue.Goal, 0, LightShow.GoalColors(0xFF003399));
        Assert.False(s.Trigger(LightCue.Notice, 1, new Rgb(0, 255, 0)));
        var t = new LightShow();
        t.Trigger(LightCue.Notice, 0, new Rgb(0, 255, 0));
        Assert.True(t.Trigger(LightCue.Goal, 0.2, LightShow.GoalColors(0xFF003399)));
    }

    [Fact]
    public void A_card_during_the_goal_waits_and_plays_right_after_it()
    {
        var s = new LightShow();
        s.Trigger(LightCue.Goal, 0, LightShow.GoalColors(0xFFFFFFFF));
        Assert.False(s.Trigger(LightCue.YellowCard, 4.0));                  // the goal is still on
        double end = LightShow.DurationOf(LightCue.Goal);
        s.At(end + 0.01, 0.5);                                                // the goal ends...
        var c = s.At(end + 1.0, 0.5, 0.5)!.Value;                             // ...and the card comes up
        Assert.True(c.R > 200 && c.G > 150 && c.B < 60, $"{c}");
        // a notice during the goal is just skipped
        var t = new LightShow();
        t.Trigger(LightCue.Goal, 0, LightShow.GoalColors(0xFFFFFFFF));
        t.Trigger(LightCue.Notice, 1, new Rgb(0, 255, 0));
        Assert.Null(t.At(end + 0.1, 0.5));
    }

    [Fact]
    public void Alert_blinks_red_twice()
    {
        var s = new LightShow();
        s.Trigger(LightCue.Alert, 0);
        Assert.True(s.At(0.2, 0.5)!.Value.R > 200);
        Assert.True(s.At(0.6, 0.5)!.Value.R < 10);       // dark between blinks
        Assert.True(s.At(1.0, 0.5)!.Value.R > 200);
    }

    [Fact]
    public void Music_breathes_with_the_bass_and_stops_with_the_music()
    {
        var s = new LightShow();
        s.SetMusic(true, new Rgb(255, 0, 128), 0.05);
        for (int i = 0; i < 30; i++) s.Step(1 / 30.0);
        int quiet = s.At(5, 0.5)!.Value.R;
        s.SetMusic(true, new Rgb(255, 0, 128), 1);
        for (int i = 0; i < 6; i++) s.Step(1 / 30.0);
        int loud = s.At(5, 0.5)!.Value.R;
        Assert.True(loud > quiet + 80, $"quiet {quiet} loud {loud}");
        s.SetMusic(false, Rgb.Black, 0);
        Assert.Null(s.At(6, 0.5));
    }

    [Fact]
    public void Colours_light_at_full_strength_and_black_becomes_visible()
    {
        Assert.Equal(new Rgb(200, 200, 200), new Rgb(10, 10, 10).ForLeds());
        Assert.Equal(new Rgb(255, 38, 38), new Rgb(200, 30, 30).ForLeds());      // brightened to full strength
        Assert.Equal(new Rgb(13, 0, 255), new Rgb(4, 0, 0x4D).ForLeds());        // a dark album blue lights as a vivid blue
    }

    [Fact]
    public void Logitech_takes_percent()
    {
        Assert.Equal((100, 50, 0), LedPercent.Of(new Rgb(255, 128, 0)));
    }
}

public class OpenRgbProtocolTests
{
    // ---------------- a stand-in device description, written the way OpenRGB does (protocol 3)
    internal static byte[] Str(string s) { var b = Encoding.ASCII.GetBytes(s + "\0"); return BitConverter.GetBytes((ushort)b.Length).Concat(b).ToArray(); }

    internal static byte[] ModeBytes(string name, int value, uint colorMode, uint cmin, uint cmax, params uint[] colors)
    {
        var m = new List<byte>();
        m.AddRange(Str(name)); m.AddRange(BitConverter.GetBytes(value));
        m.AddRange(BitConverter.GetBytes(0u));                      // flags
        m.AddRange(BitConverter.GetBytes(0u)); m.AddRange(BitConverter.GetBytes(4u));   // speed min / max
        m.AddRange(BitConverter.GetBytes(0u)); m.AddRange(BitConverter.GetBytes(100u)); // brightness min / max (v3)
        m.AddRange(BitConverter.GetBytes(cmin)); m.AddRange(BitConverter.GetBytes(cmax));
        m.AddRange(BitConverter.GetBytes(2u));                      // speed
        m.AddRange(BitConverter.GetBytes(100u));                    // brightness (v3)
        m.AddRange(BitConverter.GetBytes(0u));                      // direction
        m.AddRange(BitConverter.GetBytes(colorMode));
        m.AddRange(BitConverter.GetBytes((ushort)colors.Length));
        foreach (var c in colors) m.AddRange(BitConverter.GetBytes(c));
        return m.ToArray();
    }

    internal static byte[] Device(string name, int active, byte[][] modes, int leds, bool matrix = true)
    {
        var d = new List<byte>();
        d.AddRange(BitConverter.GetBytes(0));                       // type
        d.AddRange(Str(name)); d.AddRange(Str("MSI")); d.AddRange(Str("desc")); d.AddRange(Str("1.0")); d.AddRange(Str("")); d.AddRange(Str("HID"));
        d.AddRange(BitConverter.GetBytes((ushort)modes.Length)); d.AddRange(BitConverter.GetBytes(active));
        foreach (var m in modes) d.AddRange(m);
        d.AddRange(BitConverter.GetBytes((ushort)1));               // one zone
        d.AddRange(Str("Strip")); d.AddRange(BitConverter.GetBytes(1)); d.AddRange(BitConverter.GetBytes((uint)leds)); d.AddRange(BitConverter.GetBytes((uint)leds)); d.AddRange(BitConverter.GetBytes((uint)leds));
        if (matrix)
        {
            d.AddRange(BitConverter.GetBytes((ushort)(8 + 4 * leds)));
            d.AddRange(BitConverter.GetBytes(1u)); d.AddRange(BitConverter.GetBytes((uint)leds));
            for (int i = 0; i < leds; i++) d.AddRange(BitConverter.GetBytes((uint)i));
        }
        else d.AddRange(BitConverter.GetBytes((ushort)0));
        d.AddRange(BitConverter.GetBytes((ushort)leds));
        for (int i = 0; i < leds; i++) { d.AddRange(Str("LED " + i)); d.AddRange(BitConverter.GetBytes((uint)i)); }
        d.AddRange(BitConverter.GetBytes((ushort)leds));
        for (int i = 0; i < leds; i++) d.AddRange(BitConverter.GetBytes(0x00FF0000u));   // blue
        var size = BitConverter.GetBytes((uint)(d.Count + 4));
        return size.Concat(d).ToArray();
    }

    [Fact]
    public void Header_round_trips()
    {
        var p = OpenRgb.Packet(2, OpenRgb.UpdateLeds, new byte[] { 1, 2, 3 });
        Assert.Equal("ORGB", Encoding.ASCII.GetString(p, 0, 4));
        Assert.Equal(((uint)2, OpenRgb.UpdateLeds, (uint)3), OpenRgb.Header(p)!.Value);
        Assert.Null(OpenRgb.Header(new byte[16]));
    }

    [Fact]
    public void Colours_are_red_green_blue_then_padding()
    {
        uint c = OpenRgb.Color(new Rgb(0x11, 0x22, 0x33));
        Assert.Equal(new byte[] { 0x11, 0x22, 0x33, 0 }, BitConverter.GetBytes(c));
        Assert.Equal(new Rgb(0x11, 0x22, 0x33), OpenRgb.ToRgb(c));
    }

    [Fact]
    public void Update_leds_counts_its_own_size()
    {
        var b = OpenRgb.Leds(new uint[] { 1, 2 });
        Assert.Equal((uint)b.Length, BitConverter.ToUInt32(b, 0));
        Assert.Equal(2, BitConverter.ToUInt16(b, 4));
        Assert.Equal(14, b.Length);
    }

    [Fact]
    public void Parses_a_device_with_modes_a_matrix_zone_and_leds()
    {
        var modes = new[]
        {
            ModeBytes("Direct", 0, OpenRgb.ModeColorsPerLed, 0, 0),
            ModeBytes("Static", 1, OpenRgb.ModeColorsModeSpecific, 1, 1, 0x000000FF),
            ModeBytes("Rainbow", 5, OpenRgb.ModeColorsNone, 0, 0),
        };
        var d = OpenRgb.ParseController(0, Device("MSI B450 TOMAHAWK MAX", 2, modes, 6), 3);
        Assert.Equal("MSI B450 TOMAHAWK MAX", d.Name);
        Assert.Equal(2, d.ActiveMode);
        Assert.Equal(new[] { "Direct", "Static", "Rainbow" }, d.Modes.Select(m => m.Name));
        Assert.Equal(6, d.LedCount);
        Assert.Equal(6, d.Colors.Length);
        Assert.Equal(0, d.DirectMode);
        Assert.Equal(1, d.StaticMode);
        Assert.Equal(modes[1], d.Modes[1].Raw);       // the exact bytes come back for restoring
    }

    [Fact]
    public void Recolouring_a_static_mode_keeps_everything_but_the_colours()
    {
        var raw = ModeBytes("Static", 1, OpenRgb.ModeColorsModeSpecific, 1, 1, 0x000000FF);
        var d = OpenRgb.ParseController(0, Device("Board", 0, new[] { raw }, 1, matrix: false), 3);
        var re = OpenRgb.Recolor(d.Modes[0], new Rgb(0, 255, 0));
        Assert.Equal(raw.Length, re.Length);
        Assert.Equal(raw.Take(raw.Length - 4), re.Take(re.Length - 4));
        Assert.Equal(OpenRgb.Color(new Rgb(0, 255, 0)), BitConverter.ToUInt32(re, re.Length - 4));
    }

    [Fact]
    public void Old_protocol_has_no_vendor_or_brightness()
    {
        // protocol 0: no vendor string, no brightness fields
        var m = new List<byte>();
        m.AddRange(Str("Direct")); m.AddRange(BitConverter.GetBytes(0)); m.AddRange(BitConverter.GetBytes(0u));
        m.AddRange(BitConverter.GetBytes(0u)); m.AddRange(BitConverter.GetBytes(0u));        // speed min / max
        m.AddRange(BitConverter.GetBytes(0u)); m.AddRange(BitConverter.GetBytes(0u));        // colors min / max
        m.AddRange(BitConverter.GetBytes(0u)); m.AddRange(BitConverter.GetBytes(0u));        // speed, direction
        m.AddRange(BitConverter.GetBytes(OpenRgb.ModeColorsPerLed)); m.AddRange(BitConverter.GetBytes((ushort)0));
        var d = new List<byte>();
        d.AddRange(BitConverter.GetBytes(0)); d.AddRange(Str("Old")); d.AddRange(Str("")); d.AddRange(Str("")); d.AddRange(Str("")); d.AddRange(Str(""));
        d.AddRange(BitConverter.GetBytes((ushort)1)); d.AddRange(BitConverter.GetBytes(0)); d.AddRange(m);
        d.AddRange(BitConverter.GetBytes((ushort)0));
        d.AddRange(BitConverter.GetBytes((ushort)1)); d.AddRange(Str("L")); d.AddRange(BitConverter.GetBytes(0u));
        d.AddRange(BitConverter.GetBytes((ushort)1)); d.AddRange(BitConverter.GetBytes(0u));
        var blob = BitConverter.GetBytes((uint)(d.Count + 4)).Concat(d).ToArray();
        var c = OpenRgb.ParseController(0, blob, 0);
        Assert.Equal("Old", c.Name);
        Assert.Equal(1, c.LedCount);
        Assert.Equal(0, c.DirectMode);
    }

    [Fact]
    public void Truncated_data_is_refused_not_misread()
    {
        var blob = Device("X", 0, new[] { ModeBytes("Direct", 0, 1, 0, 0) }, 3);
        Assert.Throws<InvalidDataException>(() => OpenRgb.ParseController(0, blob.Take(blob.Length - 5).ToArray(), 3));
    }
}

/// <summary>The island against a stand-in OpenRGB server: it takes Direct mode, sends the goal's colours, and gives the old mode back.</summary>
public class OpenRgbBackendTests
{
    private sealed class FakeServer : IDisposable
    {
        private readonly TcpListener _l = new(IPAddress.Loopback, 0);
        private readonly Thread _t;
        public int Port => ((IPEndPoint)_l.LocalEndpoint).Port;
        public readonly List<(uint Dev, uint Id, byte[] Data)> Got = new();
        private readonly byte[] _device;
        public FakeServer(byte[] device)
        {
            _device = device;
            _l.Start();
            _t = new Thread(Run) { IsBackground = true };
            _t.Start();
        }
        private void Run()
        {
            try
            {
                using var c = _l.AcceptTcpClient();
                var s = c.GetStream();
                while (true)
                {
                    var h = new byte[16]; Fill(s, h);
                    var (dev, id, size) = OpenRgb.Header(h)!.Value;
                    var body = new byte[size]; Fill(s, body);
                    lock (Got) Got.Add((dev, id, body));
                    if (id == OpenRgb.RequestProtocolVersion) Write(s, OpenRgb.Packet(0, id, BitConverter.GetBytes(3u)));
                    else if (id == OpenRgb.RequestControllerCount) Write(s, OpenRgb.Packet(0, id, BitConverter.GetBytes(1u)));
                    else if (id == OpenRgb.RequestControllerData) Write(s, OpenRgb.Packet(dev, id, _device));
                }
            }
            catch { }
        }
        private static void Fill(NetworkStream s, byte[] b) { int n = 0; while (n < b.Length) { int r = s.Read(b, n, b.Length - n); if (r <= 0) throw new IOException(); n += r; } }
        private static void Write(NetworkStream s, byte[] b) => s.Write(b, 0, b.Length);
        public List<(uint Dev, uint Id, byte[] Data)> Packets(uint id) { lock (Got) return Got.Where(g => g.Id == id).ToList(); }
        public void Dispose() { try { _l.Stop(); } catch { } }
    }

    [Fact]
    public void Takes_direct_mode_lights_the_goal_and_gives_the_rainbow_back()
    {
        var modes = new[]
        {
            OpenRgbProtocolTests.ModeBytes("Direct", 0, OpenRgb.ModeColorsPerLed, 0, 0),
            OpenRgbProtocolTests.ModeBytes("Rainbow", 7, OpenRgb.ModeColorsNone, 0, 0),
        };
        using var srv = new FakeServer(OpenRgbProtocolTests.Device("Keyboard", 1, modes, 8));
        using var b = new OpenRgbBackend(() => srv.Port, needProcess: false);
        Assert.True(b.Connect());
        Assert.Equal(new[] { "Keyboard" }, b.Devices);
        var name = srv.Packets(OpenRgb.SetClientName).Single();
        Assert.Equal("PC Dynamic Island", Encoding.ASCII.GetString(name.Data).TrimEnd('\0'));
        // the controller data request carries the agreed version
        Assert.Equal(3u, BitConverter.ToUInt32(srv.Packets(OpenRgb.RequestControllerData)[0].Data));

        var show = new LightShow();
        show.Trigger(LightCue.Goal, 0, LightShow.GoalColors(0xFFC8102E));
        b.Begin();
        b.Show(show, 1.2);
        b.End();
        Thread.Sleep(300);

        var modeSets = srv.Packets(OpenRgb.UpdateMode);
        Assert.Equal(2, modeSets.Count);
        Assert.Equal(0, BitConverter.ToInt32(modeSets[0].Data, 4));          // Direct first
        Assert.Equal(1, BitConverter.ToInt32(modeSets[1].Data, 4));          // then the Rainbow it had
        Assert.Equal(modes[1], modeSets[1].Data.Skip(8).ToArray());
        var leds = srv.Packets(OpenRgb.UpdateLeds).Single();
        Assert.Equal(8, BitConverter.ToUInt16(leds.Data, 4));
        Assert.Equal((uint)leds.Data.Length, BitConverter.ToUInt32(leds.Data, 0));
    }

    [Fact]
    public void Nothing_runs_on_the_port_so_it_stays_quiet()
    {
        var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); int port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop();
        using var b = new OpenRgbBackend(() => port, needProcess: false);
        Assert.False(b.Connect());
        Assert.False(b.Ready);
    }
}

// The football moments on the keys (2D: x left to right, y top to bottom), volume as a slider, key places from OpenRGB,
// and yellow cards / missed penalties read from the scoreboard.
public class LightMomentsTests
{
    private static int Lum(Rgb c) => c.R + c.G + c.B;

    [Fact]
    public void A_yellow_card_rises_into_the_middle_of_the_keys()
    {
        var s = new LightShow();
        s.Trigger(LightCue.YellowCard, 0);
        // a moment in, the card is still coming up from below: the top of the middle is dark, the bottom is lit
        Assert.True(Lum(s.At(0.06, 0.5, 0.15)!.Value) < 80);
        Assert.True(Lum(s.At(0.06, 0.5, 0.95)!.Value) > 300);
        // held up: the middle column is yellow from top to bottom, the sides only glow faintly
        var mid = s.At(1.0, 0.5, 0.2)!.Value;
        Assert.True(mid.R > 200 && mid.G > 150 && mid.B < 60, $"{mid}");
        Assert.True(Lum(s.At(1.0, 0.1, 0.5)!.Value) < 90);
        Assert.Null(s.At(LightShow.DurationOf(LightCue.YellowCard) + 0.01, 0.5));
    }

    [Fact]
    public void A_red_card_is_red_and_cuts_a_yellow_one()
    {
        var s = new LightShow();
        s.Trigger(LightCue.YellowCard, 0);
        Assert.True(s.Trigger(LightCue.RedCard, 0.5));
        var c = s.At(1.5, 0.5, 0.5)!.Value;
        Assert.True(c.R > 200 && c.G < 60, $"{c}");
        Assert.False(s.Trigger(LightCue.YellowCard, 1.6));      // a yellow never cuts the red short
    }

    [Fact]
    public void A_penalty_beats_on_the_spot_then_flies_into_the_corner_and_bursts()
    {
        var s = new LightShow();
        s.Trigger(LightCue.Penalty, 0, 1, LightShow.GoalColors(0xFFC8102E));
        // the spot beats (heart peak at 0.05 s), the corner is dark
        Assert.True(Lum(s.At(0.05, 0.5, 0.66)!.Value) > 500);
        Assert.True(Lum(s.At(0.05, 0.95, 0.1)!.Value) < 40);
        // between beats the spot is dimmer
        Assert.True(Lum(s.At(0.6, 0.5, 0.66)!.Value) < Lum(s.At(0.05, 0.5, 0.66)!.Value));
        // the shot: at the end of its flight the ball is near the top corner
        Assert.True(Lum(s.At(1.99, 0.92, 0.15)!.Value) > Lum(s.At(1.99, 0.5, 0.66)!.Value));
        // scored: the keys flood with the team's colours
        var after = s.At(2.9, 0.5, 0.5)!.Value;
        Assert.True(Lum(after) > 150, $"{after}");
    }

    [Fact]
    public void A_missed_penalty_only_puffs_at_the_corner()
    {
        var s = new LightShow();
        s.Trigger(LightCue.Penalty, 0, 0);
        Assert.True(Lum(s.At(2.9, 0.2, 0.8)!.Value) < 30);
        Assert.True(Lum(s.At(2.1, 0.93, 0.14)!.Value) > 300);
    }

    [Fact]
    public void Full_time_waves_for_a_win_breathes_white_for_a_draw_and_falls_red_for_a_loss()
    {
        var win = new LightShow(); win.Trigger(LightCue.FullTime, 0, 1, LightShow.GoalColors(0xFF003399));
        var frame = win.Grid(1.2, 16, 5)!;
        Assert.Contains(frame, c => c.B > 150 && c.R < 60);          // the team's blue is in the wave
        var draw = new LightShow(); draw.Trigger(LightCue.FullTime, 0, 0);
        var d = draw.At(0.8, 0.5, 0.5)!.Value;
        Assert.True(d.R > 150 && d.R == d.G && d.G == d.B, $"{d}");
        var loss = new LightShow(); loss.Trigger(LightCue.FullTime, 0, -1);
        var l = loss.At(2.0, 0.5, 0.95)!.Value;
        Assert.True(l.R > l.G * 3 && l.R < 120, $"{l}");                // dim red near the bottom...
        Assert.True(Lum(loss.At(2.0, 0.5, 0.05)!.Value) < 20);          // ...the top is already dark
        Assert.Equal(1, LightShow.Result(new FootballMatch("m", "x", "A", "A", 0, 3, "B", "B", 0, 1, "post", "", "", "", DateTime.UtcNow, Array.Empty<GoalInfo>(), Array.Empty<CardInfo>()), true));
        Assert.Equal(-1, LightShow.Result(new FootballMatch("m", "x", "A", "A", 0, 3, "B", "B", 0, 1, "post", "", "", "", DateTime.UtcNow, Array.Empty<GoalInfo>(), Array.Empty<CardInfo>()), false));
    }

    [Fact]
    public void Volume_fills_the_keys_like_a_slider()
    {
        var s = new LightShow();
        s.Trigger(LightCue.Level, 0, 0.6, new Rgb(0, 120, 255));
        Assert.True(Lum(s.At(0.3, 0.3, 0.5)!.Value) > 300);
        Assert.True(Lum(s.At(0.3, 0.9, 0.5)!.Value) < 60);
        // turning it up again moves the edge right away
        s.Trigger(LightCue.Level, 0.5, 0.95, new Rgb(0, 120, 255));
        Assert.True(Lum(s.At(0.6, 0.9, 0.5)!.Value) > 300);
    }

    [Fact]
    public void Keyboard_grid_gives_each_key_its_place()
    {
        // a 2 x 3 key grid (one hole) plus a 2-LED logo strip
        var zones = new List<(int, int, int, uint[]?)> { (5, 2, 3, new uint[] { 0, 1, 2, 3, 0xFFFFFFFF, 4 }), (2, 0, 0, null) };
        var p = OpenRgb.Places(zones, 7);
        Assert.Equal((0.0, 0.0), p[0]);
        Assert.Equal((1.0, 0.0), p[2]);
        Assert.Equal((0.0, 1.0), p[3]);
        Assert.Equal((1.0, 1.0), p[4]);
        Assert.Equal((0.0, 0.5), p[5]);       // the strip: a line through the middle
        Assert.Equal((1.0, 0.5), p[6]);
    }

    [Fact]
    public void Parsed_keyboard_carries_its_key_places()
    {
        var blob = OpenRgbProtocolTests.Device("Keyboard", 0, new[] { OpenRgbProtocolTests.ModeBytes("Direct", 0, OpenRgb.ModeColorsPerLed, 0, 0) }, 4);
        var d = OpenRgb.ParseController(0, blob, 3);
        Assert.Equal(4, d.Places.Count);
        Assert.Equal(0.0, d.Places[0].X); Assert.Equal(1.0, d.Places[3].X);
    }

    // ---------------- yellow cards and missed penalties from the scoreboard
    private static string Board(string details) => $$$"""
    {"events":[{"id":"9","date":"2026-12-03T20:00Z","competitions":[{
      "status":{"displayClock":"70'","type":{"name":"STATUS_SECOND_HALF","state":"in","shortDetail":"70'"}},
      "competitors":[
        {"homeAway":"home","score":"0","team":{"id":"86","abbreviation":"RMA","shortDisplayName":"Real Madrid","color":"ffffff"}},
        {"homeAway":"away","score":"0","team":{"id":"83","abbreviation":"BAR","shortDisplayName":"Barcelona","color":"a50044"}}],
      "details":[{{{details}}}]}]}]}
    """;
    private const string Yellow = """{"type":{"text":"Yellow Card"},"clock":{"displayValue":"34'"},"team":{"id":"83"},"scoringPlay":false,"yellowCard":true,"athletesInvolved":[{"displayName":"Gavi"}]}""";
    private const string Miss = """{"type":{"text":"Penalty - Missed"},"clock":{"displayValue":"70'"},"team":{"id":"86"},"scoringPlay":false,"penaltyKick":true,"athletesInvolved":[{"displayName":"Kylian Mbappé"}]}""";

    [Fact]
    public void Yellow_cards_and_missed_penalties_are_read_and_reported_once()
    {
        var a = Football.ParseScoreboard(Board(""), "esp.1").Single();
        var b = Football.ParseScoreboard(Board(Yellow), "esp.1").Single();
        var c = Football.ParseScoreboard(Board(Yellow + "," + Miss), "esp.1").Single();
        Assert.Equal("Gavi", b.Yellows.Single().Player);
        Assert.False(b.Yellows.Single().ForHome);
        Assert.Empty(b.RedCards);
        var y = Football.Diff(a, b).Single();
        Assert.Equal("yellow", y.Kind);
        var pm = Football.Diff(b, c).Single();
        Assert.Equal("penmiss", pm.Kind); Assert.Equal("Kylian Mbappé", pm.Card!.Player); Assert.True(pm.Card.ForHome);
        Assert.Empty(Football.Diff(c, c));
        Assert.Contains("YELLOW CARD", MoreCards.MatchUpdate(y).Match!.Headline);
        Assert.Contains("Penalty missed", MoreCards.MatchUpdate(pm).Subtitle);
    }
}

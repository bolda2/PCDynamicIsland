using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;

namespace PCDynamicIsland.Core;

/// <summary>Builds the IslandRequest "cards" for each widget so every module shares one consistent visual language.</summary>
public static class WidgetCards
{
    private static readonly Color Green = Color.FromRgb(0x30, 0xD1, 0x58), Orange = Color.FromRgb(0xFF, 0x9F, 0x0A), Red = Color.FromRgb(0xFF, 0x45, 0x3A);

    /// <summary>Segoe MDL2 "PowerButton" - used when the PC has no battery.</summary>
    public const string PowerGlyph = "\uE7E8";

    /// <summary>
    /// Segoe MDL2 Assets / Segoe Fluent Icons battery glyphs, one per 10 % step: Battery0..Battery10 = U+EBA0..U+EBAA,
    /// BatteryCharging0..BatteryCharging10 = U+EBAB..U+EBB5. (Code points recalled from the font tables, NOT yet checked against
    /// the installed font - see docs/TESTING_CHECKLIST.md.)
    /// </summary>
    public static string BatteryGlyph(int percent, bool charging)
    {
        int level = (int)Math.Round(Math.Clamp(percent, 0, 100) / 10.0, MidpointRounding.AwayFromZero);
        return ((char)((charging ? 0xEBAB : 0xEBA0) + level)).ToString();
    }

    public static IslandRequest Battery(BatterySnapshot b, string reason)
    {
        if (!b.HasBattery)
            return new IslandRequest(IslandKind.Battery, 2, "bat:none", 5, "No battery", "This PC is running on AC power", Glyph: PowerGlyph);
        string status = b.Charging ? "Charging" : b.PluggedIn ? "Plugged in" : "On battery";
        string sub = status;
        if (!b.PluggedIn && b.Remaining is { } r && r.TotalMinutes > 0)
            sub = $"{status} \u00B7 {(r.TotalHours >= 1 ? $"{(int)r.TotalHours} h {r.Minutes} min" : $"{(int)r.TotalMinutes} min")} left";
        string title = reason switch
        {
            "low" => "Low battery",
            "critical" => "Battery critically low",
            "plugged" => b.Charging ? "Charging" : "Plugged in",
            "unplugged" => "On battery",
            _ => $"{b.Percent}%"
        };
        if (reason is "low" or "critical" or "plugged" or "unplugged") sub = $"{b.Percent}% \u00B7 {(reason is "low" or "critical" ? "Plug in your charger" : sub)}";
        var tint = b.Percent <= 10 && !b.PluggedIn ? Red : b.Percent <= 20 && !b.PluggedIn ? Orange : Green;
        int pri = reason is "low" or "critical" ? 3 : 2;
        return new IslandRequest(IslandKind.Battery, pri, $"bat:{reason}:{b.Percent}:{b.PluggedIn}", reason is "critical" ? 7 : 4,
            title, sub, Glyph: BatteryGlyph(b.Percent, b.Charging || b.PluggedIn), Progress: b.Percent / 100.0, Tint: tint,
            Fx: b.Charging ? new FxSpec(FxKind.Charge, b.Percent / 100.0) : null,
            Warn: b.Percent <= 10 && !b.PluggedIn);                  // critical: a warning mark right after the end of the bar
    }

    /// <param name="trail">The last download speeds (bytes a second), oldest first: three or more draw the small line under the speeds.</param>
    public static IslandRequest NetSpeed(NetworkSpeed s, IReadOnlyList<double>? trail = null)
    {
        if (!s.Online)
            return new IslandRequest(IslandKind.Network, 2, "net:speed", 10, "Offline", "No network connection", Glyph: "\uE7BA");
        // the speed to three digits, and the download in the bits-per-second an internet plan is quoted in (a 12 MB/s download is a 100 Mbps line)
        var down = Formatters.SpeedPartsExact(s.DownBytesPerSec); var up = Formatters.SpeedPartsExact(s.UpBytesPerSec);
        string line = s.DownBytesPerSec >= 12_500 ? $" \u00B7 {Formatters.LineSpeed(s.DownBytesPerSec)}" : "";
        return new IslandRequest(IslandKind.Network, 2, "net:speed", 10,
            $"\u2193 {Formatters.SpeedExact(s.DownBytesPerSec)}    \u2191 {Formatters.SpeedExact(s.UpBytesPerSec)}",
            $"{s.Kind} \u00B7 {s.Name}{line}", Glyph: s.Kind == "Ethernet" ? "\uE839" : "\uE701",
            Speeds: new SpeedPair(down.Value, down.Unit, up.Value, up.Unit),
            Spark: trail is { Count: >= 3 } ? trail.ToArray() : null);
    }

    public static IslandRequest NetworkMeasuring(bool online, string kind, string name) =>
        online ? new IslandRequest(IslandKind.Network, 2, "net:speed", 10, "Measuring\u2026", $"{kind} \u00B7 {name}", Glyph: kind == "Ethernet" ? "\uE839" : "\uE701")
               : new IslandRequest(IslandKind.Network, 2, "net:speed", 10, "Offline", "No network connection", Glyph: "\uE7BA");

    public static IslandRequest NetworkStatus(NetworkStatusChanged n) => n.Online
        ? new IslandRequest(IslandKind.Network, 2, $"net:up:{n.Name}", 4, "Connected", $"{n.Kind} \u00B7 {n.Name}", Glyph: n.Kind == "Ethernet" ? "\uE839" : "\uE701")
        : new IslandRequest(IslandKind.Network, 2, "net:down", 4, "Disconnected", "No network connection", Glyph: "\uE7BA");

    public static IslandRequest Weather(WeatherSnapshot? w, string error, bool fahrenheit, bool colored = false, WeatherAdviceResult? advice = null)
    {
        if (w == null)
            return new IslandRequest(IslandKind.Weather, 2, "wx:none", 6, "Weather unavailable",
                string.IsNullOrEmpty(error) ? "Fetching\u2026" : error, Glyph: "\uE753");
        double t = fahrenheit ? w.TempC * 9 / 5 + 32 : w.TempC;
        // the felt temperature, a line on what to wear and a bar that sits where the heat is (the card stays as it was without them)
        return new IslandRequest(IslandKind.Weather, 2, "wx:" + w.FetchedUtc.Ticks, advice != null ? 10 : 8,
            $"{Math.Round(t):0}\u00B0{(fahrenheit ? "F" : "C")}  {w.Condition}", advice?.Subtitle ?? w.Place, Glyph: w.Icon, EmojiGlyph: true,
            Body: advice?.Tip ?? "", Progress: advice?.Bar ?? -1, Tint: advice is { } a ? Color.FromRgb((byte)(a.Argb >> 16), (byte)(a.Argb >> 8), (byte)a.Argb) : null,
            IconKey: colored && w.Code >= 0 ? WeatherCodes.IconKey(w.Code, w.IsDay) : "", Fx: WeatherFx(w));
    }

    /// <summary>Live weather animation for the card (rain streaks, snow, lightning, sun glow, stars, drifting clouds / fog).</summary>
    public static FxSpec? WeatherFx(WeatherSnapshot w)
    {
        if (w.Code < 0) return w.IsDay ? null : new FxSpec(FxKind.Night);
        return WeatherCodes.IconKey(w.Code, w.IsDay) switch
        {
            "wx:rain" => new FxSpec(FxKind.Rain),
            "wx:storm" => new FxSpec(FxKind.Storm),
            "wx:snow" => new FxSpec(FxKind.Snow),
            "wx:fog" => new FxSpec(FxKind.Fog),
            "wx:sun" => new FxSpec(FxKind.Sun),
            "wx:moon" or "wx:partly-night" => new FxSpec(FxKind.Night),
            _ => new FxSpec(FxKind.Cloud),
        };
    }

    public static IslandRequest Clipboard(string text, Action copyAgain)
    {
        string body = Formatters.Truncate(text.Replace("\r", ""), 600);
        bool longText = text.Length > 90 || text.Contains('\n');
        return new IslandRequest(IslandKind.Clipboard, 1, "clip:" + text.GetHashCode(), 6,
            "Copied", $"{text.Length} character{(text.Length == 1 ? "" : "s")}", Glyph: "\uE8C8", Body: body,
            Action1: "Copy again", OnAction1: copyAgain, Expandable: longText);
    }

    public static IslandRequest Focus(FocusSnapshot s, Action toggle, Action reset)
    {
        string a1 = s.Run == FocusRun.Running ? "Pause" : s.Run == FocusRun.Paused ? "Resume" : "Start";
        string sub = s.Run switch
        {
            FocusRun.Running => $"{s.PhaseName} \u00B7 session {s.CompletedWork + (s.Phase == FocusPhase.Work ? 1 : 0)}",
            FocusRun.Paused => $"{s.PhaseName} \u00B7 paused",
            _ => $"Ready \u00B7 {s.PhaseName}"
        };
        return new IslandRequest(IslandKind.Focus, 2, "focus", 10, Formatters.Clock(s.Remaining), sub, Glyph: "\uE121",
            Progress: s.Run == FocusRun.Idle ? 0 : s.Elapsed, Action1: a1, Action2: "Reset", OnAction1: toggle, OnAction2: reset,
            Tint: s.Phase == FocusPhase.Work ? null : Green);
    }

    private const string SystemGlyph = "\uE7F4";   // Segoe MDL2 "TVMonitor" (unverified code point, see docs/TESTING_CHECKLIST.md)

    public static IslandRequest SystemStats(SystemStatsChanged s)
    {
        string cpu = s.CpuPercent is { } c ? $"{Math.Round(c):0}%" : "--%";
        double load = s.CpuPercent ?? 0;
        var tint = load >= 85 ? Red : load >= 60 ? Orange : Green;
        return new IslandRequest(IslandKind.SystemStats, 2, "sys:stats", 10, $"CPU {cpu}    RAM {Math.Round(s.RamPercent):0}%",
            $"{Formatters.Size(s.RamUsedBytes)} of {Formatters.Size(s.RamTotalBytes)} memory in use", Glyph: SystemGlyph,
            Progress: s.CpuPercent is { } p ? p / 100.0 : 0, Tint: tint);
    }

    private const string GpuGlyph = "\uE7F4";   // same unverified code point as the System card

    public static IslandRequest Gpu(GpuStatsChanged g)
    {
        string load = g.LoadPercent is { } l ? $"{Math.Round(l):0}%" : "--%";
        double lv = g.LoadPercent ?? 0;
        string sub = g.VramUsedBytes is { } u
            ? (g.VramTotalBytes is { } t && t > 0 ? $"{Formatters.Size(u)} of {Formatters.Size(t)} video memory in use" : $"{Formatters.Size(u)} video memory in use")
            : "Video memory not reported";
        return new IslandRequest(IslandKind.GpuStats, 2, "gpu:stats", 10, $"GPU {load}", $"{g.Name} \u00B7 {sub}", Glyph: GpuGlyph,
            Progress: g.LoadPercent.HasValue ? lv / 100.0 : 0, Tint: lv >= 90 ? Red : lv >= 70 ? Orange : Green);
    }

    public static IslandRequest GpuMeasuring(bool unavailable) =>
        new(IslandKind.GpuStats, 2, "gpu:stats", 10, unavailable ? "GPU counters unavailable" : "Measuring\u2026",
            unavailable ? "Windows did not provide GPU performance counters" : "GPU load and video memory", Glyph: GpuGlyph);

    private const string BrightnessGlyph = "\uE706";   // Segoe MDL2 "Brightness" (unverified code point)

    public static IslandRequest Brightness(int? percent, string monitor, bool unsupported, Action dimmer, Action brighter)
    {
        if (unsupported || percent == null)
            return new IslandRequest(IslandKind.Brightness, 2, "bright:na", 6, unsupported ? "Brightness not supported" : "Reading brightness\u2026",
                unsupported ? "No monitor answered DDC/CI (laptop panels and some monitors do not support it)" : "External monitor via DDC/CI", Glyph: BrightnessGlyph);
        return new IslandRequest(IslandKind.Brightness, 2, $"bright:{percent}", 8, $"Brightness {percent}%", monitor, Glyph: BrightnessGlyph,
            Progress: percent.Value / 100.0, Action1: "Dimmer", Action2: "Brighter", OnAction1: dimmer, OnAction2: brighter);
    }

    private const string LauncherGlyph = "\uE71D";   // Segoe MDL2 "AllApps" (unverified code point)

    /// <summary>Launcher card: shows the selected configured app; "Next" cycles, "Open" launches. Only user-configured items appear here.</summary>
    public static IslandRequest Launcher(System.Collections.Generic.IReadOnlyList<LauncherItem> items, int index, Action next, Action open)
    {
        if (items.Count == 0)
            return new IslandRequest(IslandKind.Launcher, 2, "launch:none", 8, "No apps configured", "Add apps in Settings > App launcher", Glyph: LauncherGlyph);
        int i = LauncherLogic.Cycle(index, items.Count, 0);
        var it = items[i];
        string file = System.IO.Path.GetFileName(it.Path.Trim().Trim('"'));
        return new IslandRequest(IslandKind.Launcher, 2, $"launch:{i}:{it.Name}", 10, it.Name, $"{i + 1} of {items.Count} \u00B7 {file}",
            Glyph: LauncherGlyph, Action1: items.Count > 1 ? "Next" : "", Action2: "Open", OnAction1: next, OnAction2: open);
    }

    private const string UpdateGlyph = "\uE777";   // Segoe MDL2 "UpdateRestore" (unverified code point)

    /// <summary>Update card: idle (version + check), busy, available (Install / Release notes) or error. <paramref name="busy"/> = progress text.</summary>
    public static IslandRequest Update(string current, UpdateStatusChanged? st, string busy, Action check, Action install, Action notes)
    {
        if (busy.Length > 0) return new IslandRequest(IslandKind.Update, 2, "upd:busy:" + busy, 8, busy, $"Current version {current}", Glyph: UpdateGlyph);
        if (st is { Available: true })
        {
            string first = (st.Notes ?? "").Replace("\r", "").Split('\n')[0].Trim();
            if (first.Length > 80) first = first[..80] + "\u2026";
            return new IslandRequest(IslandKind.Update, 2, "upd:avail:" + st.Version, 10, $"Update available: {st.Version}",
                st.Error.Length > 0 ? st.Error : (first.Length > 0 ? first : $"You have {current}"), Glyph: UpdateGlyph,
                Action1: "Install", Action2: "Release notes", OnAction1: install, OnAction2: notes);
        }
        string sub = st?.Error is { Length: > 0 } e ? e : $"Current version {current}";
        return new IslandRequest(IslandKind.Update, 2, "upd:idle", 8, st != null && st.Error.Length == 0 ? "You're up to date" : "Updates", sub, Glyph: UpdateGlyph,
            Action1: "Check now", OnAction1: check);
    }

    public static IslandRequest SystemMeasuring() =>
        new(IslandKind.SystemStats, 2, "sys:stats", 10, "Measuring\u2026", "CPU and memory", Glyph: SystemGlyph);

    /// <summary>Shown when an app starts using the microphone and/or camera (Windows' own privacy usage records).</summary>
    public static IslandRequest Privacy(PrivacyChanged p)
    {
        bool mic = p.MicInUse, cam = p.CameraInUse;
        string title = mic && cam ? "Microphone and camera in use" : mic ? "Microphone in use" : cam ? "Camera in use" : "Microphone and camera idle";
        string apps = mic && cam ? (p.MicApp == p.CameraApp ? p.MicApp : $"{p.MicApp} \u00B7 {p.CameraApp}") : mic ? p.MicApp : cam ? p.CameraApp : "";
        return new IslandRequest(IslandKind.Notification, 3, $"priv:{mic}:{cam}:{p.MicApp}:{p.CameraApp}", 5, title, apps,
            Glyph: mic ? "\uE720" : "\uE714");
    }

    /// <summary>Number of wrapped text rows a multi-line body needs (used to size expanded widget cards).</summary>
    public static int BodyLines(string body, int charsPerLine = 52)
    {
        if (string.IsNullOrEmpty(body)) return 1;
        int n = 0;
        foreach (var line in body.Split('\n'))
            n += Math.Max(1, (int)Math.Ceiling(line.TrimEnd('\r').Length / (double)Math.Max(1, charsPerLine)));
        return n;
    }

    /// <summary>Most recent notifications (newest first), one line each; expandable; "Clear" empties the in-memory log.</summary>
    public static IslandRequest History(System.Collections.Generic.IReadOnlyList<HistoryItem> recent, int total, Action clear)
    {
        if (recent.Count == 0)
            return new IslandRequest(IslandKind.History, 1, "history:0", 5, "Notifications", "No notifications yet", Glyph: "\uE8BD");
        var lines = new System.Collections.Generic.List<string>();
        foreach (var h in recent)
        {
            string text = string.IsNullOrWhiteSpace(h.Message) ? h.Title : $"{h.Title} \u2013 {h.Message}";
            lines.Add($"{Formatters.Time(h.At)}  {Formatters.Truncate(text.Replace("\r", "").Replace("\n", " "), 80)}");
        }
        return new IslandRequest(IslandKind.History, 1, $"history:{total}:{recent[0].At.Ticks}", 8, "Notifications",
            $"{total} recent", Glyph: "\uE8BD", Body: string.Join("\n", lines), Action1: "Clear", OnAction1: clear, Expandable: recent.Count > 2);
    }

    public static IslandRequest Disabled(IslandKind kind, string name) =>
        new(kind, 2, "off:" + kind, 4, $"{name} is turned off", "Enable it in Settings", Glyph: "\uE713");
}

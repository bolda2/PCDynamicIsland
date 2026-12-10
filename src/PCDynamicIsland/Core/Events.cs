using System;
using System.Windows.Media;

namespace PCDynamicIsland.Core;

public enum IslandKind { Track, Volume, Notification, Device, Battery, Network, Weather, Clipboard, Focus, SystemStats, History, MouseBattery, HeadsetBattery, GpuStats, Brightness, Launcher, Update, Calendar, Shelf, Timer, Football, Thermal, Discord, Summary, Control }

public enum MediaSource { Spotify, YouTubeMusic, Vlc, Chrome, Brave, Other }

/// <summary>
/// A request for the island to expand. Higher Priority wins; identical Keys within 1.5 s are dropped.
/// Widget cards (Battery/Network/Weather/Clipboard/Focus) additionally use Body, Progress (0..1, -1 = none),
/// up to two action buttons, an optional accent Tint for the progress bar and an emoji glyph flag.
/// IconKey (optional, e.g. "wx:rain:day") asks the island to draw a coloured vector icon instead of the Glyph text.
/// </summary>
public sealed record IslandRequest(
    IslandKind Kind, int Priority, string Key, double Seconds,
    string Title = "", string Subtitle = "", double Level = 0, bool Muted = false, string Glyph = "",
    string Body = "", double Progress = -1, string Action1 = "", string Action2 = "",
    Action? OnAction1 = null, Action? OnAction2 = null, bool Expandable = false,
    bool EmojiGlyph = false, Color? Tint = null, string IconKey = "", SpeedPair? Speeds = null, FxSpec? Fx = null, MatchView? Match = null, VoiceRoom? Voice = null, DaySummary? Summary = null,
    IslandShape Shape = IslandShape.Auto, string Motion = "", ControlState? Control = null, RainMap? Rain = null,
    bool Tall = false, bool Rtl = false,           // Tall: the whole body shows (a summary); Rtl: it reads right to left
    CheckCard? Check = null,                         // a card of check-up rows (the weekly doctor, why a game crashed)
    Views.CannonShow? Cannon = null,                 // the iftar cannon, drawn under the text
    GardenData? Garden = null, LinkShow? Link = null,   // the focus garden and the link check: cards drawn whole
    double[]? Spark = null,                          // the network card's trail: the last download speeds, drawn as a small line at the bottom right
    bool Warn = false,                               // a warning mark just after the end of the bar (a critical battery)
    string Chip = "");                               // the app a notice came from (a small tag under the text, with the time on the title line)

/// <summary>Morphing UI: a card (default), a circle (a level with a ring: volume, brightness) or a small card (a short glance).</summary>
public enum IslandShape { Auto, Circle, Mini }

public enum FxKind { Rain, Snow, Storm, Sun, Night, Cloud, Fog, Charge, Thermal, Football, Goal, Earbuds }

/// <summary>Live animation of a card. Charge: A = fraction 0..1. Thermal: A = CPU °C (NaN = unknown), B = GPU °C, C = load 0..1.
/// Football / Goal: Home / Away colours (ARGB) and initials; Live = pulsing live dot.</summary>
public sealed record FxSpec(FxKind Kind, double A = 0, double B = 0, double C = 0,
    uint HomeArgb = 0, uint AwayArgb = 0, string HomeTag = "", string AwayTag = "", bool Live = false,
    uint LeagueArgb = 0, int Style = 0);

/// <summary>Download / upload readout of the network card (value and unit separate; the window draws coloured arrows next to them).</summary>
public sealed record SpeedPair(string DownValue, string DownUnit, string UpValue, string UpUnit);

public sealed record VolumeChanged(double Level, bool Muted, string Device);
/// <summary>Kind: "default" (default output changed), "connected", "disconnected".</summary>
/// <summary>Audio output connected / disconnected / became default. <paramref name="Headphones"/> = it looks like headphones or earbuds.</summary>
public sealed record DeviceChanged(string Device, string Kind, bool Headphones = false);
/// <summary>Settings asked to forget what Island IQ learned.</summary>
public sealed record IQResetRequested;

public sealed record NotificationPosted(string Title, string Message, string Source, double Seconds, string AppId = "");
/// <summary>Ask the reminder module to schedule a reminder from free text such as "10m stretch" or "14:30 stand-up".</summary>
public sealed record ReminderRequested(string Input);
public sealed record MediaUpdated(MediaInfo Info);
public sealed record TrackStarted(MediaInfo Info);
/// <summary>Published by media providers (GSMTC, VLC...). The MediaArbiter picks the active one and emits MediaUpdated.</summary>
public sealed record MediaSourceUpdate(string Provider, MediaInfo Info, bool TrackChanged);

public sealed record BatterySnapshot(bool HasBattery, int Percent, bool PluggedIn, bool Charging, TimeSpan? Remaining);
/// <summary>Reason: update | plugged | unplugged | low | critical.</summary>
public sealed record BatteryChanged(BatterySnapshot Snapshot, string Reason);
public sealed record NetworkStatusChanged(bool Online, string Name, string Kind);
public sealed record NetworkSpeed(double DownBytesPerSec, double UpBytesPerSec, bool Online, string Name, string Kind);
public sealed record WeatherSnapshot(double TempC, string Condition, string Icon, string Place, DateTime FetchedUtc, bool IsDay, int Code = -1,
    double? FeelsC = null, int? Humidity = null, double? WindKmh = null, double? TonightMinC = null, double? DayMaxC = null);
public sealed record WeatherUpdated(WeatherSnapshot? Snapshot, string Error);
/// <summary>The sky changed (rain, a storm or dust started or ended, or rain is coming).</summary>
public sealed record SkyChanged(SkyNow? Before, SkyNow Now);
/// <summary>A heat wave or a cold night/day ahead.</summary>
public sealed record TempAlertDue(string Title, string Subtitle, bool Hot);
public sealed record ClipboardCopied(string Text);
/// <summary>CPU percent is null until two samples exist. Published once per second ONLY while the System widget is on screen.</summary>
public sealed record SystemStatsChanged(double? CpuPercent, double RamPercent, ulong RamUsedBytes, ulong RamTotalBytes);
/// <summary>Microphone / camera in use (names of the apps, joined with " - ", empty when idle).</summary>
public sealed record PrivacyChanged(bool MicInUse, bool CameraInUse, string MicApp, string CameraApp);
/// <summary>Reason: tick | started | paused | resumed | reset | completed.</summary>
public sealed record FocusTick(FocusSnapshot Snapshot, string Reason);
/// <summary>Current state of every known wireless device of one kind (mouse / headphones). Published only when something changed.</summary>
public sealed record DeviceBatteriesChanged(DeviceKind Kind, System.Collections.Generic.IReadOnlyList<DeviceBatteryReading> Devices);
/// <summary>Low battery / connected / disconnected for one device (already de-duplicated by <see cref="DeviceBatteryTracker"/>).</summary>
public sealed record DeviceBatteryAlerted(DeviceBatteryAlert Alert);
/// <summary>GPU load / memory for the GPU widget. Published once per second ONLY while the GPU card is on screen. Null = not reported.</summary>
/// <summary>Result of a DDC/CI brightness read or change. Percent null = no monitor answered (not supported).</summary>
public sealed record BrightnessChanged(int? Percent, string Monitor);
public sealed record GpuStatsChanged(string Name, double? LoadPercent, ulong? VramUsedBytes, ulong? VramTotalBytes);
/// <summary>Result of an update check (Available = false and Error empty means "up to date").</summary>
/// <summary>Non-empty message while an update check/download runs; empty when it ended.</summary>
public sealed record UpdateRequested();
public sealed record PerfRequested();
/// <summary>New adaptive decision (reduce effects / dim) from the adaptive engine.</summary>
public sealed record AdaptiveChanged(AdaptiveDecision Decision);
public sealed record UpdateProgress(string Message);
/// <summary>The update script is staged; the app must exit now so it can be replaced.</summary>
public sealed record UpdateInstalling(string Tag);
public sealed record UpdateStatusChanged(bool Available, string Version, string Notes, string DownloadUrl, string Error);
/// <summary>Reported by the Brave extension bridge (see BraveBridgeModule).</summary>
public sealed record BraveBridgeState(bool Connected, string Detail);
/// <summary>Which widget card (if any) the island currently shows. Modules use it to sample only on demand.</summary>
public sealed record WidgetVisibility(IslandKind? Kind);

public sealed class MediaInfo
{
    public static readonly MediaInfo Idle = new();

    public bool HasSession { get; init; }
    public string Key { get; init; } = "";
    public string Title { get; init; } = "";
    public string Artist { get; init; } = "";
    public string Status { get; init; } = "";
    public bool IsPlaying { get; init; }
    public TimeSpan Duration { get; init; }
    public TimeSpan BasePosition { get; init; }
    public DateTime SnapshotUtc { get; init; } = DateTime.UtcNow;
    public double Rate { get; init; } = 1.0;
    public MediaSource Source { get; init; } = MediaSource.Other;
    public string SourceName { get; init; } = "";
    public ImageSource? Art { get; init; }
    public Color? Accent { get; init; }
    public bool CanPlayPause { get; init; }
    public bool CanNext { get; init; }
    public bool CanPrev { get; init; }
    public bool CanSeek { get; init; }

    public TimeSpan PositionNow
    {
        get
        {
            var p = BasePosition;
            if (IsPlaying)
                p += TimeSpan.FromSeconds(Math.Max(0, (DateTime.UtcNow - SnapshotUtc).TotalSeconds * Rate));
            if (p < TimeSpan.Zero) p = TimeSpan.Zero;
            if (Duration > TimeSpan.Zero && p > Duration) p = Duration;
            return p;
        }
    }
}

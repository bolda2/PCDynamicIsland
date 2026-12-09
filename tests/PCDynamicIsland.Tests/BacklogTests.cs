using System.Collections.Generic;
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using PCDynamicIsland.Core;
using Xunit;

namespace PCDynamicIsland.Tests;

// Pure-logic tests for the backlog features (profiles, launcher, brightness, updates, GPU, Brave bridge, adaptive, tray, weather icons).
// No WPF / WinRT / network / registry access, so this file is also compiled by tools/logic-check on Linux.

public class ProfileTests
{
    private static string Temp() => Path.Combine(Path.GetTempPath(), "pcdi-test-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void ApplyOnlyChangesKeysInTheProfileAndReportsTheCount()
    {
        var s = new AppSettings { FilePath = Path.Combine(Temp(), "s.json") };
        int n = ProfileLogic.Apply(s, "{\"ShowVisualizer\": false, \"AnimationSpeed\": 1.3}");
        Assert.Equal(2, n);
        Assert.False(s.ShowVisualizer);
        Assert.Equal(1.3, s.AnimationSpeed, 3);
        Assert.True(s.SmartExpansion);                    // untouched
        Assert.Equal(0, ProfileLogic.Apply(s, "{\"ShowVisualizer\": false}"));   // already that value
    }

    [Fact]
    public void ExcludedAndUnknownAndInvalidKeysAreIgnored()
    {
        var s = new AppSettings { FilePath = Path.Combine(Temp(), "s.json"), StartWithWindows = true };
        int n = ProfileLogic.Apply(s, "{\"StartWithWindows\": false, \"WeatherWidget\": true, \"ClipboardPreview\": true, \"UpdateRepo\": \"evil/repo\", \"Nope\": 1, \"BatteryLowPercent\": \"abc\"}");
        Assert.Equal(0, n);
        Assert.True(s.StartWithWindows);
        Assert.False(s.WeatherWidget);
        Assert.False(s.ClipboardPreview);
        Assert.Equal(AppSettings.DefaultUpdateRepo, s.UpdateRepo);
        Assert.Equal(0, ProfileLogic.Apply(s, "not json"));
        Assert.Equal(0, ProfileLogic.Apply(s, "[1,2]"));
    }

    [Fact]
    public void CaptureThenApplyRoundTripsAndNeverContainsSecrets()
    {
        var a = new AppSettings { FilePath = Path.Combine(Temp(), "a.json"), ShowVisualizer = false, MouseLowPercent = 33 };
        a.VlcSecret = "hunter2"; a.BraveToken = "tok123";
        string json = ProfileLogic.Capture(a);
        Assert.False(json.Contains("hunter2"));
        Assert.False(json.Contains("tok123"));
        Assert.False(json.Contains("VlcPasswordProtected"));
        Assert.False(json.Contains("BraveTokenProtected"));
        Assert.False(json.Contains("LauncherItems"));
        var b = new AppSettings { FilePath = Path.Combine(Temp(), "b.json") };
        ProfileLogic.Apply(b, json);
        Assert.False(b.ShowVisualizer);
        Assert.Equal(33, b.MouseLowPercent);
    }

    [Fact]
    public void BuiltInPresetsNeverEnableNetworkOrPrivateDataFeatures()
    {
        foreach (var name in ProfileLogic.BuiltInNames)
        {
            var s = new AppSettings { FilePath = Path.Combine(Temp(), "p.json") };
            ProfileLogic.Apply(s, ProfileLogic.BuiltIn(name));
            Assert.False(s.WeatherWidget, name);
            Assert.False(s.ClipboardPreview, name);
            Assert.False(s.WindowsNotifications, name);
            Assert.False(s.BraveBridgeEnabled, name);
            Assert.Equal(AppSettings.DefaultUpdateRepo, s.UpdateRepo);
        }
        var g = new AppSettings { FilePath = Path.Combine(Temp(), "g.json") };
        ProfileLogic.Apply(g, ProfileLogic.BuiltIn(ProfileLogic.GamingProfile));
        Assert.False(g.ShowVisualizer);
        Assert.False(g.VolumeNotifications);
        Assert.True(g.HideInFullscreen);
    }

    [Fact]
    public void SafeNameStripsPathTricksAndLimitsLength()
    {
        Assert.Equal("etc", ProfileLogic.SafeName("../..\\etc"));
        Assert.Equal("My profile 1", ProfileLogic.SafeName("  My profile 1  "));
        Assert.Equal("", ProfileLogic.SafeName("***"));
        Assert.Equal(40, ProfileLogic.SafeName(new string('a', 100)).Length);
    }

    [Fact]
    public void StoreSavesListsSwitchesAndProtectsBuiltIns()
    {
        string dir = Temp();
        var store = new ProfileStore(dir);
        var s = new AppSettings { FilePath = Path.Combine(dir, "s.json"), ShowVisualizer = false };
        Assert.False(store.Save("Gaming", s));            // built-in name
        Assert.False(store.Save("???", s));
        Assert.True(store.Save("Quiet", s));
        Assert.True(store.List().Contains("Quiet"));
        Assert.True(store.List().Contains("Work"));
        s.ShowVisualizer = true;
        Assert.True(store.Switch("Quiet", s));
        Assert.False(s.ShowVisualizer);
        Assert.Equal("Quiet", s.ActiveProfile);
        Assert.False(store.Switch("Missing", s));
        Assert.True(store.Switch("Battery saver", s));
        Assert.Equal("Battery saver", s.ActiveProfile);
        Assert.True(store.Delete("Quiet"));
        Assert.False(store.Delete("Work"));
        Assert.False(store.List().Contains("Quiet"));
    }
}

public class LauncherTests
{
    private static bool Yes(string p) => true;

    [Fact]
    public void ValidationRejectsBadItems()
    {
        Assert.Equal("Give the app a name.", LauncherLogic.Validate(new LauncherItem { Name = " ", Path = "C:\\a.exe" }, Yes));
        Assert.Equal("Choose the app file.", LauncherLogic.Validate(new LauncherItem { Name = "A", Path = "" }, Yes));
        Assert.Contains("Only .exe", LauncherLogic.Validate(new LauncherItem { Name = "A", Path = "C:\\a.ps1" }, Yes)!);
        Assert.Contains("does not exist", LauncherLogic.Validate(new LauncherItem { Name = "A", Path = "C:\\a.exe" }, _ => false)!);
        Assert.Contains("line breaks", LauncherLogic.Validate(new LauncherItem { Name = "A", Path = "C:\\a.exe", Arguments = "x\r\ny" }, Yes)!);
        Assert.Null(LauncherLogic.Validate(new LauncherItem { Name = "A", Path = "\"C:\\Program Files\\a.exe\"", Arguments = "--x" }, Yes));
    }

    [Fact]
    public void AddReplacesSameNameRespectsLimitAndRemoveWorks()
    {
        var list = new System.Collections.Generic.List<LauncherItem>();
        Assert.Null(LauncherLogic.Add(list, new LauncherItem { Name = "Steam", Path = "C:\\steam.exe" }, Yes));
        Assert.Null(LauncherLogic.Add(list, new LauncherItem { Name = "steam", Path = "D:\\steam.exe" }, Yes));
        Assert.Equal(1, list.Count);
        Assert.Equal("D:\\steam.exe", list[0].Path);
        for (int i = 0; i < 20; i++) LauncherLogic.Add(list, new LauncherItem { Name = "App" + i, Path = "C:\\a" + i + ".exe" }, Yes);
        Assert.Equal(LauncherLogic.MaxItems, list.Count);
        Assert.Contains("At most", LauncherLogic.Add(list, new LauncherItem { Name = "Extra", Path = "C:\\x.exe" }, Yes)!);
        Assert.True(LauncherLogic.Remove(list, "STEAM"));
        Assert.False(LauncherLogic.Remove(list, "STEAM"));
        Assert.NotNull(LauncherLogic.Find(list, " app3 "));
    }

    [Fact]
    public void CycleWrapsAndHandlesEmpty()
    {
        Assert.Equal(0, LauncherLogic.Cycle(2, 3, 1));
        Assert.Equal(2, LauncherLogic.Cycle(0, 3, -1));
        Assert.Equal(0, LauncherLogic.Cycle(5, 0, 1));
    }

    [Fact]
    public void StartInfoUsesShellExecuteWithTheConfiguredPathOnly()
    {
        var psi = LauncherLogic.StartInfo(new LauncherItem { Name = "A", Path = "\"C:\\Tools\\a.exe\"", Arguments = "--fast" });
        Assert.Equal("C:\\Tools\\a.exe", psi.FileName);
        Assert.Equal("--fast", psi.Arguments);
        Assert.True(psi.UseShellExecute);
    }
}

public class BrightnessTests
{
    [Fact]
    public void PercentConversionHandlesAnyMonitorRange()
    {
        Assert.Equal(50, BrightnessLogic.ToPercent(50, 0, 100));
        Assert.Equal(50, BrightnessLogic.ToPercent(128, 0, 255));
        Assert.Equal(100, BrightnessLogic.ToPercent(255, 0, 255));
        Assert.Equal(0, BrightnessLogic.ToPercent(10, 10, 90));
        Assert.Equal(0, BrightnessLogic.ToPercent(5, 5, 5));
        Assert.Equal(255u, BrightnessLogic.FromPercent(100, 0, 255));
        Assert.Equal(50u, BrightnessLogic.FromPercent(50, 0, 100));
        Assert.Equal(10u, BrightnessLogic.FromPercent(-5, 10, 90));
        Assert.Equal(90u, BrightnessLogic.FromPercent(500, 10, 90));
    }

    [Fact]
    public void StepSnapsToTheGridAndClamps()
    {
        Assert.Equal(40, BrightnessLogic.Step(35, +1, 10));
        Assert.Equal(30, BrightnessLogic.Step(35, -1, 10));
        Assert.Equal(50, BrightnessLogic.Step(40, +1, 10));
        Assert.Equal(30, BrightnessLogic.Step(40, -1, 10));
        Assert.Equal(100, BrightnessLogic.Step(95, +1, 10));
        Assert.Equal(0, BrightnessLogic.Step(5, -1, 10));
        Assert.Equal(0, BrightnessLogic.Step(0, -1, 10));
    }
}

public class UpdateTests
{
    [Fact]
    public void SemVerParsesAndOrders()
    {
        Assert.True(SemVer.TryParse("v1.2.3", out var a));
        Assert.True(SemVer.TryParse("1.10.0", out var b));
        Assert.True(SemVer.TryParse("1.2.3-beta.2", out var c));
        Assert.True(SemVer.TryParse("1.2", out var d));
        Assert.False(SemVer.TryParse("latest", out _));
        Assert.False(SemVer.TryParse("", out _));
        Assert.True(b.CompareTo(a) > 0);
        Assert.True(a.CompareTo(c) > 0);          // release > its own pre-release
        Assert.True(d.CompareTo(a) < 0);
        Assert.Equal("1.2.3-beta.2", c.ToString());
        Assert.True(SemVer.TryParse("1.2.3-beta.10", out var e));
        Assert.True(e.CompareTo(c) > 0);          // numeric pre-release identifiers compare as numbers
    }

    private const string Release = @"{""tag_name"":""v0.3.0"",""draft"":false,""prerelease"":false,""html_url"":""https://github.com/o/r/releases/tag/v0.3.0"",""body"":""notes"",
      ""assets"":[
        {""name"":""PCDynamicIsland-source.zip"",""browser_download_url"":""https://github.com/o/r/releases/download/v0.3.0/PCDynamicIsland-source.zip""},
        {""name"":""PCDynamicIsland-0.3.0-win-x64.zip"",""browser_download_url"":""https://github.com/o/r/releases/download/v0.3.0/PCDynamicIsland-0.3.0-win-x64.zip"",""digest"":""sha256:AABBCCDDEEFF00112233445566778899AABBCCDDEEFF00112233445566778899""},
        {""name"":""PCDynamicIsland-0.3.0-win-x64.zip.sha256"",""browser_download_url"":""https://github.com/o/r/releases/download/v0.3.0/x.sha256""}]}";

    [Fact]
    public void LatestReleaseSelectsTheWindowsZipAndItsChecksum()
    {
        var r = UpdateLogic.ParseLatest(Release, false)!;
        Assert.Equal("PCDynamicIsland-0.3.0-win-x64.zip", r.ZipName);
        Assert.Equal("aabbccddeeff00112233445566778899aabbccddeeff00112233445566778899", r.Sha256);
        Assert.Contains("x.sha256", r.Sha256Url);
        Assert.True(UpdateLogic.IsNewer(r, "0.2.0"));
        Assert.False(UpdateLogic.IsNewer(r, "0.3.0"));
        Assert.False(UpdateLogic.IsNewer(r, "1.0.0"));
        Assert.False(UpdateLogic.IsNewer(null, "0.2.0"));
    }

    [Fact]
    public void DraftsPrereleasesAndUntrustedHostsAreSkipped()
    {
        string pre = Release.Replace("\"prerelease\":false", "\"prerelease\":true");
        Assert.Null(UpdateLogic.ParseLatest(pre, false));
        Assert.NotNull(UpdateLogic.ParseLatest(pre, true));
        Assert.Null(UpdateLogic.ParseLatest(Release.Replace("\"draft\":false", "\"draft\":true"), true));
        Assert.Null(UpdateLogic.ParseLatest(Release.Replace("https://github.com/o/r/releases/download", "https://evil.example.com/dl"), false));
        Assert.Null(UpdateLogic.ParseLatest("{}", false));
        Assert.Null(UpdateLogic.ParseLatest("nope", false));
    }

    [Fact]
    public void ArrayOfReleasesPicksTheNewestStable()
    {
        string json = "[" + Release.Replace("v0.3.0", "v0.2.5").Replace("0.3.0", "0.2.5") + "," + Release + "]";
        Assert.Equal("v0.3.0", UpdateLogic.ParseLatest(json, false)!.Tag);
    }

    [Fact]
    public void RepoAndUrlValidation()
    {
        Assert.True(UpdateLogic.IsValidRepo("owner/repo-name.x"));
        Assert.False(UpdateLogic.IsValidRepo("owner"));
        Assert.False(UpdateLogic.IsValidRepo("../x/y"));
        Assert.False(UpdateLogic.IsValidRepo("a/b/c"));
        Assert.False(UpdateLogic.IsValidRepo(null));
        Assert.True(UpdateLogic.IsTrustedUrl("https://objects.githubusercontent.com/x"));
        Assert.True(UpdateLogic.IsTrustedUrl("https://github.com/o/r/releases/download/a.zip"));
        Assert.False(UpdateLogic.IsTrustedUrl("http://github.com/x"));
        Assert.False(UpdateLogic.IsTrustedUrl("https://github.com.evil.com/x"));
        Assert.False(UpdateLogic.IsTrustedUrl("https://notgithub.com/x"));
        Assert.Equal("https://api.github.com/repos/o/r/releases/latest", UpdateLogic.LatestUrl(" o/r ", false));
    }

    [Fact]
    public void ChecksumTextAndSchedule()
    {
        Assert.Equal("abababababababababababababababababababababababababababababababab",
            UpdateLogic.ParseSha256("ABABABABABABABABABABABABABABABABABABABABABABABABABABABABABABABAB  file.zip"));
        Assert.Null(UpdateLogic.ParseSha256("short"));
        var now = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc);
        Assert.True(UpdateLogic.IsCheckDue(null, now, 24));
        Assert.False(UpdateLogic.IsCheckDue(now.AddHours(-2), now, 24));
        Assert.True(UpdateLogic.IsCheckDue(now.AddHours(-25), now, 24));
        Assert.False(UpdateLogic.IsCheckDue(now.AddMinutes(-30), now, 0));   // never more often than hourly
    }

    [Fact]
    public void UpdateScriptQuotesPathsAndRejectsUnsafeInput()
    {
        var s = UpdateLogic.BuildUpdateScript(1234, "C:\\Temp\\O'Brien\\u.zip", "C:\\Apps\\PCDI", "PCDynamicIsland.exe", "C:\\Temp\\log.txt")!;
        Assert.Contains("'C:\\Temp\\O''Brien\\u.zip'", s);
        Assert.Contains("Wait-Process -Id 1234", s);
        Assert.Contains("Expand-Archive", s);
        Assert.Null(UpdateLogic.BuildUpdateScript(1, "C:\\a\n.zip", "C:\\Apps", "a.exe", "C:\\l.txt"));
        Assert.Null(UpdateLogic.BuildUpdateScript(1, "C:\\a.zip", "C:\\Apps", "..\\a.exe", "C:\\l.txt"));
        Assert.Null(UpdateLogic.BuildUpdateScript(1, "", "C:\\Apps", "a.exe", "C:\\l.txt"));
    }
}

public class GpuStatsTests
{
    [Fact]
    public void LoadSumsPerEngineTypeThenTakesTheBusiestType()
    {
        var samples = new (string, double)[]
        {
            ("pid_10_luid_0x00000000_0x0000AAAA_phys_0_eng_0_engtype_3D", 30),
            ("pid_20_luid_0x00000000_0x0000AAAA_phys_0_eng_0_engtype_3D", 25),
            ("pid_10_luid_0x00000000_0x0000AAAA_phys_0_eng_1_engtype_Copy", 70),
            ("pid_30_luid_0x00000000_0x0000BBBB_phys_0_eng_0_engtype_3D", 5),
            ("garbage", 99)
        };
        var loads = GpuStatsLogic.AggregateLoad(samples);
        Assert.Equal(2, loads.Count);
        Assert.Equal(70.0, loads.First(l => l.Luid == "0x00000000_0x0000aaaa").LoadPercent, 1);
        Assert.Equal(5.0, loads.First(l => l.Luid == "0x00000000_0x0000bbbb").LoadPercent, 1);
    }

    [Fact]
    public void LoadIsClampedAndBadValuesIgnored()
    {
        var loads = GpuStatsLogic.AggregateLoad(new (string, double)[]
        {
            ("pid_1_luid_0x0_0x1_phys_0_eng_0_engtype_3D", 80), ("pid_2_luid_0x0_0x1_phys_0_eng_0_engtype_3D", 60),
            ("pid_3_luid_0x0_0x1_phys_0_eng_0_engtype_3D", double.NaN), ("pid_4_luid_0x0_0x1_phys_0_eng_0_engtype_3D", -5)
        });
        Assert.Equal(100.0, Assert.Single(loads).LoadPercent, 1);
    }

    [Fact]
    public void AdapterSelectionPrefersTheOneUsingMostDedicatedMemory()
    {
        var loads = GpuStatsLogic.AggregateLoad(new (string, double)[]
        {
            ("pid_1_luid_0x0_0xA_phys_0_eng_0_engtype_3D", 10), ("pid_1_luid_0x0_0xB_phys_0_eng_0_engtype_3D", 40)
        });
        var mem = GpuStatsLogic.AggregateMemory(new (string, double)[]
        {
            ("luid_0x0_0xA_phys_0", 400_000_000), ("luid_0x0_0xB_phys_0", 2_000_000_000)
        });
        Assert.Equal("0x0_0xb", GpuStatsLogic.PickAdapter(loads, mem));
        Assert.Null(GpuStatsLogic.PickAdapter(Array.Empty<GpuStatsLogic.AdapterLoad>(), Array.Empty<GpuStatsLogic.AdapterMemory>()));
    }

    [Fact]
    public void VramTotalFromRegistryValuesOrNull()
    {
        Assert.Equal(6UL * 1024 * 1024 * 1024, GpuStatsLogic.ParseVramBytes(6L * 1024 * 1024 * 1024) ?? 0);
        Assert.Equal(6UL * 1024 * 1024 * 1024, GpuStatsLogic.ParseVramBytes(BitConverter.GetBytes(6UL * 1024 * 1024 * 1024)) ?? 0);
        Assert.Null(GpuStatsLogic.ParseVramBytes(0L));
        Assert.Null(GpuStatsLogic.ParseVramBytes("x"));
        Assert.Null(GpuStatsLogic.ParseVramBytes(null));
    }
}

public class BraveBridgeTests
{
    [Fact]
    public void TokenHostAndOriginChecks()
    {
        string t = BraveBridgeLogic.NewToken();
        Assert.Equal(48, t.Length);
        Assert.False(t == BraveBridgeLogic.NewToken());
        Assert.True(BraveBridgeLogic.TokenOk(t, t));
        Assert.False(BraveBridgeLogic.TokenOk(t + "x", t));
        Assert.False(BraveBridgeLogic.TokenOk("", t));
        Assert.False(BraveBridgeLogic.TokenOk(t, ""));
        Assert.Equal("abc", BraveBridgeLogic.BearerToken("Bearer abc"));
        Assert.Null(BraveBridgeLogic.BearerToken("Basic abc"));
        Assert.True(BraveBridgeLogic.HostOk("127.0.0.1:47831", 47831));
        Assert.True(BraveBridgeLogic.HostOk("localhost:47831", 47831));
        Assert.False(BraveBridgeLogic.HostOk("evil.com:47831", 47831));
        Assert.False(BraveBridgeLogic.HostOk("127.0.0.1:1", 47831));
        Assert.True(BraveBridgeLogic.OriginOk(null));
        Assert.True(BraveBridgeLogic.OriginOk("chrome-extension://abcdef"));
        Assert.False(BraveBridgeLogic.OriginOk("https://evil.com"));
    }

    [Fact]
    public void SiteClassificationDistinguishesYouTubeFromYouTubeMusic()
    {
        Assert.Equal("YouTube Music", BraveBridgeLogic.Classify("https://music.youtube.com/watch?v=1").Site);
        Assert.Equal("YouTube", BraveBridgeLogic.Classify("https://www.youtube.com/watch?v=1").Site);
        Assert.Equal("Spotify Web", BraveBridgeLogic.Classify("https://open.spotify.com/track/1").Site);
        Assert.Equal("Brave", BraveBridgeLogic.Classify("https://example.org/x").Site);
        Assert.Equal("Brave", BraveBridgeLogic.Classify("javascript:alert(1)").Site);
    }

    [Fact]
    public void MediaPayloadIsSanitised()
    {
        string json = "{\"tabId\":7,\"title\":\"Song\\nName\",\"artist\":\"Band\",\"url\":\"https://music.youtube.com/watch?v=1\",\"artwork\":\"http://insecure/x.jpg\",\"playing\":true,\"position\":12.5,\"duration\":200,\"canNext\":true}";
        var m = BraveBridgeLogic.ParseMedia(json)!;
        Assert.Equal("Song Name", m.Title);
        Assert.Equal("YouTube Music", m.Site);
        Assert.Equal("", m.ArtworkUrl);                  // only https artwork is accepted
        Assert.True(m.Playing);
        Assert.True(m.CanNext);
        Assert.False(m.CanPrev);
        Assert.Equal(12.5, m.PositionSeconds, 2);
        Assert.Null(BraveBridgeLogic.ParseMedia("{\"title\":\"\"}"));
        Assert.Null(BraveBridgeLogic.ParseMedia("[]"));
        Assert.Null(BraveBridgeLogic.ParseMedia("bad"));
        var long1 = BraveBridgeLogic.ParseMedia("{\"title\":\"" + new string('x', 5000) + "\"}")!;
        Assert.Equal(200, long1.Title.Length);
    }

    [Fact]
    public void CommandQueueOnlyAcceptsKnownCommandsAndDrainsOnce()
    {
        var q = new BraveCommandQueue();
        Assert.False(q.EnqueueSimple("format-c"));
        Assert.True(q.EnqueueSimple("next"));
        q.EnqueueSeek(30);
        q.EnqueueSeek(double.NaN);
        string reply = q.DrainAsReply();
        Assert.Contains("\"cmd\":\"next\"", reply);
        Assert.Contains("\"seconds\":30", reply);
        Assert.Equal("{\"commands\":[]}", q.DrainAsReply());
    }

    [Fact]
    public void StalenessWindow()
    {
        var now = DateTime.UtcNow;
        Assert.False(BraveBridgeLogic.IsStale(now.AddSeconds(-3), now));
        Assert.True(BraveBridgeLogic.IsStale(now.AddSeconds(-10), now));
    }

    [Fact]
    public void MiniHttpParsesARequestAndRejectsOversizedOrMalformedOnes()
    {
        string body = "{\"title\":\"x\"}";
        string raw = "POST /v1/media?x=1 HTTP/1.1\r\nHost: 127.0.0.1:47831\r\nAuthorization: Bearer tok\r\nContent-Length: " + body.Length + "\r\n\r\n" + body;
        var req = MiniHttp.ReadRequestAsync(new MemoryStream(Encoding.ASCII.GetBytes(raw)), CancellationToken.None).GetAwaiter().GetResult()!;
        Assert.Equal("POST", req.Method);
        Assert.Equal("/v1/media", req.Path);
        Assert.Equal("Bearer tok", req.Headers["authorization"]);
        Assert.Equal(body, req.Body);

        var big = "POST / HTTP/1.1\r\nContent-Length: 999999\r\n\r\n";
        Assert.Null(MiniHttp.ReadRequestAsync(new MemoryStream(Encoding.ASCII.GetBytes(big)), CancellationToken.None).GetAwaiter().GetResult());
        Assert.Null(MiniHttp.ReadRequestAsync(new MemoryStream(Encoding.ASCII.GetBytes("GARBAGE\r\n\r\n")), CancellationToken.None).GetAwaiter().GetResult());
        Assert.Null(MiniHttp.ReadRequestAsync(new MemoryStream(Encoding.ASCII.GetBytes("POST / HTTP/1.1\r\nHost: a")), CancellationToken.None).GetAwaiter().GetResult());
        var hugeHeader = "GET / HTTP/1.1\r\nX: " + new string('a', 20000) + "\r\n\r\n";
        Assert.Null(MiniHttp.ReadRequestAsync(new MemoryStream(Encoding.ASCII.GetBytes(hugeHeader)), CancellationToken.None).GetAwaiter().GetResult());
    }

    [Fact]
    public void MiniHttpResponseHasNoCorsHeader()
    {
        var ms = new MemoryStream();
        MiniHttp.WriteResponseAsync(ms, 200, "{}", CancellationToken.None).GetAwaiter().GetResult();
        string text = Encoding.UTF8.GetString(ms.ToArray());
        Assert.Contains("HTTP/1.1 200 OK", text);
        Assert.Contains("Content-Length: 2", text);
        Assert.False(text.Contains("Access-Control-Allow-Origin"));
    }
}

public class AdaptiveEngineTests
{
    private static AdaptiveInputs In(BatterySnapshot? b = null, bool saver = false, int idleMin = 0, int hour = 12, bool enabled = true) =>
        new(enabled, b, 30, true, saver, true, 5, TimeSpan.FromMinutes(idleMin), true, 23, 7, new DateTime(2026, 1, 1, hour, 0, 0));

    [Fact]
    public void NightWindowWrapsPastMidnight()
    {
        Assert.True(AdaptivePolicy.IsNight(23, 23, 7));
        Assert.True(AdaptivePolicy.IsNight(2, 23, 7));
        Assert.False(AdaptivePolicy.IsNight(7, 23, 7));
        Assert.False(AdaptivePolicy.IsNight(12, 23, 7));
        Assert.True(AdaptivePolicy.IsNight(13, 12, 14));
        Assert.False(AdaptivePolicy.IsNight(5, 8, 8));
    }

    [Fact]
    public void EachSignalAloneTriggersTheRightEffect()
    {
        Assert.False(AdaptivePolicy.Evaluate(In()).ReduceEffects);
        var lowBat = new BatterySnapshot(true, 20, false, false, null);
        Assert.True(AdaptivePolicy.Evaluate(In(b: lowBat)).ReduceEffects);
        Assert.False(AdaptivePolicy.Evaluate(In(b: lowBat with { PluggedIn = true })).ReduceEffects);
        Assert.True(AdaptivePolicy.Evaluate(In(saver: true)).ReduceEffects);
        Assert.True(AdaptivePolicy.Evaluate(In(idleMin: 6)).ReduceEffects);
        Assert.False(AdaptivePolicy.Evaluate(In(idleMin: 4)).ReduceEffects);
        var night = AdaptivePolicy.Evaluate(In(hour: 1));
        Assert.False(night.ReduceEffects);
        Assert.Equal(AdaptivePolicy.NightDim, night.Dim, 3);
        Assert.Contains("night", night.Reason);
    }

    [Fact]
    public void DisabledEngineDoesNothingAndSignalsCombine()
    {
        Assert.Equal(AdaptiveDecision.None, AdaptivePolicy.Evaluate(In(saver: true, idleMin: 60, hour: 2, enabled: false)));
        var all = AdaptivePolicy.Evaluate(In(saver: true, idleMin: 60, hour: 2));
        Assert.True(all.ReduceEffects);
        Assert.Equal(AdaptivePolicy.NightDim, all.Dim, 3);
        Assert.Contains("Battery Saver", all.Reason);
        Assert.Contains("no input", all.Reason);
    }
}

public class TrayStateTests
{
    private static BatterySnapshot Bat(int pct, bool plugged = false) => new(true, pct, plugged, plugged, null);

    [Fact]
    public void MostUrgentStateWins()
    {
        Assert.Equal(TrayState.Hidden, TrayStateLogic.Resolve(true, Bat(5), 20, true, true));
        Assert.Equal(TrayState.Critical, TrayStateLogic.Resolve(false, Bat(8), 20, false, true));
        Assert.Equal(TrayState.Warning, TrayStateLogic.Resolve(false, Bat(15), 20, false, true));
        Assert.Equal(TrayState.Warning, TrayStateLogic.Resolve(false, Bat(80), 20, true, true));       // low wireless device
        Assert.Equal(TrayState.Playing, TrayStateLogic.Resolve(false, Bat(80), 20, false, true));
        Assert.Equal(TrayState.Normal, TrayStateLogic.Resolve(false, null, 20, false, false));
        Assert.Equal(TrayState.Normal, TrayStateLogic.Resolve(false, Bat(5, plugged: true), 20, false, false));
    }

    [Fact]
    public void EveryStateHasADistinctColourAndTooltip()
    {
        var colours = Enum.GetValues<TrayState>().Select(TrayStateLogic.Argb).Distinct().Count();
        Assert.Equal(5, colours);
        Assert.Contains("battery", TrayStateLogic.Tooltip(TrayState.Critical));
    }
}

public class WeatherIconTests
{
    [Fact]
    public void CodesMapToIconKeys()
    {
        Assert.Equal("wx:sun", WeatherCodes.IconKey(0, true));
        Assert.Equal("wx:moon", WeatherCodes.IconKey(0, false));
        Assert.Equal("wx:partly-day", WeatherCodes.IconKey(2, true));
        Assert.Equal("wx:partly-night", WeatherCodes.IconKey(2, false));
        Assert.Equal("wx:cloud", WeatherCodes.IconKey(3, true));
        Assert.Equal("wx:fog", WeatherCodes.IconKey(45, true));
        Assert.Equal("wx:rain", WeatherCodes.IconKey(63, true));
        Assert.Equal("wx:rain", WeatherCodes.IconKey(81, true));
        Assert.Equal("wx:snow", WeatherCodes.IconKey(73, true));
        Assert.Equal("wx:storm", WeatherCodes.IconKey(95, true));
        Assert.Equal("wx:cloud", WeatherCodes.IconKey(1234, true));
    }

    [Fact]
    public void WeatherCardUsesColouredIconOnlyWhenEnabledAndCodeKnown()
    {
        var w = new WeatherSnapshot(12, "Rain", "x", "Cairo", DateTime.UtcNow, true, 63);
        Assert.Equal("wx:rain", WidgetCards.Weather(w, "", false, true).IconKey);
        Assert.Equal("", WidgetCards.Weather(w, "", false, false).IconKey);
        Assert.Equal("", WidgetCards.Weather(w with { Code = -1 }, "", false, true).IconKey);
    }
}


public class GpuCardTests
{
    [Fact]
    public void CardShowsLoadAndVramWhenReportedAndSaysSoWhenNot()
    {
        var c = WidgetCards.Gpu(new GpuStatsChanged("RX 5600 XT", 42.4, 2UL << 30, 6UL << 30));
        Assert.Equal(IslandKind.GpuStats, c.Kind);
        Assert.True(c.Title.StartsWith("GPU 42%"));
        Assert.Equal(0.424, c.Progress, 3);
        var n = WidgetCards.Gpu(new GpuStatsChanged("X", null, null, null));
        Assert.True(n.Title.Contains("--%"));
        Assert.True(n.Subtitle.Contains("not reported"));
        Assert.True(WidgetCards.GpuMeasuring(true).Title.Contains("unavailable"));
    }
}


public class BrightnessCardTests
{
    [Fact]
    public void CardHasStepButtonsOnlyWhenAMonitorAnswered()
    {
        int down = 0, up = 0;
        var c = WidgetCards.Brightness(60, "DELL", false, () => down++, () => up++);
        Assert.Equal("Brightness 60%", c.Title);
        c.OnAction1!(); c.OnAction2!(); c.OnAction2!();
        Assert.Equal(1, down); Assert.Equal(2, up);
        var na = WidgetCards.Brightness(null, "", true, () => { }, () => { });
        Assert.True(na.Title.Contains("not supported"));
        Assert.True(na.Action1.Length == 0);
    }
}


public class AutoProfileSwitcherTests
{
    private static BatterySnapshot Bat(int pct, bool plugged) => new(true, pct, plugged, false, null);
    private static AutoProfileInputs In(bool en, bool fs, BatterySnapshot? b, string active = "Work") => new(en, fs, b, 30, active);

    [Fact]
    public void DisabledNeverSwitches()
    {
        var s = new AutoProfileSwitcher();
        Assert.Null(s.Evaluate(In(false, true, Bat(5, false))));
    }

    [Fact]
    public void FullscreenSwitchesToGamingSavesRestorePointOnceAndRestoresAfterwards()
    {
        var s = new AutoProfileSwitcher();
        var a = s.Evaluate(In(true, true, null));
        Assert.Equal("Gaming", a!.Target); Assert.True(a.SaveRestorePoint); Assert.False(a.IsRestore); Assert.Equal("Work", a.PriorActive);
        Assert.Null(s.Evaluate(In(true, true, null, "Gaming")));
        var r = s.Evaluate(In(true, false, null, "Gaming"));
        Assert.Equal(AutoProfileSwitcher.RestorePoint, r!.Target); Assert.True(r.IsRestore); Assert.Equal("Work", r.PriorActive);
        Assert.Null(s.Evaluate(In(true, false, null)));
    }

    [Fact]
    public void LowBatterySwitchesWithHysteresisAndPluggedInEndsIt()
    {
        var s = new AutoProfileSwitcher();
        Assert.Null(s.Evaluate(In(true, false, Bat(60, false))));
        Assert.Equal("Battery saver", s.Evaluate(In(true, false, Bat(30, false)))!.Target);
        Assert.Null(s.Evaluate(In(true, false, Bat(34, false), "Battery saver")));      // still inside the hysteresis band
        Assert.True(s.Evaluate(In(true, false, Bat(36, false), "Battery saver"))!.IsRestore);
        Assert.NotNull(s.Evaluate(In(true, false, Bat(10, false))));
        Assert.True(s.Evaluate(In(true, false, Bat(10, true), "Battery saver"))!.IsRestore);
    }

    [Fact]
    public void GamingBeatsBatterySaverAndRestorePointIsKeptFromTheFirstSwitch()
    {
        var s = new AutoProfileSwitcher();
        s.Evaluate(In(true, false, Bat(10, false), "Work"));
        var g = s.Evaluate(In(true, true, Bat(10, false), "Battery saver"));
        Assert.Equal("Gaming", g!.Target); Assert.False(g.SaveRestorePoint); Assert.Equal("Work", g.PriorActive);
    }

    [Fact]
    public void SwitchingTheFeatureOffRestoresTheUserSettings()
    {
        var s = new AutoProfileSwitcher();
        s.Evaluate(In(true, true, null));
        Assert.True(s.Evaluate(In(false, true, null, "Gaming"))!.IsRestore);
    }
}

public class LauncherCardTests
{
    [Fact]
    public void CardCyclesAndOnlyOffersNextWithMoreThanOneApp()
    {
        var one = new List<LauncherItem> { new() { Name = "Steam", Path = @"C:\Steam\steam.exe" } };
        Assert.Equal("", WidgetCards.Launcher(one, 0, () => { }, () => { }).Action1);
        var two = new List<LauncherItem> { one[0], new() { Name = "Spotify", Path = @"C:\S\Spotify.exe" } };
        int opened = 0;
        var c = WidgetCards.Launcher(two, 3, () => { }, () => opened++);   // index wraps: 3 % 2 = 1
        Assert.Equal("Spotify", c.Title);
        Assert.Equal("Next", c.Action1);
        c.OnAction2!();
        Assert.Equal(1, opened);
        Assert.Equal("No apps configured", WidgetCards.Launcher(new List<LauncherItem>(), 0, () => { }, () => { }).Title);
    }
}


public class UpdateModuleTests
{
    [Fact]
    public void VersionNormalizationAndSelfUpdateGuards()
    {
        Assert.Equal("0.2.0", PCDynamicIsland.Modules.UpdateModule.NormalizeVersion("0.2.0+abc123"));
        Assert.Equal("1.0.0-beta.1", PCDynamicIsland.Modules.UpdateModule.NormalizeVersion(" 1.0.0-beta.1 "));
        Assert.True(PCDynamicIsland.Modules.UpdateModule.SelfUpdateBlocker(@"C:\Program Files\WindowsApps\X\", _ => true)!.Contains("MSIX"));
        Assert.True(PCDynamicIsland.Modules.UpdateModule.SelfUpdateBlocker(@"C:\App\", _ => false)!.Contains("writable"));
        Assert.Null(PCDynamicIsland.Modules.UpdateModule.SelfUpdateBlocker(@"C:\App\", _ => true));
    }

    [Fact]
    public void UpdateCardStatesAreHonest()
    {
        int installs = 0;
        var avail = new UpdateStatusChanged(true, "v1.2.0", "Faster\nmore", "https://github.com/a/b", "");
        var c = WidgetCards.Update("0.2.0", avail, "", () => { }, () => installs++, () => { });
        Assert.Equal("Update available: v1.2.0", c.Title); Assert.Equal("Install", c.Action1);
        c.OnAction1!(); Assert.Equal(1, installs);
        Assert.Equal("You're up to date", WidgetCards.Update("0.2.0", new UpdateStatusChanged(false, "", "", "", ""), "", () => { }, () => { }, () => { }).Title);
        Assert.Equal("Downloading update\u2026", WidgetCards.Update("0.2.0", avail, "Downloading update\u2026", () => { }, () => { }, () => { }).Title);
        Assert.Equal("Could not reach GitHub", WidgetCards.Update("0.2.0", new UpdateStatusChanged(false, "", "", "", "Could not reach GitHub"), "", () => { }, () => { }, () => { }).Subtitle);
    }
}


public class BraveBridgeHandlerTests
{
    private const int Port = 47831; private const string Tok = "tok123";
    private static HttpRequestLite Req(string method, string path, string body = "", string host = "127.0.0.1:47831", string? auth = "Bearer tok123", string? origin = "chrome-extension://abc")
    {
        var h = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["host"] = host };
        if (auth != null) h["authorization"] = auth;
        if (origin != null) h["origin"] = origin;
        return new HttpRequestLite(method, path, h, body);
    }
    private const string Media = "{\"tabId\":7,\"title\":\"Song\",\"artist\":\"A\",\"url\":\"https://music.youtube.com/watch?v=1\",\"playing\":true,\"position\":12.5,\"duration\":200,\"canNext\":true}";

    [Fact]
    public void RejectsBadHostOriginAndTokenBeforeAnythingElse()
    {
        var q = new BraveCommandQueue();
        Assert.Equal(403, BraveBridgeHandler.Process(Req("GET", "/v1/ping", host: "evil.com:47831"), Port, Tok, q).Status);
        Assert.Equal(403, BraveBridgeHandler.Process(Req("GET", "/v1/ping", origin: "https://evil.com"), Port, Tok, q).Status);
        Assert.Equal(401, BraveBridgeHandler.Process(Req("GET", "/v1/ping", auth: null), Port, Tok, q).Status);
        Assert.Equal(401, BraveBridgeHandler.Process(Req("GET", "/v1/ping", auth: "Bearer nope"), Port, Tok, q).Status);
        Assert.Equal(401, BraveBridgeHandler.Process(Req("GET", "/v1/ping"), Port, "", q).Status);   // empty configured token never authenticates
    }

    [Fact]
    public void PingAndRoutingAndMethods()
    {
        var q = new BraveCommandQueue();
        Assert.Equal(200, BraveBridgeHandler.Process(Req("GET", "/v1/ping"), Port, Tok, q).Status);
        Assert.Equal(405, BraveBridgeHandler.Process(Req("POST", "/v1/ping"), Port, Tok, q).Status);
        Assert.Equal(405, BraveBridgeHandler.Process(Req("GET", "/v1/media"), Port, Tok, q).Status);
        Assert.Equal(404, BraveBridgeHandler.Process(Req("GET", "/other"), Port, Tok, q).Status);
        Assert.Equal(400, BraveBridgeHandler.Process(Req("POST", "/v1/media", "{}"), Port, Tok, q).Status);
    }

    [Fact]
    public void AcceptedMediaPostReturnsQueuedCommandsOnce()
    {
        var q = new BraveCommandQueue();
        q.EnqueueSimple("next"); q.EnqueueSeek(30);
        var r = BraveBridgeHandler.Process(Req("POST", "/v1/media", Media), Port, Tok, q);
        Assert.Equal(200, r.Status);
        Assert.Equal("Song", r.Media!.Title);
        Assert.True(r.Body.Contains("\"next\"") && r.Body.Contains("seek"));
        Assert.Equal("{\"commands\":[]}", BraveBridgeHandler.Process(Req("POST", "/v1/media", Media), Port, Tok, q).Body);
    }

    [Fact]
    public void MediaInfoUsesSiteAsSourceLabelAndDisablesSeekWithoutDuration()
    {
        var m = BraveBridgeLogic.ParseMedia(Media)!;
        var i = BraveBridgeHandler.ToMediaInfo(m);
        Assert.Equal("YouTube Music", i.SourceName);
        Assert.Equal(MediaSource.Brave, i.Source);
        Assert.True(i.IsPlaying && i.CanNext && !i.CanPrev);
        Assert.Equal(12.5, i.BasePosition.TotalSeconds, 3);
        var live = BraveBridgeLogic.ParseMedia("{\"title\":\"Live\",\"canSeek\":true,\"duration\":0}")!;
        Assert.False(BraveBridgeHandler.ToMediaInfo(live).CanSeek);
    }

    [Fact]
    public void ArtworkUrlsMustBePublicHttpsNames()
    {
        Assert.True(BraveBridgeHandler.IsSafeArtworkUrl("https://i.ytimg.com/vi/1/hq.jpg"));
        Assert.False(BraveBridgeHandler.IsSafeArtworkUrl("http://i.ytimg.com/a.jpg"));
        Assert.False(BraveBridgeHandler.IsSafeArtworkUrl("https://192.168.1.1/a.jpg"));
        Assert.False(BraveBridgeHandler.IsSafeArtworkUrl("https://localhost/a.jpg"));
        Assert.False(BraveBridgeHandler.IsSafeArtworkUrl("https://printer.local/a.jpg"));
        Assert.False(BraveBridgeHandler.IsSafeArtworkUrl("https://intranet/a.jpg"));
        Assert.False(BraveBridgeHandler.IsSafeArtworkUrl(""));
    }
}


public class AdaptiveModuleTests
{
    private static readonly DateTime Noon = new(2026, 11, 3, 12, 0, 0);
    private static BatterySnapshot Bat(int p, bool plugged) => new(true, p, plugged, false, null);

    [Fact]
    public void LowBatteryOnlyCountsWhenTheMasterSwitchIsOn()
    {
        var s = new AppSettings { AdaptiveEffects = true, AdaptiveLowBatteryPercent = 30, AdaptiveIdleReduce = false, AdaptiveBatterySaver = false, AdaptiveNightDim = false };
        Assert.True(PCDynamicIsland.Modules.AdaptiveModule.Decide(s, Bat(20, false), false, TimeSpan.Zero, Noon).ReduceEffects);
        s.AdaptiveEffects = false;
        Assert.False(PCDynamicIsland.Modules.AdaptiveModule.Decide(s, Bat(20, false), false, TimeSpan.Zero, Noon).ReduceEffects);
    }

    [Fact]
    public void BatterySaverIdleAndNightRulesWorkIndependently()
    {
        var s = new AppSettings { AdaptiveEffects = false, AdaptiveBatterySaver = true, AdaptiveIdleReduce = true, AdaptiveIdleMinutes = 5, AdaptiveNightDim = true, AdaptiveNightStartHour = 23, AdaptiveNightEndHour = 7 };
        Assert.True(PCDynamicIsland.Modules.AdaptiveModule.Decide(s, null, true, TimeSpan.Zero, Noon).ReduceEffects);
        Assert.False(PCDynamicIsland.Modules.AdaptiveModule.Decide(s, null, false, TimeSpan.FromMinutes(4), Noon).ReduceEffects);
        Assert.True(PCDynamicIsland.Modules.AdaptiveModule.Decide(s, null, false, TimeSpan.FromMinutes(5), Noon).ReduceEffects);
        var night = PCDynamicIsland.Modules.AdaptiveModule.Decide(s, null, false, TimeSpan.Zero, new DateTime(2026, 11, 3, 23, 30, 0));
        Assert.False(night.ReduceEffects); Assert.True(night.Dim < 1.0);
        Assert.Equal(1.0, PCDynamicIsland.Modules.AdaptiveModule.Decide(s, null, false, TimeSpan.Zero, Noon).Dim);
    }

    [Fact]
    public void NoRulesMeansNoTimerAndNoEffect()
    {
        var s = new AppSettings { AdaptiveEffects = false, AdaptiveBatterySaver = false, AdaptiveIdleReduce = false, AdaptiveNightDim = false };
        Assert.False(PCDynamicIsland.Modules.AdaptiveModule.AnyRuleOn(s));
        Assert.Equal(AdaptiveDecision.None, PCDynamicIsland.Modules.AdaptiveModule.Decide(s, Bat(1, false), true, TimeSpan.FromHours(5), new DateTime(2026, 1, 1, 2, 0, 0)));
    }
}


public class PerfMathTests
{
    [Fact]
    public void SteadySixtyFpsIsMeasuredAsSixtyAndMeetsTheTarget()
    {
        var f = PerfMath.Frames(Enumerable.Repeat(1000.0 / 60.0, 120));
        Assert.Equal(120, f.Frames);
        Assert.Equal(60.0, f.AvgFps, 1);
        Assert.Equal(0, f.SlowFrames);
    }

    [Fact]
    public void IdleGapsAreCountedSeparatelyAndNeverAveragedIn()
    {
        var f = PerfMath.Frames(new[] { 16.7, 16.7, 900.0, 16.7, 16.7 });
        Assert.Equal(4, f.Frames); Assert.Equal(1, f.IdleGaps);
        Assert.Equal(59.9, f.AvgFps, 1);
    }

    [Fact]
    public void SlowFramesAndPercentilesAreComputed()
    {
        var iv = Enumerable.Repeat(16.7, 95).Concat(Enumerable.Repeat(60.0, 5)).ToList();
        var f = PerfMath.Frames(iv);
        Assert.Equal(5, f.SlowFrames); Assert.Equal(5.0, f.SlowPercent, 3);
        Assert.Equal(60.0, f.MaxMs, 3);
        Assert.True(f.P99Ms > 16.7 && f.P50Ms == 16.7);
        Assert.Equal(0, PerfMath.Frames(new double[0]).Frames);
        Assert.Equal(2.5, PerfMath.Percentile(new List<double> { 1, 2, 3, 4 }, 50), 3);
    }

    [Fact]
    public void CpuPercentAndLatency()
    {
        Assert.Equal(12.5, PerfMath.CpuPercent(1.0, 1.0, 8), 3);
        Assert.Equal(0, PerfMath.CpuPercent(1, 0, 8));
        var l = PerfMath.Latency(new List<double> { 1, 2, 3, 10 });
        Assert.Equal(4.0, l.Avg, 3); Assert.Equal(10.0, l.Max, 3);
    }

    [Fact]
    public void ReportNeverClaimsAnFpsFigureWithoutFramesAndLabelsMeasuredValues()
    {
        var none = new PerfSession("x", 2, 10, new double[0], 5, 0, new double[0], 1, 0.1, 50, 51, 0, 0, 0, 1, 0, 8);
        var t = PerfMath.Format(none);
        Assert.True(t.Contains("FPS NOT MEASURED"));
        Assert.False(t.Contains("met a 60 FPS-class target"));
        var good = new PerfSession("x", 2, 10, Enumerable.Repeat(16.6, 100).ToList(), 5, 0, new[] { 1.0, 2.0 }, 3, 0.2, 50, 51, 1, 0, 0, 2, 0, 8);
        var g = PerfMath.Format(good);
        Assert.True(g.Contains("[MEASURED"));
        Assert.True(g.Contains("met a 60 FPS-class target"));
        var bad = new PerfSession("x", 2, 10, Enumerable.Repeat(40.0, 100).ToList(), 5, 0, new[] { 1.0 }, 3, 0.2, 50, 51, 1, 0, 0, 2, 0, 8);
        Assert.True(PerfMath.Format(bad).Contains("did NOT meet"));
    }
}

public class BraveArbiterTests
{
    private sealed class Ctl : IMediaControl
    {
        public int PlayPause;
        public System.Threading.Tasks.Task PlayPauseAsync() { PlayPause++; return System.Threading.Tasks.Task.CompletedTask; }
        public System.Threading.Tasks.Task NextAsync() => System.Threading.Tasks.Task.CompletedTask;
        public System.Threading.Tasks.Task PreviousAsync() => System.Threading.Tasks.Task.CompletedTask;
        public System.Threading.Tasks.Task SeekAsync(TimeSpan p) => System.Threading.Tasks.Task.CompletedTask;
    }
    private static MediaInfo Info(string t, MediaSource s) => new() { HasSession = true, Title = t, IsPlaying = true, Status = "Playing", Source = s, Key = t };

    [Fact]
    public void BridgeSessionReplacesGsmtcsDuplicateBraveSessionAndGetsTheControls()
    {
        var bus = new EventBus(); var arb = new MediaArbiter(bus);
        var g = new Ctl(); var b = new Ctl();
        arb.Register("gsmtc", g); arb.Register("brave", b);
        bus.Publish(new MediaSourceUpdate("gsmtc", Info("native", MediaSource.Brave), true));
        Assert.Equal("gsmtc", arb.ActiveProvider);
        bus.Publish(new MediaSourceUpdate("brave", Info("bridge", MediaSource.Brave), true));
        Assert.Equal("brave", arb.ActiveProvider);
        arb.PlayPauseAsync().GetAwaiter().GetResult();
        Assert.Equal(1, b.PlayPause); Assert.Equal(0, g.PlayPause);
        bus.Publish(new MediaSourceUpdate("brave", MediaInfo.Idle, false));      // extension went away -> GSMTC takes over again
        Assert.Equal("gsmtc", arb.ActiveProvider);
    }

    [Fact]
    public void GsmtcSessionsOfOtherAppsAreNotDropped()
    {
        var bus = new EventBus(); var arb = new MediaArbiter(bus);
        arb.Register("gsmtc", new Ctl()); arb.Register("brave", new Ctl());
        bus.Publish(new MediaSourceUpdate("brave", Info("bridge", MediaSource.Brave), true));
        bus.Publish(new MediaSourceUpdate("gsmtc", Info("song", MediaSource.Spotify), true));   // Spotify started later -> allowed to take over
        Assert.Equal("gsmtc", arb.ActiveProvider);
    }
}


public class AdaptiveIslandTests
{
    private static BatterySnapshot Bat(int p, bool plugged, bool charging = false) => new(true, p, plugged, charging, null);

    [Fact]
    public void BatteryChipHandlesChargingDischargingLowCriticalAndNoBattery()
    {
        Assert.Null(CompactChips.Battery(Bat(50, false), false, 30));                                    // option off
        Assert.Null(CompactChips.Battery(new BatterySnapshot(false, 0, true, false, null), true, 30));   // desktop PC: no chip
        Assert.Null(CompactChips.Battery(null, true, 30));
        var ok = CompactChips.Battery(Bat(80, false), true, 30)!;
        Assert.Equal("80%", ok.Text); Assert.Equal(CompactChips.White, ok.Argb); Assert.False(ok.Low);
        var chg = CompactChips.Battery(Bat(40, true, true), true, 30)!;
        Assert.True(chg.Charging); Assert.Equal(CompactChips.Green, chg.Argb);
        var low = CompactChips.Battery(Bat(25, false), true, 30)!;
        Assert.True(low.Low); Assert.False(low.Critical); Assert.Equal(CompactChips.Orange, low.Argb);
        var crit = CompactChips.Battery(Bat(10, false), true, 30)!;
        Assert.True(crit.Critical); Assert.Equal(CompactChips.Red, crit.Argb);
        Assert.False(CompactChips.Battery(Bat(10, true), true, 30)!.Low);                               // plugged in = never "low"
        Assert.Equal("100%", CompactChips.Battery(Bat(250, true), true, 30)!.Text);                      // clamped
    }

    [Fact]
    public void NetworkChipIsShortAndHonestWhenOffline()
    {
        Assert.Null(CompactChips.Network(new NetworkSpeed(1, 1, true, "", ""), false));
        Assert.Null(CompactChips.Network(null, true));
        Assert.True(CompactChips.Network(new NetworkSpeed(0, 0, false, "", ""), true)!.Offline);
        var c = CompactChips.Network(new NetworkSpeed(1.5 * 1024 * 1024, 340 * 1024, true, "Wi-Fi", "Wi-Fi"), true)!;
        Assert.Equal("1.5M", c.Down); Assert.Equal("340K", c.Up);
    }

    [Fact]
    public void SpeedFormattingUsesAutomaticUnits()
    {
        Assert.Equal(("0", "B/s"), Formatters.SpeedParts(0));
        Assert.Equal(("1.5", "KB/s"), Formatters.SpeedParts(1536));
        Assert.Equal(("12", "MB/s"), Formatters.SpeedParts(12.3 * 1024 * 1024));
        Assert.Equal("0", Formatters.SpeedShort(0));
        Assert.Equal("900B", Formatters.SpeedShort(900));
        Assert.Equal("1.2M", Formatters.SpeedShort(1.2 * 1024 * 1024));
        Assert.Equal("1.1G", Formatters.SpeedShort(1.1 * 1024 * 1024 * 1024));
        Assert.Equal("0", Formatters.SpeedShort(double.NaN));
    }

    [Fact]
    public void SmootherGlidesAndSettlesToZero()
    {
        var s = new SpeedSmoother(0.5);
        Assert.Equal(1000.0, s.Next(1000, 0).Down);
        Assert.Equal(1500.0, s.Next(2000, 0).Down);          // halfway to the new value
        double d = 1500; for (int i = 0; i < 40; i++) d = s.Next(0, 0).Down;
        Assert.Equal(0.0, d);
        s.Reset(); Assert.Equal(300.0, s.Next(300, 0).Down);
    }

    [Fact]
    public void CompactSizeFollowsWhatIsShownWithoutOverlap()
    {
        Assert.Equal((IslandLayout.IdleWidth, IslandLayout.IdleHeight), IslandLayout.Compact(false, 0));
        var chipsOnly = IslandLayout.Compact(false, 60);
        Assert.True(chipsOnly.Width >= IslandLayout.ChipsMinWidth && chipsOnly.Width >= 60 + 2 * IslandLayout.SidePad && chipsOnly.Height == IslandLayout.ActiveHeight);
        Assert.Equal(IslandLayout.MediaMinWidth, IslandLayout.Compact(true, 0).Width);
        var both = IslandLayout.Compact(true, 120);
        Assert.True(both.Width >= IslandLayout.MediaSides + 120);                                    // art + chips + visualizer fit
        Assert.True(IslandLayout.Compact(true, 5000).Width <= IslandLayout.MaxCompactWidth);
        Assert.Equal(IslandLayout.MediaMinWidth, IslandLayout.Compact(true, 40).Width);               // small chips fit inside the media minimum
        Assert.True(IslandLayout.Compact(true, 120).Width > IslandLayout.MediaMinWidth);
        Assert.True(IslandLayout.IdleHeight <= 26 && IslandLayout.ActiveHeight <= 28);                // small and calm
    }

    [Fact]
    public void WidgetWidthGrowsWithContentWithinLimits()
    {
        double small = IslandLayout.WidgetWidth("GPU 42%", "RX 5600 XT", "", "", false);
        double buttons = IslandLayout.WidgetWidth("Update available: v1.2.0", "Faster startup and fixes", "Install", "Release notes", false);
        double speeds = IslandLayout.WidgetWidth("", "Wi-Fi \u00B7 Home", "", "", true);
        Assert.Equal(IslandLayout.WidgetMinWidth, small);
        Assert.True(buttons > small && buttons <= IslandLayout.WidgetMaxWidth);
        Assert.True(speeds >= 340);
        Assert.Equal(IslandLayout.WidgetMaxWidth, IslandLayout.WidgetWidth(new string('x', 200), new string('y', 200), "Install", "Later", false));
    }

    [Fact]
    public void NetworkCardCarriesSeparateDownAndUpReadouts()
    {
        var c = WidgetCards.NetSpeed(new NetworkSpeed(2048, 512, true, "Home", "Wi-Fi"));
        Assert.Equal("2.00", c.Speeds!.DownValue); Assert.Equal("KB/s", c.Speeds.DownUnit);              // three digits: the meter is exact to the hundredth
        Assert.Equal("512", c.Speeds.UpValue); Assert.Equal("B/s", c.Speeds.UpUnit);
        Assert.Null(WidgetCards.NetSpeed(new NetworkSpeed(0, 0, false, "", "")).Speeds);
    }
}

using System.Collections.Generic;
using System.Linq;
using PCDynamicIsland.Core;
using Xunit;

namespace PCDynamicIsland.Tests;

public class MediaSelectionTests
{
    private static SessionCandidate C(string id, bool playing) => new(id, MediaSourceCatalog.Classify(id), playing);
    private static AppSettings S() => new();

    [Theory]
    [InlineData("Spotify.exe", MediaSource.Spotify)]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", MediaSource.Spotify)]
    [InlineData("Chrome", MediaSource.Chrome)]
    [InlineData("Chrome._crx_cinhimbnkkaeohfgghhklpknlkffjgod", MediaSource.YouTubeMusic)]   // YouTube Music PWA beats "chrome"
    [InlineData("com.github.th-ch.youtube-music", MediaSource.YouTubeMusic)]
    [InlineData("BraveSoftware.Brave-Browser", MediaSource.Brave)]
    [InlineData("VLC.exe", MediaSource.Vlc)]
    [InlineData("msedge", MediaSource.Other)]
    [InlineData("", MediaSource.Other)]
    public void ClassifiesSources(string aumid, MediaSource expected) => Assert.Equal(expected, MediaSourceCatalog.Classify(aumid));

    [Fact]
    public void DisabledSourcesAreIgnored()
    {
        var s = S(); s.SrcChrome = false;
        Assert.Null(MediaSessionSelector.Pick(new[] { C("Chrome", true) }, s, null, null));
        Assert.Equal("Spotify.exe", MediaSessionSelector.Pick(new[] { C("Chrome", true), C("Spotify.exe", false) }, s, null, null));
    }

    [Fact]
    public void OtherAppsAreOffByDefault()
    {
        Assert.Null(MediaSessionSelector.Pick(new[] { C("msedge", true) }, S(), null, null));
        var s = S(); s.SrcOther = true;
        Assert.Equal("msedge", MediaSessionSelector.Pick(new[] { C("msedge", true) }, s, null, null));
    }

    [Fact]
    public void DuplicateSessionsWithTheSameIdAreMerged()
    {
        var pick = MediaSessionSelector.Pick(new[] { C("Chrome", false), C("Chrome", true), C("Spotify.exe", false) }, S(), null, null);
        Assert.Equal("Chrome", pick);   // the merged Chrome entry is playing; paused Spotify does not win
    }

    [Fact]
    public void NewlyStartedSourceTakesOver()
    {
        var before = new HashSet<string> { "Spotify.exe" };
        var pick = MediaSessionSelector.Pick(new[] { C("Spotify.exe", true), C("Chrome", true) }, S(), "Spotify.exe", before);
        Assert.Equal("Chrome", pick);
    }

    [Fact]
    public void CurrentSourceIsKeptWhileItPlaysAndNothingNewStarts()
    {
        var before = new HashSet<string> { "Spotify.exe", "Chrome" };
        var pick = MediaSessionSelector.Pick(new[] { C("Spotify.exe", true), C("Chrome", true) }, S(), "Chrome", before);
        Assert.Equal("Chrome", pick);   // no flapping towards the higher-priority Spotify
    }

    [Fact]
    public void FallsBackToAPlayingSourceWhenCurrentPauses()
    {
        var before = new HashSet<string> { "Spotify.exe", "Chrome" };
        var pick = MediaSessionSelector.Pick(new[] { C("Spotify.exe", false), C("Chrome", true) }, S(), "Spotify.exe", before);
        Assert.Equal("Chrome", pick);
    }

    [Fact]
    public void PausedCurrentSessionIsKeptWhenNothingPlays()
    {
        var pick = MediaSessionSelector.Pick(new[] { C("Spotify.exe", false), C("Chrome", false) }, S(), "Chrome", new HashSet<string>());
        Assert.Equal("Chrome", pick);
    }

    [Fact]
    public void SimultaneousStartPrefersHigherPriority()
    {
        var pick = MediaSessionSelector.Pick(new[] { C("Chrome", true), C("VLC.exe", true), C("Spotify.exe", true) }, S(), null, new HashSet<string>());
        Assert.Equal("Spotify.exe", pick);
    }

    [Fact]
    public void NoSessionsGivesNull() => Assert.Null(MediaSessionSelector.Pick(Enumerable.Empty<SessionCandidate>(), S(), "x", null));
}

public class MediaArbiterTests
{
    private sealed class Ctl : IMediaControl
    {
        public int PlayPause, Next, Prev, Seek;
        public System.Threading.Tasks.Task PlayPauseAsync() { PlayPause++; return System.Threading.Tasks.Task.CompletedTask; }
        public System.Threading.Tasks.Task NextAsync() { Next++; return System.Threading.Tasks.Task.CompletedTask; }
        public System.Threading.Tasks.Task PreviousAsync() { Prev++; return System.Threading.Tasks.Task.CompletedTask; }
        public System.Threading.Tasks.Task SeekAsync(System.TimeSpan p) { Seek++; return System.Threading.Tasks.Task.CompletedTask; }
    }

    private static MediaInfo Info(string title, bool playing, MediaSource src = MediaSource.Other) =>
        new() { HasSession = true, Title = title, IsPlaying = playing, Status = playing ? "Playing" : "Paused", Source = src, Key = title };

    private static (EventBus bus, MediaArbiter arb, Ctl gsmtc, Ctl vlc, List<MediaInfo> shown, List<TrackStarted> started) Setup()
    {
        var bus = new EventBus(); var arb = new MediaArbiter(bus);
        var g = new Ctl(); var v = new Ctl();
        arb.Register("gsmtc", g); arb.Register("vlc", v);
        var shown = new List<MediaInfo>(); var started = new List<TrackStarted>();
        bus.Subscribe<MediaUpdated>(m => shown.Add(m.Info)); bus.Subscribe<TrackStarted>(t => started.Add(t));
        return (bus, arb, g, v, shown, started);
    }

    [Fact]
    public async System.Threading.Tasks.Task ControlsGoOnlyToTheActiveProvider()
    {
        var (bus, arb, g, v, _, _) = Setup();
        bus.Publish(new MediaSourceUpdate("gsmtc", Info("a", false, MediaSource.Spotify), true));
        bus.Publish(new MediaSourceUpdate("vlc", Info("b", true, MediaSource.Vlc), true));   // VLC just started playing -> active
        await arb.PlayPauseAsync(); await arb.NextAsync();
        Assert.Equal(0, g.PlayPause); Assert.Equal(1, v.PlayPause); Assert.Equal(1, v.Next);
        Assert.Equal("vlc", arb.ActiveProvider);
    }

    [Fact]
    public void VlcWebProviderIsIgnoredWhenGsmtcAlreadyReportsVlc()
    {
        var (bus, arb, _, _, shown, _) = Setup();
        bus.Publish(new MediaSourceUpdate("vlc", Info("web", true, MediaSource.Vlc), true));
        bus.Publish(new MediaSourceUpdate("gsmtc", Info("native", true, MediaSource.Vlc), true));
        Assert.Equal("gsmtc", arb.ActiveProvider);
        Assert.Equal("native", shown.Last().Title);
    }

    [Fact]
    public void ActiveSourceIsStickyWhileBothPlay()
    {
        var (bus, arb, _, _, _, _) = Setup();
        bus.Publish(new MediaSourceUpdate("gsmtc", Info("a", true, MediaSource.Spotify), true));
        bus.Publish(new MediaSourceUpdate("vlc", Info("b", true, MediaSource.Vlc), true));   // new -> takes over
        bus.Publish(new MediaSourceUpdate("gsmtc", Info("a2", true, MediaSource.Spotify), false)); // not new -> stays on vlc
        Assert.Equal("vlc", arb.ActiveProvider);
    }

    [Fact]
    public void DisconnectedSourceFallsBackToIdleOrOtherSource()
    {
        var (bus, arb, _, _, shown, _) = Setup();
        bus.Publish(new MediaSourceUpdate("gsmtc", Info("a", true, MediaSource.Spotify), true));
        bus.Publish(new MediaSourceUpdate("gsmtc", MediaInfo.Idle, false));
        Assert.Null(arb.ActiveProvider);
        Assert.False(shown.Last().HasSession);
    }

    [Fact]
    public void TrackStartedFiresOnTrackChangeOrSourceSwitchWhilePlaying()
    {
        var (bus, _, _, _, _, started) = Setup();
        bus.Publish(new MediaSourceUpdate("gsmtc", Info("a", true, MediaSource.Spotify), true));
        bus.Publish(new MediaSourceUpdate("gsmtc", Info("a", true, MediaSource.Spotify), false));
        Assert.Single(started);
        bus.Publish(new MediaSourceUpdate("gsmtc", Info("b", true, MediaSource.Spotify), true));
        Assert.Equal(2, started.Count);
    }
}

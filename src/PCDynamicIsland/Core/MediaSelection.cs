using System;
using System.Collections.Generic;
using System.Linq;

namespace PCDynamicIsland.Core;

/// <summary>Maps a GSMTC source app id (AUMID) to a known media source.</summary>
public static class MediaSourceCatalog
{
    public static MediaSource Classify(string? aumid)
    {
        var a = (aumid ?? "").ToLowerInvariant();
        if (a.Contains("spotify")) return MediaSource.Spotify;
        // YouTube Music desktop apps / the Chrome PWA (app id of the YouTube Music PWA). Checked BEFORE chrome:
        // a Chrome PWA's AUMID also contains "chrome".
        if (a.Contains("youtube-music") || a.Contains("youtubemusic") || a.Contains("youtube music")
            || a.Contains("cinhimbnkkaeohfgghhklpknlkffjgod")) return MediaSource.YouTubeMusic;
        if (a.Contains("vlc")) return MediaSource.Vlc;
        if (a.Contains("brave")) return MediaSource.Brave;
        if (a.Contains("chrome")) return MediaSource.Chrome;
        return MediaSource.Other;
    }

    public static string Name(MediaSource s) => s switch
    {
        MediaSource.Spotify => "Spotify",
        MediaSource.YouTubeMusic => "YouTube Music",
        MediaSource.Vlc => "VLC",
        MediaSource.Chrome => "Chrome",
        MediaSource.Brave => "Brave",
        _ => "Media app"
    };

    /// <summary>Process names (without .exe) whose audio session carries this source's sound; empty = unknown (use the master level).</summary>
    public static string[] ProcessNames(MediaSource s) => s switch
    {
        MediaSource.Spotify => new[] { "Spotify" },
        MediaSource.YouTubeMusic => new[] { "YouTube Music", "youtube-music", "chrome" },
        MediaSource.Vlc => new[] { "vlc" },
        MediaSource.Chrome => new[] { "chrome" },
        MediaSource.Brave => new[] { "brave" },
        _ => Array.Empty<string>()
    };

    /// <summary>Lower = preferred when several sources start at the same moment.</summary>
    public static int Priority(MediaSource s) => s switch
    {
        MediaSource.Spotify => 0, MediaSource.YouTubeMusic => 1, MediaSource.Vlc => 2,
        MediaSource.Chrome => 3, MediaSource.Brave => 4, _ => 5
    };

    public static bool IsEnabled(MediaSource s, AppSettings st) => s switch
    {
        MediaSource.Spotify => st.SrcSpotify,
        MediaSource.YouTubeMusic => st.SrcYouTubeMusic,
        MediaSource.Vlc => st.SrcVlc,
        MediaSource.Chrome => st.SrcChrome,
        MediaSource.Brave => st.SrcBrave,
        _ => st.SrcOther
    };
}

public sealed record SessionCandidate(string Id, MediaSource Source, bool Playing);

/// <summary>
/// Chooses which GSMTC session the island follows. Rules:
/// disabled sources are ignored; sessions sharing an id are merged (no duplicates); a source that has just started
/// playing takes over; otherwise the current source is kept while it plays (no flapping); if nothing plays the current
/// session is kept (paused), else the highest-priority one.
/// </summary>
public static class MediaSessionSelector
{
    public static string? Pick(IEnumerable<SessionCandidate> all, AppSettings st, string? currentId, ISet<string>? previouslyPlaying)
    {
        var map = new Dictionary<string, SessionCandidate>(StringComparer.Ordinal);
        foreach (var c in all)
        {
            if (!MediaSourceCatalog.IsEnabled(c.Source, st)) continue;
            if (map.TryGetValue(c.Id, out var existing)) { if (c.Playing && !existing.Playing) map[c.Id] = c; }
            else map[c.Id] = c;
        }
        if (map.Count == 0) return null;

        var ordered = map.Values.OrderBy(c => MediaSourceCatalog.Priority(c.Source)).ThenBy(c => c.Id, StringComparer.Ordinal).ToList();
        var playing = ordered.Where(c => c.Playing).ToList();
        if (playing.Count > 0)
        {
            var fresh = playing.Where(c => previouslyPlaying == null || !previouslyPlaying.Contains(c.Id)).ToList();
            if (fresh.Count > 0)
                return fresh.Any(c => c.Id == currentId) ? currentId : fresh[0].Id;
            return playing.Any(c => c.Id == currentId) ? currentId : playing[0].Id;
        }
        return currentId != null && map.ContainsKey(currentId) ? currentId : ordered[0].Id;
    }
}

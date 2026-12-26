using IDM_UltraV3Pro.Models;

namespace IDM_UltraV3Pro.ViewModels;

/// <summary>Rank only the selectable streams reported for this item, never synthesize a format ID.</summary>
internal static class StreamRecommendation
{
    internal static string Codec(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "—";
        }

        return raw.Split('.', 2)[0].ToLowerInvariant() switch
        {
            "avc" or "avc1" or "avc3" or "h264" => "H.264",
            "hev1" or "hvc1" or "hevc" or "h265" => "H.265",
            "av01" or "av1" => "AV1",
            "vp09" or "vp9" => "VP9",
            "vp08" or "vp8" => "VP8",
            "mp4a" when raw.Equals("mp4a", StringComparison.OrdinalIgnoreCase)
                || raw.StartsWith("mp4a.40.", StringComparison.OrdinalIgnoreCase) => "AAC",
            "aac" => "AAC",
            "opus" => "Opus",
            "vorbis" => "Vorbis",
            "mp3" => "MP3",
            "flac" => "FLAC",
            "ac-3" or "ac3" => "AC-3",
            "ec-3" or "eac3" => "E-AC-3",
            _ => raw
        };
    }

    internal static TrackRow? Audio(IEnumerable<TrackRow> tracks, string container) =>
        tracks.OrderBy(t => t.Format.HasVideo)
            .ThenByDescending(t => container switch
            {
                "mp4" or "m4a" => t.AudioName == "AAC",
                "webm" => t.AudioName is "Opus" or "Vorbis",
                "best" or "mkv" => true,
                _ => string.Equals(t.AudioName, container, StringComparison.OrdinalIgnoreCase)
            })
            .ThenByDescending(t => t.Format.TotalBitrate)
            .ThenBy(t => t.Format.FileSize ?? long.MaxValue)
            .FirstOrDefault();

    internal static bool FitsWebm(TrackRow video, TrackRow? audio) =>
        video.Video is "VP8" or "VP9" or "AV1" && (audio is null || audio.AudioName is "Opus" or "Vorbis");

    internal static TrackRow? Video(IEnumerable<TrackRow> tracks, TrackRow? companion, string container,
        DownloadTask task)
    {
        bool compatible = task.DownloadMode == DownloadMode.BestCompatible;
        bool compact = task.Preset == MediaPreset.SaveSpace;
        int limit = !compatible && int.TryParse(task.PreferredResolution, out int height) ? height : int.MaxValue;
        TrackRow? AudioFor(TrackRow video) => video.Format.VideoOnly ? companion : video;
        long Bytes(TrackRow video)
        {
            long? extra = !video.Format.VideoOnly || companion == null ? 0 : companion.Format.FileSize;
            return video.Format.FileSize is > 0 and long size && extra is long other && size <= long.MaxValue - other
                ? size + other : long.MaxValue;
        }

        return tracks
            .Where(t => limit == int.MaxValue || t.Format.Height is > 0 && t.Format.Height <= limit)
            .Where(t => container != "webm" || FitsWebm(t, AudioFor(t)))
            .OrderByDescending(t => AudioFor(t)?.Format.HasAudio == true)
            .ThenByDescending(t => t.Format.AudioUnknown)
            .ThenByDescending(t => compatible && t.Video == "H.264" && AudioFor(t)?.AudioName == "AAC")
            .ThenByDescending(t => t.Format.Height)
            .ThenBy(t => compact ? Bytes(t) : 0)
            .ThenByDescending(t => container == "mp4" && t.Video == "H.264" && AudioFor(t)?.AudioName == "AAC")
            .ThenByDescending(t => t.Format.FramesPerSecond)
            .ThenBy(t => Bytes(t))
            .ThenByDescending(t => t.Format.TotalBitrate)
            .FirstOrDefault();
    }
}

namespace IDM_UltraV3Pro.Downloads;

public sealed record MediaInfo(
    string Title,
    string? Uploader,
    TimeSpan? Duration,
    string? ThumbnailUrl,
    bool IsPlaylist,
    int? PlaylistCount,
    IReadOnlyList<MediaFormatInfo> Formats);

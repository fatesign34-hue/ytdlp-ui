using IDM_UltraV3Pro.Infrastructure;
namespace IDM_UltraV3Pro.Downloads;

public sealed record MediaInfo(
    string Title,
    string? Uploader,
    TimeSpan? Duration,
    string? ThumbnailUrl,
    bool IsPlaylist,
    int? PlaylistCount,
    IReadOnlyList<MediaFormatInfo> Formats)
{
    public IReadOnlyList<SubtitleTrack> Subtitles { get; init; } = [];
}

public sealed record SubtitleTrack(string Language, bool Automatic)
{
    public string Label => Language + " · " + UiText.Get(Automatic ? "AutoCaption" : "Caption");
}

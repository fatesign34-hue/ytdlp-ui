namespace IDM_UltraV3Pro.ViewModels;

internal static class MediaOptions
{
    internal static readonly IReadOnlyList<string> AudioFormats = ["best", "mp3", "m4a", "opus", "flac", "wav"];
    internal static readonly IReadOnlyList<string> VideoContainers = ["mp4", "mkv", "webm"];
    internal static readonly IReadOnlyList<string> Resolutions = ["best", "2160", "1440", "1080", "720", "480", "360"];
}

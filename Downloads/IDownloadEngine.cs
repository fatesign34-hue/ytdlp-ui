using IDM_UltraV3Pro.Models;

namespace IDM_UltraV3Pro.Downloads;

public interface IDownloadEngine
{
    DownloadEngineType EngineType { get; }

    bool SupportsPause { get; }

    Task<MediaInfo?> GetMediaInfoAsync(
        DownloadTask task,
        CancellationToken cancellationToken = default);

    Task<DownloadEngineResult> DownloadAsync(
        DownloadTask task,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default);
}

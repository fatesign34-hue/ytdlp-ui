namespace IDM_UltraV3Pro.Downloads;

public interface IMediaProcessor
{
    Task<MediaProbeResult> ProbeAsync(string inputPath, CancellationToken cancellationToken = default);

    Task<MediaProcessResult> RemuxAsync(
        string inputPath,
        string outputPath,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default);

    Task<MediaProcessResult> MergeAsync(
        string videoPath,
        string audioPath,
        string outputPath,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default);

    Task<MediaProcessResult> ConvertToMp4Async(
        string inputPath,
        string outputPath,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default);

    Task<MediaProcessResult> ExtractAudioAsync(
        string inputPath,
        string outputPath,
        string audioFormat,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default);
}

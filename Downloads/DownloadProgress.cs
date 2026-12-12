namespace IDM_UltraV3Pro.Downloads;

public sealed record DownloadProgress(
    double? Percentage = null,
    long? DownloadedBytes = null,
    long? TotalBytes = null,
    double? SpeedBytesPerSecond = null,
    TimeSpan? EstimatedTimeRemaining = null,
    int? CurrentFragment = null,
    int? TotalFragments = null,
    string? Message = null,
    bool IsPostProcessing = false);

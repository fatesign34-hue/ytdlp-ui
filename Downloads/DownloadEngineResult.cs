namespace IDM_UltraV3Pro.Downloads;

public sealed record DownloadEngineResult(
    DownloadEngineOutcome Outcome,
    IReadOnlyList<string> OutputFiles,
    long DownloadedBytes,
    long? TotalBytes,
    double AverageSpeedBytesPerSecond,
    string? ErrorCode = null,
    string? ErrorMessage = null,
    int SuccessfulItems = 0,
    int FailedItems = 0)
{
    public bool IsSuccess => Outcome == DownloadEngineOutcome.Success;

    public static DownloadEngineResult Failed(string code, string message) =>
        new(DownloadEngineOutcome.Failed, Array.Empty<string>(), 0, null, 0, code, message);

    public static DownloadEngineResult Cancelled() =>
        new(DownloadEngineOutcome.Cancelled, Array.Empty<string>(), 0, null, 0, "cancelled", "Operation cancelled.");
}

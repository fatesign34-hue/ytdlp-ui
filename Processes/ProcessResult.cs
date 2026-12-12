namespace IDM_UltraV3Pro.Processes;

public sealed record ProcessResult(
    int? ExitCode,
    string StandardOutput,
    string StandardError,
    DateTimeOffset StartTime,
    DateTimeOffset EndTime,
    TimeSpan Duration,
    bool WasCancelled,
    bool TimedOut,
    bool Started,
    bool OutputWasTruncated,
    string? StartError)
{
    public bool IsSuccess => Started && !WasCancelled && !TimedOut && ExitCode == 0;
}

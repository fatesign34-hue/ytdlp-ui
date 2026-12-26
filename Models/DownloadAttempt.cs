namespace IDM_UltraV3Pro.Models;

/// <summary>Read-only terminal data, independent of subsequent changes to the queue item.</summary>
public sealed class DownloadAttempt
{
    internal DownloadAttempt(DownloadTask task)
    {
        Id = task.Id;
        AttemptId = task.AttemptId;
        Url = task.Url;
        Title = task.Title;
        SaveFolder = task.SaveFolder;
        OutputFilePath = task.OutputFilePath;
        OutputFiles = Array.AsReadOnly(task.OutputFiles.ToArray());
        EngineType = task.EngineType;
        DownloadMode = task.DownloadMode;
        SelectedFormat = task.SelectedFormat;
        Status = task.Status;
        ErrorMessage = task.ErrorMessage;
        CreatedAt = task.CreatedAt;
        StartedAt = task.StartedAt;
        CompletedAt = task.CompletedAt;
        DownloadedBytes = task.DownloadedBytes;
        AverageSpeedBytesPerSecond = task.AverageSpeedBytesPerSecond;
        RetryCount = task.RetryCount;
    }

    public Guid Id { get; }
    public Guid AttemptId { get; }
    public string Url { get; }
    public string Title { get; }
    public string SaveFolder { get; }
    public string OutputFilePath { get; }
    public IReadOnlyList<string> OutputFiles { get; }
    public DownloadEngineType EngineType { get; }
    public DownloadMode DownloadMode { get; }
    public string SelectedFormat { get; }
    public DownloadStatus Status { get; }
    public string ErrorMessage { get; }
    public DateTimeOffset CreatedAt { get; }
    public DateTimeOffset? StartedAt { get; }
    public DateTimeOffset? CompletedAt { get; }
    public long DownloadedBytes { get; }
    public double AverageSpeedBytesPerSecond { get; }
    public int RetryCount { get; }
}

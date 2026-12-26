using System.Text.Json.Serialization;
using IDM_UltraV3Pro.Infrastructure;

namespace IDM_UltraV3Pro.Models;

public sealed class DownloadHistoryItem
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid TaskId { get; set; }

    public string Url { get; set; } = string.Empty;

    public string Site { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string SaveFolder { get; set; } = string.Empty;

    public string FilePath { get; set; } = string.Empty;

    public List<string> OutputFiles { get; set; } = new();

    public string Engine { get; set; } = string.Empty;

    public string DownloadMode { get; set; } = string.Empty;

    public string SelectedFormat { get; set; } = string.Empty;

    public string Status { get; set; } = string.Empty;

    public string ErrorSummary { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? StartedAt { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }

    public long FileSize { get; set; }

    public double AverageSpeedBytesPerSecond { get; set; }

    public int RetryCount { get; set; }

    [JsonIgnore]
    public DateTimeOffset DownloadTime => CompletedAt ?? StartedAt ?? CreatedAt;

    [JsonIgnore]
    public bool FileExists => OutputFiles.Count == 0
        ? !string.IsNullOrWhiteSpace(FilePath) && File.Exists(FilePath)
        : OutputFiles.Any(File.Exists);

    [JsonIgnore]
    public string FileState => FileExists ? UiText.Get("Available") : UiText.Get("MissingFile");
}

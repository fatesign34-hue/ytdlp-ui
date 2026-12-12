using System.Text.Json.Serialization;

namespace IDM_UltraV3Pro.Models;

public sealed class DownloadStatistics
{
    public const int CurrentSchemaVersion = 2;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    public long TotalDownloads { get; set; }

    public long SuccessfulDownloads { get; set; }

    public long PartialDownloads { get; set; }

    public long FailedDownloads { get; set; }

    public long CancelledDownloads { get; set; }

    public long TotalDownloadedBytes { get; set; }

    public double TotalSuccessfulDurationSeconds { get; set; }

    public DateTimeOffset? LastDownloadAt { get; set; }

    public HashSet<Guid> RecordedTaskIds { get; set; } = new();

    public Dictionary<string, DownloadStatisticsBucket> Daily { get; set; } = new(StringComparer.Ordinal);

    public Dictionary<string, long> BySite { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, long> ByEngine { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, long> ByFormat { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonIgnore]
    public double AverageDownloadSpeedBytesPerSecond => TotalSuccessfulDurationSeconds > 0
        ? TotalDownloadedBytes / TotalSuccessfulDurationSeconds
        : 0;

    [JsonIgnore]
    public double SuccessRate => TotalDownloads > 0
        ? SuccessfulDownloads * 100d / TotalDownloads
        : 0;

    [JsonIgnore]
    public TimeSpan TotalDownloadDuration => TimeSpan.FromSeconds(Math.Max(0, TotalSuccessfulDurationSeconds));

    [JsonIgnore]
    public DateTime LastDownloadTime => LastDownloadAt?.LocalDateTime ?? DateTime.MinValue;
}

public sealed class DownloadStatisticsBucket
{
    public long Total { get; set; }

    public long Successful { get; set; }

    public long Partial { get; set; }

    public long Failed { get; set; }

    public long Cancelled { get; set; }

    public long Bytes { get; set; }
}

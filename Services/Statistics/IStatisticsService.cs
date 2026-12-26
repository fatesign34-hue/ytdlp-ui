using IDM_UltraV3Pro.Downloads;
using IDM_UltraV3Pro.Models;

namespace IDM_UltraV3Pro.Services.Statistics;

public interface IStatisticsService
{
    event EventHandler? Changed;

    DownloadStatistics Current { get; }

    Task InitializeAsync(CancellationToken cancellationToken = default);

    Task<bool> RecordAttemptAsync(
        DownloadAttempt task,
        DownloadEngineResult? result,
        CancellationToken cancellationToken = default);

    Task<bool> RecordAsync(
        DownloadTask task,
        DownloadEngineResult? result,
        CancellationToken cancellationToken = default);

    IReadOnlyDictionary<string, DownloadStatisticsBucket> GetRecentDays(int days = 7);

    Task ResetAsync(CancellationToken cancellationToken = default);
}

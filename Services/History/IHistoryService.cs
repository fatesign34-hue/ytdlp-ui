using IDM_UltraV3Pro.Downloads;
using IDM_UltraV3Pro.Models;

namespace IDM_UltraV3Pro.Services.History;

public interface IHistoryService
{
    event EventHandler? Changed;

    Task InitializeAsync(CancellationToken cancellationToken = default);

    IReadOnlyList<DownloadHistoryItem> GetSnapshot();

    IReadOnlyList<DownloadHistoryItem> Search(string? keyword, string? status = null);

    Task RecordAttemptAsync(
        DownloadAttempt task,
        DownloadEngineResult? result,
        CancellationToken cancellationToken = default);

    Task RecordAsync(
        DownloadTask task,
        DownloadEngineResult? result,
        CancellationToken cancellationToken = default);

    Task<bool> RemoveAsync(Guid recordId, CancellationToken cancellationToken = default);

    Task ClearAsync(CancellationToken cancellationToken = default);
}

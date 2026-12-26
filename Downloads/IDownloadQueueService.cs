using System.Collections.ObjectModel;
using IDM_UltraV3Pro.Models;

namespace IDM_UltraV3Pro.Downloads;

public interface IDownloadQueueService : IAsyncDisposable
{
    event EventHandler<DownloadTaskTerminalEventArgs>? TaskTerminal;

    event EventHandler? QueueChanged;

    ReadOnlyObservableCollection<DownloadTask> Tasks { get; }

    bool IsQueuePaused { get; }

    int RunningCount { get; }

    int QueuedCount { get; }

    Task<MediaInfo> PreviewMediaAsync(DownloadTask task, CancellationToken cancellationToken);

    Task<string> PreviewOutputStemAsync(string folder, string title, CancellationToken cancellationToken);

    Task EnqueueAsync(DownloadTask task, CancellationToken cancellationToken = default);

    Task<TaskOperationResult> CancelAsync(DownloadTask task);

    Task<TaskOperationResult> RetryAsync(DownloadTask task, CancellationToken cancellationToken = default);

    Task<TaskOperationResult> PauseAsync(DownloadTask task);

    Task<TaskOperationResult> ResumeAsync(DownloadTask task);

    void PauseQueue();

    void ResumeQueue();

    Task<bool> RemoveAsync(DownloadTask task, bool deleteDownloadedFiles = false);

    Task<int> ClearCompletedAsync();

    Task StopAsync(CancellationToken cancellationToken = default);
}

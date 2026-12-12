namespace IDM_UltraV3Pro.Models;

public enum DownloadStatus
{
    Created,
    Queued,
    Resolving,
    WaitingForDependency,
    Downloading,
    Paused,
    PostProcessing,
    Completed,
    Failed,
    Cancelled
}

using IDM_UltraV3Pro.Models;

namespace IDM_UltraV3Pro.Downloads;

public static class DownloadTaskStateMachine
{
    private static readonly IReadOnlyDictionary<DownloadStatus, HashSet<DownloadStatus>> AllowedTransitions =
        new Dictionary<DownloadStatus, HashSet<DownloadStatus>>
        {
            [DownloadStatus.Created] = new() { DownloadStatus.Queued, DownloadStatus.Cancelled },
            [DownloadStatus.Queued] = new() { DownloadStatus.Resolving, DownloadStatus.Cancelled },
            [DownloadStatus.Resolving] = new()
            {
                DownloadStatus.WaitingForDependency,
                DownloadStatus.Downloading,
                DownloadStatus.Failed,
                DownloadStatus.Cancelled
            },
            [DownloadStatus.WaitingForDependency] = new()
            {
                DownloadStatus.Queued,
                DownloadStatus.Resolving,
                DownloadStatus.Failed,
                DownloadStatus.Cancelled
            },
            [DownloadStatus.Downloading] = new()
            {
                DownloadStatus.Paused,
                DownloadStatus.PostProcessing,
                DownloadStatus.Completed,
                DownloadStatus.Failed,
                DownloadStatus.Cancelled
            },
            [DownloadStatus.Paused] = new()
            {
                DownloadStatus.Queued,
                DownloadStatus.Cancelled
            },
            [DownloadStatus.PostProcessing] = new()
            {
                DownloadStatus.Completed,
                DownloadStatus.Failed,
                DownloadStatus.Cancelled
            },
            [DownloadStatus.Completed] = new(),
            [DownloadStatus.Failed] = new() { DownloadStatus.Queued },
            [DownloadStatus.Cancelled] = new() { DownloadStatus.Queued }
        };

    public static bool CanTransition(DownloadStatus current, DownloadStatus next)
    {
        return current == next || AllowedTransitions[current].Contains(next);
    }

    public static void EnsureTransition(DownloadStatus current, DownloadStatus next)
    {
        if (!CanTransition(current, next))
        {
            throw new InvalidOperationException($"Invalid download state transition: {current} -> {next}.");
        }
    }
}

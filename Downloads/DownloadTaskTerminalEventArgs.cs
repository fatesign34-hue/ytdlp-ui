using IDM_UltraV3Pro.Models;

namespace IDM_UltraV3Pro.Downloads;

public sealed class DownloadTaskTerminalEventArgs : EventArgs
{
    public DownloadTaskTerminalEventArgs(DownloadTask task, DownloadEngineResult? result)
    {
        Task = task;
        Result = result;
    }

    public DownloadTask Task { get; }

    public DownloadEngineResult? Result { get; }
}

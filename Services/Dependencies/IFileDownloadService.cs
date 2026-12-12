using IDM_UltraV3Pro.Models.Dependencies;

namespace IDM_UltraV3Pro.Services.Dependencies;

public interface IFileDownloadService
{
    Task<FileDownloadResult> DownloadAsync(
        Uri source,
        string partialDestinationPath,
        long? expectedLength,
        IProgress<DependencyInstallProgress>? progress,
        string dependencyId,
        CancellationToken cancellationToken = default);
}

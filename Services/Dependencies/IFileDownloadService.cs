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

    /// <summary>Only the installer supplies a vetted descriptor, private staging path and managed cache.</summary>
    Task<FileDownloadResult> DownloadPackageAsync(
        DependencyDescriptor descriptor,
        string partialDestinationPath,
        string cacheDirectory,
        IProgress<DependencyInstallProgress>? progress,
        CancellationToken cancellationToken = default) =>
        DownloadAsync(descriptor.DownloadUri, partialDestinationPath, descriptor.ExpectedSizeBytes, progress, descriptor.Id, cancellationToken);
}

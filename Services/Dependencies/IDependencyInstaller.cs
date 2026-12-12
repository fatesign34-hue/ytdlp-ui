using IDM_UltraV3Pro.Models.Dependencies;

namespace IDM_UltraV3Pro.Services.Dependencies;

public interface IDependencyInstaller
{
    Task<IReadOnlyList<DependencyStatus>> CheckAllAsync(CancellationToken cancellationToken = default);

    Task<DependencyStatus> GetStatusAsync(string dependencyId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DependencyInstallResult>> InstallMissingAsync(
        bool includeOptional,
        IProgress<DependencyInstallProgress>? progress = null,
        CancellationToken cancellationToken = default);

    Task<DependencyInstallResult> InstallOrUpdateAsync(
        string dependencyId,
        IProgress<DependencyInstallProgress>? progress = null,
        CancellationToken cancellationToken = default);

    Task<DependencyInstallResult> RepairAsync(
        string dependencyId,
        IProgress<DependencyInstallProgress>? progress = null,
        CancellationToken cancellationToken = default);

    Task<DependencyInstallResult> ImportOfflineAsync(
        string dependencyId,
        string packagePath,
        IProgress<DependencyInstallProgress>? progress = null,
        CancellationToken cancellationToken = default);

    Task CancelAsync();
}

using IDM_UltraV3Pro.Models.Dependencies;
using IDM_UltraV3Pro.Services.Dependencies;

namespace IDM_UltraV3Pro.Core;

/// <summary>
/// Public dependency-management facade used by startup and UI workflows.
/// </summary>
public sealed class DependencyInstaller : IDependencyInstaller
{
    private readonly IDependencyInstaller _implementation;

    public DependencyInstaller(IDependencyInstaller implementation)
    {
        _implementation = implementation;
    }

    public Task<IReadOnlyList<DependencyStatus>> CheckAllAsync(CancellationToken cancellationToken = default) =>
        _implementation.CheckAllAsync(cancellationToken);

    public Task<DependencyStatus> GetStatusAsync(
        string dependencyId,
        CancellationToken cancellationToken = default) =>
        _implementation.GetStatusAsync(dependencyId, cancellationToken);

    public Task<IReadOnlyList<DependencyInstallResult>> InstallMissingAsync(
        bool includeOptional,
        IProgress<DependencyInstallProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        _implementation.InstallMissingAsync(includeOptional, progress, cancellationToken);

    public Task<DependencyInstallResult> InstallOrUpdateAsync(
        string dependencyId,
        IProgress<DependencyInstallProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        _implementation.InstallOrUpdateAsync(dependencyId, progress, cancellationToken);

    public Task<DependencyInstallResult> RepairAsync(
        string dependencyId,
        IProgress<DependencyInstallProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        _implementation.RepairAsync(dependencyId, progress, cancellationToken);

    public Task<DependencyInstallResult> ImportOfflineAsync(
        string dependencyId,
        string packagePath,
        IProgress<DependencyInstallProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        _implementation.ImportOfflineAsync(dependencyId, packagePath, progress, cancellationToken);

    public Task CancelAsync() => _implementation.CancelAsync();
}

using IDM_UltraV3Pro.Models.Dependencies;

namespace IDM_UltraV3Pro.Services.Dependencies;

public interface IDependencyManifestService
{
    Task<DependencyManifest> LoadAsync(CancellationToken cancellationToken = default);

    Task<DependencyDescriptor> GetAsync(string dependencyId, CancellationToken cancellationToken = default);
}

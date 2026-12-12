using IDM_UltraV3Pro.Models.Dependencies;

namespace IDM_UltraV3Pro.Services.Dependencies;

public interface IDependencyResolver
{
    Task<DependencyResolutionResult> ResolveAsync(
        string executableId,
        CancellationToken cancellationToken = default);

    void Invalidate();
}

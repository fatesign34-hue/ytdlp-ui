using IDM_UltraV3Pro.Models.Dependencies;

namespace IDM_UltraV3Pro.Services.Dependencies;

public interface IDependencyVersionService
{
    Task<DependencyValidationResult> ValidateAsync(
        DependencyDescriptor descriptor,
        string executablePath,
        CancellationToken cancellationToken = default);
}

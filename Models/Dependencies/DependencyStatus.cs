namespace IDM_UltraV3Pro.Models.Dependencies;

public sealed record DependencyStatus(
    DependencyDescriptor Descriptor,
    DependencyStatusKind Status,
    string? ExecutablePath,
    DependencyVersion? CurrentVersion,
    DependencyVersion TargetVersion,
    DependencyResolutionSource ResolutionSource,
    DependencyValidationResult? Validation,
    string? Message);

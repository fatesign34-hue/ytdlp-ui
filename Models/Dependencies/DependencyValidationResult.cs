namespace IDM_UltraV3Pro.Models.Dependencies;

public sealed record DependencyValidationResult(
    bool IsValid,
    string? ExecutablePath,
    DependencyVersion? DetectedVersion,
    bool ArchitectureMatches,
    AuthenticodeStatus AuthenticodeStatus,
    IReadOnlyList<string> MissingExecutables,
    string? ErrorCode,
    string? ErrorMessage);

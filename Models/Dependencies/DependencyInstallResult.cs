namespace IDM_UltraV3Pro.Models.Dependencies;

public sealed record DependencyInstallResult(
    string DependencyId,
    bool Success,
    bool Cancelled,
    bool RolledBack,
    string? InstalledPath,
    DependencyVersion? InstalledVersion,
    AuthenticodeStatus AuthenticodeStatus,
    string? ErrorCode,
    string? ErrorMessage,
    TimeSpan Duration);

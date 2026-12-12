namespace IDM_UltraV3Pro.Models.Dependencies;

public sealed record DependencyInstallProgress(
    string DependencyId,
    DependencyInstallStage Stage,
    long BytesReceived,
    long? TotalBytes,
    double? Percentage,
    string Message);

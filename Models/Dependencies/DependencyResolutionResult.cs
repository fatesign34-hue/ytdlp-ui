namespace IDM_UltraV3Pro.Models.Dependencies;

public sealed record DependencyResolutionResult(
    string DependencyId,
    string ExecutableId,
    string? ExecutablePath,
    DependencyResolutionSource Source,
    string? Message)
{
    public bool Found => !string.IsNullOrWhiteSpace(ExecutablePath);
}

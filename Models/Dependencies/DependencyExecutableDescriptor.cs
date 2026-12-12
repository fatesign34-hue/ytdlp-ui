namespace IDM_UltraV3Pro.Models.Dependencies;

public sealed class DependencyExecutableDescriptor
{
    public required string Id { get; init; }

    public required string RelativePath { get; init; }

    public IReadOnlyList<string> VersionArguments { get; init; } = new[] { "--version" };

    public required string VersionPattern { get; init; }
}

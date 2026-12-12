namespace IDM_UltraV3Pro.Models.Dependencies;

public sealed class DependencyManifest
{
    public int SchemaVersion { get; init; } = 1;

    public DateTimeOffset GeneratedAt { get; init; }

    public IReadOnlyList<DependencyDescriptor> Dependencies { get; init; } =
        Array.Empty<DependencyDescriptor>();
}

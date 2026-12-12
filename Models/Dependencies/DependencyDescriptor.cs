namespace IDM_UltraV3Pro.Models.Dependencies;

public sealed class DependencyDescriptor
{
    public required string Id { get; init; }

    public required string DisplayName { get; init; }

    public required string Version { get; init; }

    public required string MinimumVersion { get; init; }

    public required string Architecture { get; init; }

    public required Uri DownloadUri { get; init; }

    public required string FileName { get; init; }

    public DependencyArchiveType ArchiveType { get; init; }

    public required string ExecutableRelativePath { get; init; }

    public IReadOnlyList<string> VersionArguments { get; init; } = new[] { "--version" };

    public required string VersionPattern { get; init; }

    public IReadOnlyList<DependencyExecutableDescriptor> AdditionalExecutables { get; init; } =
        Array.Empty<DependencyExecutableDescriptor>();

    public required string Sha256 { get; init; }

    public long? ExpectedSizeBytes { get; init; }

    public required string LicenseName { get; init; }

    public required Uri LicenseUri { get; init; }

    public required Uri SourceUri { get; init; }

    public bool Required { get; init; }

    public required string UpdateChannel { get; init; }

    public bool StripSingleRootDirectory { get; init; }

    public bool AllowDowngrade { get; init; }
}

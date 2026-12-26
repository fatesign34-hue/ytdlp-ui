using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using IDM_UltraV3Pro.Models.Dependencies;
using IDM_UltraV3Pro.Services.Paths;

namespace IDM_UltraV3Pro.Services.Dependencies;

public sealed class DependencyManifestService : IDependencyManifestService
{
    private readonly IApplicationPathService _paths;
    private readonly TrustedDownloadSourcePolicy _sourcePolicy;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private DependencyManifest? _manifest;

    public DependencyManifestService(
        IApplicationPathService paths,
        TrustedDownloadSourcePolicy sourcePolicy)
    {
        _paths = paths;
        _sourcePolicy = sourcePolicy;
    }

    public async Task<DependencyManifest> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (_manifest is not null)
        {
            return _manifest;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_manifest is not null)
            {
                return _manifest;
            }

            string manifestPath = Path.Combine(_paths.ApplicationDirectory, "Resources", "dependencies.json");
            if (!File.Exists(manifestPath))
            {
                throw new FileNotFoundException("The bundled dependency manifest was not found.", manifestPath);
            }

            JsonSerializerOptions options = new()
            {
                PropertyNameCaseInsensitive = true
            };
            options.Converters.Add(new JsonStringEnumConverter());

            await using FileStream stream = new(
                manifestPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                81920,
                FileOptions.Asynchronous | FileOptions.SequentialScan);

            DependencyManifest? manifest = await JsonSerializer.DeserializeAsync<DependencyManifest>(
                    stream,
                    options,
                    cancellationToken)
                .ConfigureAwait(false);

            _manifest = Validate(manifest ?? throw new InvalidDataException("The dependency manifest is empty."));
            return _manifest;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<DependencyDescriptor> GetAsync(
        string dependencyId,
        CancellationToken cancellationToken = default)
    {
        DependencyManifest manifest = await LoadAsync(cancellationToken).ConfigureAwait(false);
        return manifest.Dependencies.FirstOrDefault(
                   descriptor => string.Equals(descriptor.Id, dependencyId, StringComparison.OrdinalIgnoreCase))
               ?? throw new KeyNotFoundException($"Dependency '{dependencyId}' is not present in the bundled manifest.");
    }

    private DependencyManifest Validate(DependencyManifest manifest)
    {
        if (manifest.SchemaVersion != 1)
        {
            throw new InvalidDataException($"Unsupported dependency manifest schema: {manifest.SchemaVersion}.");
        }

        if (manifest.Dependencies.Count == 0)
        {
            throw new InvalidDataException("The dependency manifest contains no dependencies.");
        }

        HashSet<string> executableIds = new(StringComparer.OrdinalIgnoreCase);
        foreach (DependencyDescriptor descriptor in manifest.Dependencies)
        {
            ValidateDescriptor(descriptor, executableIds);
        }

        return manifest;
    }

    private void ValidateDescriptor(DependencyDescriptor descriptor, ISet<string> executableIds)
    {
        if (!Regex.IsMatch(descriptor.Id, @"\A[A-Za-z0-9][A-Za-z0-9._-]*\z") || descriptor.Id.EndsWith('.')
            || descriptor.ExpectedSizeBytes is <= 0)
        {
            throw new InvalidDataException("Invalid dependency identifier or package size.");
        }

        if (!executableIds.Add(descriptor.Id))
        {
            throw new InvalidDataException($"Duplicate dependency or executable id: {descriptor.Id}.");
        }

        if (!string.Equals(descriptor.Architecture, "x64", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Dependency '{descriptor.Id}' has unsupported architecture '{descriptor.Architecture}'.");
        }

        _ = DependencyVersion.Parse(descriptor.Version);
        _ = DependencyVersion.Parse(descriptor.MinimumVersion);

        if (!_sourcePolicy.IsAllowedInitialUri(descriptor.DownloadUri))
        {
            throw new InvalidDataException($"Dependency '{descriptor.Id}' uses an untrusted download URI.");
        }

        ValidateHttpsUri(descriptor.SourceUri, descriptor.Id, "source");
        ValidateHttpsUri(descriptor.LicenseUri, descriptor.Id, "license");

        if (!Regex.IsMatch(descriptor.Sha256, "^[0-9a-fA-F]{64}$"))
        {
            throw new InvalidDataException($"Dependency '{descriptor.Id}' has an invalid SHA-256 value.");
        }

        ValidateRelativePath(descriptor.FileName, descriptor.Id);
        if (!string.Equals(descriptor.FileName, Path.GetFileName(descriptor.FileName), StringComparison.Ordinal)
            || descriptor.FileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new InvalidDataException($"Dependency '{descriptor.Id}' has an unsafe file name.");
        }

        ValidateRelativePath(descriptor.ExecutableRelativePath, descriptor.Id);
        _ = new Regex(descriptor.VersionPattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        foreach (DependencyExecutableDescriptor executable in descriptor.AdditionalExecutables)
        {
            if (!executableIds.Add(executable.Id))
            {
                throw new InvalidDataException($"Duplicate dependency or executable id: {executable.Id}.");
            }

            ValidateRelativePath(executable.RelativePath, executable.Id);
            _ = new Regex(executable.VersionPattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        }
    }

    private static void ValidateHttpsUri(Uri uri, string dependencyId, string purpose)
    {
        if (!uri.IsAbsoluteUri
            || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new InvalidDataException($"Dependency '{dependencyId}' has an invalid {purpose} URI.");
        }
    }

    private static void ValidateRelativePath(string relativePath, string executableId)
    {
        if (string.IsNullOrWhiteSpace(relativePath)
            || Path.IsPathRooted(relativePath)
            || relativePath.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                .Any(part => part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ')
                             || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
        {
            throw new InvalidDataException($"Executable '{executableId}' has an unsafe relative path.");
        }
    }
}

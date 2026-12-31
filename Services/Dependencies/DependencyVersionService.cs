using System.Text.RegularExpressions;
using IDM_UltraV3Pro.Models.Dependencies;

namespace IDM_UltraV3Pro.Services.Dependencies;

public sealed class DependencyVersionService : IDependencyVersionService
{
    private static readonly TimeSpan VersionTimeout = TimeSpan.FromSeconds(30);

    private readonly IProcessRunner _processRunner;
    private readonly IAuthenticodeVerificationService _authenticode;

    public DependencyVersionService(
        IProcessRunner processRunner,
        IAuthenticodeVerificationService authenticode)
    {
        _processRunner = processRunner;
        _authenticode = authenticode;
    }

    public async Task<DependencyValidationResult> ValidateAsync(
        DependencyDescriptor descriptor,
        string executablePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        string primaryPath = Path.GetFullPath(executablePath);
        if (!File.Exists(primaryPath))
        {
            return Invalid(primaryPath, "DEPENDENCY_MISSING", "Executable file does not exist.");
        }

        bool architectureMatches;
        try
        {
            architectureMatches = PortableExecutableInspector.IsX64(primaryPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or EndOfStreamException)
        {
            return Invalid(primaryPath, "ARCHITECTURE_READ_FAILED", exception.Message);
        }

        if (!architectureMatches)
        {
            return new DependencyValidationResult(
                false,
                primaryPath,
                null,
                false,
                _authenticode.Verify(primaryPath),
                Array.Empty<string>(),
                "ARCHITECTURE_MISMATCH",
                "Executable is not a Windows x64 PE file.");
        }

        // A pair shipped side by side may be configured in a folder other than the archive's bin/.
        string CompanionPath(DependencyExecutableDescriptor additional)
        {
            string primaryRelative = descriptor.ExecutableRelativePath.Replace('/', Path.DirectorySeparatorChar);
            string companionRelative = additional.RelativePath.Replace('/', Path.DirectorySeparatorChar);
            return string.Equals(Path.GetDirectoryName(primaryRelative), Path.GetDirectoryName(companionRelative),
                StringComparison.OrdinalIgnoreCase)
                ? Path.Combine(Path.GetDirectoryName(primaryPath)!, Path.GetFileName(companionRelative))
                : Path.Combine(GetInstallRoot(primaryPath, primaryRelative), companionRelative);
        }

        List<string> missingExecutables = new();
        foreach (DependencyExecutableDescriptor additional in descriptor.AdditionalExecutables)
        {
            string additionalPath = CompanionPath(additional);
            if (!File.Exists(additionalPath))
            {
                missingExecutables.Add(additional.Id);
                continue;
            }

            bool companionIsX64;
            try
            {
                companionIsX64 = PortableExecutableInspector.IsX64(additionalPath);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return Invalid(primaryPath, "ARCHITECTURE_READ_FAILED", exception.Message);
            }

            if (!companionIsX64)
            {
                return new DependencyValidationResult(
                    false,
                    primaryPath,
                    null,
                    false,
                    _authenticode.Verify(primaryPath),
                    Array.Empty<string>(),
                    "ARCHITECTURE_MISMATCH",
                    $"Additional executable '{additional.Id}' is not Windows x64.");
            }
        }

        if (missingExecutables.Count > 0)
        {
            return new DependencyValidationResult(
                false,
                primaryPath,
                null,
                true,
                _authenticode.Verify(primaryPath),
                missingExecutables,
                "DEPENDENCY_INCOMPLETE",
                $"Missing executable(s): {string.Join(", ", missingExecutables)}.");
        }

        ProcessResult processResult = await _processRunner.RunAsync(
                new ProcessRequest
                {
                    FileName = primaryPath,
                    Arguments = descriptor.VersionArguments,
                    Timeout = VersionTimeout,
                    MaximumCapturedCharacters = 64 * 1024
                },
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        if (!processResult.IsSuccess)
        {
            string detail = processResult.StartError
                            ?? processResult.StandardError.Trim()
                            ?? "Version command failed.";
            return new DependencyValidationResult(
                false,
                primaryPath,
                null,
                true,
                _authenticode.Verify(primaryPath),
                Array.Empty<string>(),
                processResult.TimedOut ? "VERSION_TIMEOUT" : "VERSION_COMMAND_FAILED",
                detail);
        }

        DependencyVersion? detectedVersion = ParseVersion(
            processResult.StandardOutput + Environment.NewLine + processResult.StandardError,
            descriptor.VersionPattern);
        if (detectedVersion is null)
        {
            return new DependencyValidationResult(
                false,
                primaryPath,
                null,
                true,
                _authenticode.Verify(primaryPath),
                Array.Empty<string>(),
                "VERSION_PARSE_FAILED",
                "Version output did not match the fixed manifest pattern.");
        }

        DependencyVersion minimum = DependencyVersion.Parse(descriptor.MinimumVersion);
        bool meetsMinimum = detectedVersion >= minimum;
        if (meetsMinimum)
        {
            foreach (DependencyExecutableDescriptor additional in descriptor.AdditionalExecutables)
            {
                string additionalPath = CompanionPath(additional);
                ProcessResult additionalResult = await _processRunner.RunAsync(
                        new ProcessRequest
                        {
                            FileName = additionalPath,
                            Arguments = additional.VersionArguments,
                            Timeout = VersionTimeout,
                            MaximumCapturedCharacters = 64 * 1024
                        },
                        cancellationToken: cancellationToken)
                    .ConfigureAwait(false);

                DependencyVersion? additionalVersion = additionalResult.IsSuccess
                    ? ParseVersion(
                        additionalResult.StandardOutput + Environment.NewLine + additionalResult.StandardError,
                        additional.VersionPattern)
                    : null;

                if (additionalVersion is null || additionalVersion < minimum)
                {
                    return new DependencyValidationResult(
                        false,
                        primaryPath,
                        detectedVersion,
                        true,
                        _authenticode.Verify(primaryPath),
                        Array.Empty<string>(),
                        "ADDITIONAL_VERSION_INVALID",
                        $"Additional executable '{additional.Id}' failed version validation.");
                }
            }
        }

        return new DependencyValidationResult(
            meetsMinimum,
            primaryPath,
            detectedVersion,
            true,
            _authenticode.Verify(primaryPath),
            Array.Empty<string>(),
            meetsMinimum ? null : "VERSION_TOO_OLD",
            meetsMinimum ? null : $"Detected {detectedVersion}; minimum supported version is {minimum}.");
    }

    internal static DependencyVersion? ParseVersion(string output, string pattern)
    {
        string normalizedOutput = output
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n');
        Match match = Regex.Match(
            normalizedOutput,
            pattern,
            RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1));
        string value = match.Success ? match.Groups["version"].Value : string.Empty;
        return DependencyVersion.TryParse(value, out DependencyVersion? version) ? version : null;
    }

    private static string GetInstallRoot(string primaryPath, string relativePath)
    {
        string? current = primaryPath;
        int segmentCount = relativePath
            .Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar)
            .Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries)
            .Length;

        for (int index = 0; index < segmentCount; index++)
        {
            current = Path.GetDirectoryName(current)
                      ?? throw new InvalidDataException("Unable to determine dependency installation root.");
        }

        return current;
    }

    private DependencyValidationResult Invalid(string path, string errorCode, string errorMessage)
    {
        return new DependencyValidationResult(
            false,
            path,
            null,
            false,
            File.Exists(path) ? _authenticode.Verify(path) : AuthenticodeStatus.Unknown,
            Array.Empty<string>(),
            errorCode,
            errorMessage);
    }
}

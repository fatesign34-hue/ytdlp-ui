using IDM_UltraV3Pro.Infrastructure;
using IDM_UltraV3Pro.Logging;
using IDM_UltraV3Pro.Models.Dependencies;
using IDM_UltraV3Pro.Services.Paths;

namespace IDM_UltraV3Pro.Services.Dependencies;

public sealed class DependencyInstallerService : IDependencyInstaller
{
    private readonly IDependencyManifestService _manifestService;
    private readonly IDependencyResolver _resolver;
    private readonly IDependencyVersionService _versionService;
    private readonly IFileDownloadService _fileDownloadService;
    private readonly IArchiveExtractor _archiveExtractor;
    private readonly IHashVerificationService _hashVerification;
    private readonly IApplicationPathService _paths;
    private readonly ILoggingService _logging;
    private readonly SemaphoreSlim _operationGate = new(1, 1);
    private readonly object _cancellationSync = new();
    private CancellationTokenSource? _activeCancellation;

    public DependencyInstallerService(
        IDependencyManifestService manifestService,
        IDependencyResolver resolver,
        IDependencyVersionService versionService,
        IFileDownloadService fileDownloadService,
        IArchiveExtractor archiveExtractor,
        IHashVerificationService hashVerification,
        IApplicationPathService paths,
        ILoggingService logging)
    {
        _manifestService = manifestService;
        _resolver = resolver;
        _versionService = versionService;
        _fileDownloadService = fileDownloadService;
        _archiveExtractor = archiveExtractor;
        _hashVerification = hashVerification;
        _paths = paths;
        _logging = logging;
    }

    public async Task<IReadOnlyList<DependencyStatus>> CheckAllAsync(
        CancellationToken cancellationToken = default)
    {
        DependencyManifest manifest = await _manifestService.LoadAsync(cancellationToken).ConfigureAwait(false);
        Task<DependencyStatus>[] checks = manifest.Dependencies
            .Select(descriptor => GetStatusCoreAsync(descriptor, cancellationToken))
            .ToArray();
        return await Task.WhenAll(checks).ConfigureAwait(false);
    }

    public async Task<DependencyStatus> GetStatusAsync(
        string dependencyId,
        CancellationToken cancellationToken = default)
    {
        DependencyDescriptor descriptor = await _manifestService.GetAsync(dependencyId, cancellationToken)
            .ConfigureAwait(false);
        return await GetStatusCoreAsync(descriptor, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<DependencyInstallResult>> InstallMissingAsync(
        bool includeOptional,
        IProgress<DependencyInstallProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<DependencyStatus> statuses = await CheckAllAsync(cancellationToken).ConfigureAwait(false);
        List<DependencyInstallResult> results = new();

        foreach (DependencyStatus status in statuses.Where(status =>
                     (status.Descriptor.Required || includeOptional)
                     && status.Status != DependencyStatusKind.Ready))
        {
            cancellationToken.ThrowIfCancellationRequested();
            results.Add(await InstallOrUpdateAsync(status.Descriptor.Id, progress, cancellationToken)
                .ConfigureAwait(false));
            if (results[^1].Cancelled)
            {
                break;
            }
        }

        return results;
    }

    public async Task<DependencyInstallResult> InstallOrUpdateAsync(
        string dependencyId,
        IProgress<DependencyInstallProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        DependencyStatus status = await GetStatusAsync(dependencyId, cancellationToken).ConfigureAwait(false);
        if (status.Status == DependencyStatusKind.Ready)
        {
            return new DependencyInstallResult(
                dependencyId,
                true,
                false,
                false,
                status.ExecutablePath,
                status.CurrentVersion,
                status.Validation?.AuthenticodeStatus ?? AuthenticodeStatus.Unknown,
                null,
                UiText.Get("Verified"),
                TimeSpan.Zero);
        }

        return await ExecuteInstallAsync(status.Descriptor, null, progress, cancellationToken).ConfigureAwait(false);
    }

    public async Task<DependencyInstallResult> RepairAsync(
        string dependencyId,
        IProgress<DependencyInstallProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        DependencyDescriptor descriptor = await _manifestService.GetAsync(dependencyId, cancellationToken)
            .ConfigureAwait(false);
        return await ExecuteInstallAsync(descriptor, null, progress, cancellationToken).ConfigureAwait(false);
    }

    public async Task<DependencyInstallResult> ImportOfflineAsync(
        string dependencyId,
        string packagePath,
        IProgress<DependencyInstallProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packagePath);
        DependencyDescriptor descriptor = await _manifestService.GetAsync(dependencyId, cancellationToken)
            .ConfigureAwait(false);
        return await ExecuteInstallAsync(
                descriptor,
                Path.GetFullPath(packagePath),
                progress,
                cancellationToken)
            .ConfigureAwait(false);
    }

    public Task CancelAsync()
    {
        lock (_cancellationSync)
        {
            _activeCancellation?.Cancel();
        }

        return Task.CompletedTask;
    }

    private async Task<DependencyStatus> GetStatusCoreAsync(
        DependencyDescriptor descriptor,
        CancellationToken cancellationToken)
    {
        DependencyVersion target = DependencyVersion.Parse(descriptor.Version);
        DependencyResolutionResult resolution = await _resolver.ResolveAsync(descriptor.Id, cancellationToken)
            .ConfigureAwait(false);
        if (!resolution.Found)
        {
            return new DependencyStatus(
                descriptor,
                DependencyStatusKind.Missing,
                null,
                null,
                target,
                resolution.Source,
                null,
                resolution.Message);
        }

        DependencyValidationResult validation = await _versionService.ValidateAsync(
                descriptor,
                resolution.ExecutablePath!,
                cancellationToken)
            .ConfigureAwait(false);

        // An invalid explicit override must remain diagnosable, but it must not hide a
        // healthy application-managed version installed by Repair/InstallMissing.
        if (!validation.IsValid && resolution.Source == DependencyResolutionSource.UserConfigured)
        {
            string managedPath = Path.Combine(
                _paths.ToolsDirectory,
                descriptor.Id,
                "current",
                descriptor.ExecutableRelativePath);
            if (File.Exists(managedPath)
                && !string.Equals(
                    Path.GetFullPath(managedPath),
                    Path.GetFullPath(resolution.ExecutablePath!),
                    StringComparison.OrdinalIgnoreCase))
            {
                DependencyValidationResult managedValidation = await _versionService.ValidateAsync(
                        descriptor,
                        managedPath,
                        cancellationToken)
                    .ConfigureAwait(false);
                if (managedValidation.IsValid)
                {
                    var managed = new DependencyResolutionResult(
                        descriptor.Id,
                        descriptor.Id,
                        Path.GetFullPath(managedPath),
                        DependencyResolutionSource.ManagedTools,
                        UiText.Get("ToolFallback"));
                    if (_resolver is DependencyResolver resolver)
                    {
                        resolver.UseVerifiedFallback(resolution, managed);
                    }

                    resolution = managed;
                    validation = managedValidation;
                }
            }
        }

        if (!validation.IsValid)
        {
            DependencyStatusKind invalidStatus = validation.ErrorCode == "VERSION_TOO_OLD"
                ? DependencyStatusKind.Outdated
                : DependencyStatusKind.Invalid;
            return new DependencyStatus(
                descriptor,
                invalidStatus,
                resolution.ExecutablePath,
                validation.DetectedVersion,
                target,
                resolution.Source,
                validation,
                validation.ErrorMessage);
        }

        DependencyStatusKind kind = validation.DetectedVersion! < target
            ? DependencyStatusKind.Outdated
            : DependencyStatusKind.Ready;
        string? message = validation.DetectedVersion! > target && !descriptor.AllowDowngrade
            ? UiText.Get("ToolNewer")
            : resolution.Message;

        return new DependencyStatus(
            descriptor,
            kind,
            resolution.ExecutablePath,
            validation.DetectedVersion,
            target,
            resolution.Source,
            validation,
            message);
    }

    private async Task<DependencyInstallResult> ExecuteInstallAsync(
        DependencyDescriptor descriptor,
        string? offlinePackagePath,
        IProgress<DependencyInstallProgress>? progress,
        CancellationToken cancellationToken)
    {
        DateTimeOffset startedAt = DateTimeOffset.Now;
        await _operationGate.WaitAsync(cancellationToken).ConfigureAwait(false);

        using CancellationTokenSource operationCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        lock (_cancellationSync)
        {
            _activeCancellation = operationCancellation;
        }

        string workingRoot = Path.Combine(
            _paths.TempDirectory,
            $"dependency-{descriptor.Id}-{Guid.NewGuid():N}");
        bool rolledBack = false;
        bool ownsWorkingRoot = false;

        try
        {
            using DependencyInstallLock installLock = await DependencyInstallLock.AcquireAsync(operationCancellation.Token)
                .ConfigureAwait(false);

            progress?.Report(Progress(descriptor.Id, DependencyInstallStage.Checking, UiText.Get("Checking")));
            DependencyCheckpoint.CheckPath(_paths.TempDirectory);
            if (Directory.Exists(workingRoot))
            {
                throw new TransferRejectedException("UNSAFE_CACHE", "ToolStorage");
            }

            Directory.CreateDirectory(workingRoot);
            EnsureNotReparsePoint(workingRoot);
            ownsWorkingRoot = true;
            string verifiedPackage = await ObtainVerifiedPackageAsync(
                    descriptor,
                    offlinePackagePath,
                    workingRoot,
                    progress,
                    operationCancellation.Token)
                .ConfigureAwait(false);

            string payloadDirectory = Path.Combine(workingRoot, "payload");
            await PreparePayloadAsync(
                    descriptor,
                    verifiedPackage,
                    payloadDirectory,
                    progress,
                    operationCancellation.Token)
                .ConfigureAwait(false);

            string stagedExecutable = Path.Combine(payloadDirectory, descriptor.ExecutableRelativePath);
            progress?.Report(Progress(
                descriptor.Id,
                DependencyInstallStage.VerifyingExecutable,
                UiText.Get("ToolVerifyProgram")));
            DependencyValidationResult stagedValidation = await _versionService.ValidateAsync(
                    descriptor,
                    stagedExecutable,
                    operationCancellation.Token)
                .ConfigureAwait(false);
            operationCancellation.Token.ThrowIfCancellationRequested();
            if (!stagedValidation.IsValid || !DependencyVersion.Parse(descriptor.Version).Equals(stagedValidation.DetectedVersion))
            {
                throw new DependencyInstallException(
                    stagedValidation.ErrorCode ?? "POST_DOWNLOAD_VALIDATION_FAILED",
                    stagedValidation.ErrorMessage ?? "Downloaded dependency failed validation.");
            }

            progress?.Report(Progress(descriptor.Id, DependencyInstallStage.Installing, UiText.Get("Installing")));
            var (installedExecutable, installedValidation) = await ActivateAsync(
                descriptor, payloadDirectory, () => rolledBack = true, operationCancellation.Token).ConfigureAwait(false);

            progress?.Report(Progress(descriptor.Id, DependencyInstallStage.Completed, UiText.Get("Verified")));
            _logging.Information(
                "DependencyInstaller",
                $"Installed '{descriptor.Id}' version {installedValidation.DetectedVersion}; Authenticode={installedValidation.AuthenticodeStatus}.");

            return new DependencyInstallResult(
                descriptor.Id,
                true,
                false,
                rolledBack,
                installedExecutable,
                installedValidation.DetectedVersion,
                installedValidation.AuthenticodeStatus,
                null,
                null,
                DateTimeOffset.Now - startedAt);
        }
        catch (OperationCanceledException) when (operationCancellation.IsCancellationRequested)
        {
            progress?.Report(Progress(descriptor.Id, DependencyInstallStage.Cancelled, UiText.Get("Cancelled")));
            return new DependencyInstallResult(
                descriptor.Id,
                false,
                true,
                rolledBack,
                null,
                null,
                AuthenticodeStatus.Unknown,
                "CANCELLED",
                "Dependency installation was cancelled.",
                DateTimeOffset.Now - startedAt);
        }
        catch (Exception exception)
        {
            string errorCode = exception switch
            {
                DependencyInstallException installException => installException.ErrorCode,
                TransferRejectedException rejected => rejected.Code,
                _ => "INSTALL_FAILED"
            };
            string errorMessage = exception is TransferRejectedException
                ? UiText.Get(exception.Message) : SensitiveDataRedactor.Redact(exception.Message);
            progress?.Report(Progress(descriptor.Id, DependencyInstallStage.Failed, errorMessage));
            _logging.Error("DependencyInstaller", $"Installation failed for '{descriptor.Id}'.", exception);
            return new DependencyInstallResult(
                descriptor.Id,
                false,
                false,
                rolledBack,
                null,
                null,
                AuthenticodeStatus.Unknown,
                errorCode,
                errorMessage,
                DateTimeOffset.Now - startedAt);
        }
        finally
        {
            if (ownsWorkingRoot)
            {
                SafeDeleteDirectory(workingRoot, _paths.TempDirectory);
            }

            lock (_cancellationSync)
            {
                if (ReferenceEquals(_activeCancellation, operationCancellation))
                {
                    _activeCancellation = null;
                }
            }

            _operationGate.Release();
        }
    }

    private async Task<string> ObtainVerifiedPackageAsync(
        DependencyDescriptor descriptor,
        string? offlinePackagePath,
        string workingRoot,
        IProgress<DependencyInstallProgress>? progress,
        CancellationToken cancellationToken)
    {
        string workingPackage = Path.Combine(workingRoot, descriptor.FileName);

        if (offlinePackagePath is not null)
        {
            if (!File.Exists(offlinePackagePath))
            {
                throw new DependencyInstallException("OFFLINE_FILE_MISSING", "Selected offline package does not exist.");
            }

            await CopyFileAsync(offlinePackagePath, workingPackage, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            string cacheDirectory = Path.Combine(_paths.CacheDirectory, "Dependencies");
            Directory.CreateDirectory(cacheDirectory);
            DependencyCheckpoint.CheckPath(cacheDirectory);
            string cachePackage = Path.Combine(cacheDirectory, descriptor.FileName);
            if (File.Exists(cachePackage))
            {
                EnsureNotReparsePoint(cachePackage);
            }

            bool cacheValid = File.Exists(cachePackage)
                              && await _hashVerification.VerifySha256Async(
                                      cachePackage,
                                      descriptor.Sha256,
                                      cancellationToken)
                                  .ConfigureAwait(false);

            if (!cacheValid)
            {
                string partialPath = workingPackage + ".partial";
                FileDownloadResult download = await _fileDownloadService.DownloadPackageAsync(
                        descriptor,
                        partialPath,
                        cacheDirectory,
                        progress,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (!download.Success)
                {
                    if (download.Cancelled)
                    {
                        throw new OperationCanceledException(cancellationToken);
                    }

                    throw new DependencyInstallException(
                        download.ErrorCode ?? "DOWNLOAD_FAILED",
                        download.ErrorMessage ?? "Dependency download failed.");
                }

                progress?.Report(Progress(descriptor.Id, DependencyInstallStage.VerifyingHash, UiText.Get("ToolVerifyHash")));
                if (descriptor.ExpectedSizeBytes.HasValue && new FileInfo(partialPath).Length != descriptor.ExpectedSizeBytes)
                {
                    throw new DependencyInstallException("LENGTH_MISMATCH", UiText.Get("ToolLength"));
                }

                if (!await _hashVerification.VerifySha256Async(partialPath, descriptor.Sha256, cancellationToken)
                        .ConfigureAwait(false))
                {
                    File.Delete(partialPath);
                    throw new DependencyInstallException("HASH_MISMATCH", UiText.Get("ToolHash"));
                }

                File.Move(partialPath, cachePackage, true);
            }

            await CopyFileAsync(cachePackage, workingPackage, cancellationToken).ConfigureAwait(false);
        }

        if (descriptor.ExpectedSizeBytes.HasValue
            && new FileInfo(workingPackage).Length != descriptor.ExpectedSizeBytes.Value)
        {
            throw new DependencyInstallException("LENGTH_MISMATCH", UiText.Get("ToolLength"));
        }

        progress?.Report(Progress(descriptor.Id, DependencyInstallStage.VerifyingHash, UiText.Get("ToolVerifyHash")));
        if (!await _hashVerification.VerifySha256Async(workingPackage, descriptor.Sha256, cancellationToken)
                .ConfigureAwait(false))
        {
            throw new DependencyInstallException("HASH_MISMATCH", UiText.Get("ToolHash"));
        }

        return workingPackage;
    }

    private async Task PreparePayloadAsync(
        DependencyDescriptor descriptor,
        string packagePath,
        string payloadDirectory,
        IProgress<DependencyInstallProgress>? progress,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(payloadDirectory);
        progress?.Report(Progress(descriptor.Id, DependencyInstallStage.Extracting, UiText.Get("ToolPreparing")));

        switch (descriptor.ArchiveType)
        {
            case DependencyArchiveType.None:
                {
                    string destination = Path.Combine(payloadDirectory, descriptor.ExecutableRelativePath);
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    await CopyFileAsync(packagePath, destination, cancellationToken).ConfigureAwait(false);
                    break;
                }

            case DependencyArchiveType.Zip:
                await _archiveExtractor.ExtractZipAsync(
                        packagePath,
                        payloadDirectory,
                        descriptor.StripSingleRootDirectory,
                        cancellationToken)
                    .ConfigureAwait(false);
                break;

            default:
                throw new DependencyInstallException("ARCHIVE_UNSUPPORTED", $"Unsupported archive type: {descriptor.ArchiveType}.");
        }

        string executable = Path.Combine(payloadDirectory, descriptor.ExecutableRelativePath);
        if (!File.Exists(executable))
        {
            throw new DependencyInstallException(
                "EXECUTABLE_MISSING_AFTER_EXTRACTION",
                $"Expected executable '{descriptor.ExecutableRelativePath}' was not found after extraction.");
        }
    }

    private async Task<(string Path, DependencyValidationResult Validation)> ActivateAsync(
        DependencyDescriptor descriptor,
        string payloadDirectory,
        Action restored,
        CancellationToken cancellationToken)
    {
        string root = Path.Combine(_paths.ToolsDirectory, descriptor.Id);
        Directory.CreateDirectory(root);
        EnsureNotReparsePoint(_paths.ToolsDirectory);
        EnsureNotReparsePoint(root);
        string current = Path.Combine(root, "current");
        string previous = Path.Combine(root, "previous");
        string executable = Path.Combine(current, descriptor.ExecutableRelativePath);
        string versions = Path.Combine(root, "versions");
        var target = DependencyVersion.Parse(descriptor.Version);
        foreach (string directory in new[] { current, previous, versions }.Where(Directory.Exists))
        {
            EnsureNotReparsePoint(directory);
        }

        // Resolve the managed slot itself, not an override or a PATH installation.
        if (!descriptor.AllowDowngrade && File.Exists(executable))
        {
            EnsureNotReparsePoint(executable);
            var existing = await _versionService.ValidateAsync(descriptor, executable, cancellationToken).ConfigureAwait(false);
            if (existing.DetectedVersion is { } version && version > target)
            {
                throw new DependencyInstallException("DOWNGRADE_BLOCKED", $"Managed version {version} is newer than {target}.");
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        string? retired = null;
        bool movedCurrent = false;
        bool activated = false;
        DependencyValidationResult validation;
        try
        {
            if (Directory.Exists(current))
            {
                if (Directory.Exists(previous))
                {
                    Directory.CreateDirectory(versions);
                    string destination = Path.Combine(versions, $"previous-{Guid.NewGuid():N}");
                    await MoveSlotAsync(previous, destination, cancellationToken).ConfigureAwait(false);
                    retired = destination;
                }

                await MoveSlotAsync(current, previous, cancellationToken).ConfigureAwait(false);
                movedCurrent = true;
            }

            await MoveSlotAsync(payloadDirectory, current, cancellationToken).ConfigureAwait(false);
            activated = true;
            _resolver.Invalidate();
            validation = await _versionService.ValidateAsync(descriptor, executable, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (!validation.IsValid || !target.Equals(validation.DetectedVersion))
            {
                throw new DependencyInstallException("POST_INSTALL_VALIDATION_FAILED",
                    validation.ErrorMessage ?? "Installed version does not match the pinned manifest.");
            }
        }
        catch (Exception activationError)
        {
            // The original cancellation token must never interrupt recovery.
            try
            {
                if (activated)
                {
                    await MoveSlotAsync(current, payloadDirectory, CancellationToken.None).ConfigureAwait(false);
                }

                if (movedCurrent)
                {
                    await MoveSlotAsync(previous, current, CancellationToken.None).ConfigureAwait(false);
                }

                if (retired != null)
                {
                    await MoveSlotAsync(retired, previous, CancellationToken.None).ConfigureAwait(false);
                }
            }
            catch (Exception rollbackError) when (rollbackError is IOException or UnauthorizedAccessException)
            {
                _logging.Error("DependencyInstaller", "Activation failed before recovery.", activationError);
                throw new DependencyInstallException("ROLLBACK_FAILED", rollbackError.Message);
            }
            finally
            {
                _resolver.Invalidate();
            }

            if (movedCurrent)
            {
                restored();
            }

            throw;
        }

        try
        {
            CleanupRetiredVersions(root);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logging.Warning("DependencyInstaller", "Could not prune retired tool versions.", exception);
        }

        return (executable, validation);
    }

    // Windows can retain handles briefly after a version probe. Never change access
    // permissions or overwrite an existing slot. A persistent error must propagate.
    private static async Task MoveSlotAsync(string source, string destination, CancellationToken token)
    {
        for (int attempt = 0; ; attempt++)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                Directory.Move(source, destination);
                return;
            }
            catch (IOException error) when (attempt < 5 && (error.HResult & 0xffff) is 5 or 32 or 33)
            {
                await Task.Delay(50 << attempt, token).ConfigureAwait(false);
            }
        }
    }

    private static async Task CopyFileAsync(
        string sourcePath,
        string destinationPath,
        CancellationToken cancellationToken)
    {
        await using FileStream source = new(
            sourcePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            81920,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using FileStream destination = new(
            destinationPath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            81920,
            FileOptions.Asynchronous | FileOptions.WriteThrough);
        await source.CopyToAsync(destination, cancellationToken).ConfigureAwait(false);
        await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private static DependencyInstallProgress Progress(
        string dependencyId,
        DependencyInstallStage stage,
        string message)
    {
        return new DependencyInstallProgress(dependencyId, stage, 0, null, null, message);
    }

    private static void CleanupRetiredVersions(string dependencyRoot)
    {
        string versionsDirectory = Path.Combine(dependencyRoot, "versions");
        if (!Directory.Exists(versionsDirectory))
        {
            return;
        }

        foreach (DirectoryInfo directory in new DirectoryInfo(versionsDirectory)
                     .EnumerateDirectories("previous-*")
                     .OrderByDescending(directory => directory.CreationTimeUtc)
                     .Skip(3))
        {
            SafeDeleteDirectory(directory.FullName, versionsDirectory);
        }
    }

    private static void SafeDeleteDirectory(string path, string allowedRoot)
    {
        try
        {
            string fullPath = Path.GetFullPath(path);
            string root = Path.GetFullPath(allowedRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase) && Directory.Exists(fullPath))
            {
                Directory.Delete(fullPath, true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine($"Unable to clean dependency directory '{path}': {exception.Message}");
        }
    }

    private static void EnsureNotReparsePoint(string directory)
    {
        if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
        {
            throw new DependencyInstallException("REPARSE_POINT_REJECTED", "Dependency installation directory is a reparse point.");
        }
    }

    private sealed class DependencyInstallException : Exception
    {
        public DependencyInstallException(string errorCode, string message)
            : base(message)
        {
            ErrorCode = errorCode;
        }

        public string ErrorCode { get; }
    }
}

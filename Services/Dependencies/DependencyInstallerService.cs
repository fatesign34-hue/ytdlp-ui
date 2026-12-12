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
                "已安装版本满足固定清单要求。",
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
                    resolution = new DependencyResolutionResult(
                        descriptor.Id,
                        descriptor.Id,
                        Path.GetFullPath(managedPath),
                        DependencyResolutionSource.ManagedTools,
                        "自定义工具路径未通过验证，已使用应用管理版本。");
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
            ? "检测到比固定清单更新的版本；不会自动降级。"
            : null;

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

        try
        {
            using DependencyInstallLock installLock = await DependencyInstallLock.AcquireAsync(operationCancellation.Token)
                .ConfigureAwait(false);

            progress?.Report(Progress(descriptor.Id, DependencyInstallStage.Checking, "正在检查本地文件和固定清单…"));
            Directory.CreateDirectory(workingRoot);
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
                "正在验证架构、版本、配套程序和 Authenticode 状态…"));
            DependencyValidationResult stagedValidation = await _versionService.ValidateAsync(
                    descriptor,
                    stagedExecutable,
                    operationCancellation.Token)
                .ConfigureAwait(false);
            if (!stagedValidation.IsValid)
            {
                throw new DependencyInstallException(
                    stagedValidation.ErrorCode ?? "POST_DOWNLOAD_VALIDATION_FAILED",
                    stagedValidation.ErrorMessage ?? "Downloaded dependency failed validation.");
            }

            progress?.Report(Progress(descriptor.Id, DependencyInstallStage.Installing, "正在原子替换应用管理版本…"));
            (string installedExecutable, bool rollbackOccurred) = await InstallPayloadAsync(
                    descriptor,
                    payloadDirectory,
                    operationCancellation.Token)
                .ConfigureAwait(false);
            rolledBack = rollbackOccurred;

            _resolver.Invalidate();
            DependencyValidationResult installedValidation = await _versionService.ValidateAsync(
                    descriptor,
                    installedExecutable,
                    operationCancellation.Token)
                .ConfigureAwait(false);
            if (!installedValidation.IsValid)
            {
                rolledBack = await RollBackAsync(descriptor, progress, operationCancellation.Token).ConfigureAwait(false);
                throw new DependencyInstallException(
                    "POST_INSTALL_VALIDATION_FAILED",
                    installedValidation.ErrorMessage ?? "Installed dependency failed validation.");
            }

            progress?.Report(Progress(descriptor.Id, DependencyInstallStage.Completed, "安装和版本验证完成。"));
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
            progress?.Report(Progress(descriptor.Id, DependencyInstallStage.Cancelled, "依赖安装已取消。"));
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
            string errorCode = exception is DependencyInstallException installException
                ? installException.ErrorCode
                : "INSTALL_FAILED";
            string errorMessage = SensitiveDataRedactor.Redact(exception.Message);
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
            SafeDeleteDirectory(workingRoot, _paths.TempDirectory);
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
            string cachePackage = Path.Combine(cacheDirectory, descriptor.FileName);
            bool cacheValid = File.Exists(cachePackage)
                              && await _hashVerification.VerifySha256Async(
                                      cachePackage,
                                      descriptor.Sha256,
                                      cancellationToken)
                                  .ConfigureAwait(false);

            if (!cacheValid)
            {
                string partialPath = cachePackage + ".partial";
                FileDownloadResult download = await _fileDownloadService.DownloadAsync(
                        descriptor.DownloadUri,
                        partialPath,
                        descriptor.ExpectedSizeBytes,
                        progress,
                        descriptor.Id,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (!download.Success)
                {
                    if (download.Cancelled)
                    {
                        throw new OperationCanceledException(cancellationToken);
                    }

                    throw new DependencyInstallException(
                        "DOWNLOAD_FAILED",
                        download.ErrorMessage ?? "Dependency download failed.");
                }

                progress?.Report(Progress(descriptor.Id, DependencyInstallStage.VerifyingHash, "正在验证 SHA-256…"));
                if (!await _hashVerification.VerifySha256Async(partialPath, descriptor.Sha256, cancellationToken)
                        .ConfigureAwait(false))
                {
                    File.Delete(partialPath);
                    throw new DependencyInstallException("HASH_MISMATCH", "Downloaded package SHA-256 did not match the fixed manifest.");
                }

                File.Move(partialPath, cachePackage, true);
            }

            await CopyFileAsync(cachePackage, workingPackage, cancellationToken).ConfigureAwait(false);
        }

        if (descriptor.ExpectedSizeBytes.HasValue
            && new FileInfo(workingPackage).Length != descriptor.ExpectedSizeBytes.Value)
        {
            throw new DependencyInstallException("LENGTH_MISMATCH", "Dependency package length did not match the fixed manifest.");
        }

        progress?.Report(Progress(descriptor.Id, DependencyInstallStage.VerifyingHash, "正在验证 SHA-256…"));
        if (!await _hashVerification.VerifySha256Async(workingPackage, descriptor.Sha256, cancellationToken)
                .ConfigureAwait(false))
        {
            throw new DependencyInstallException("HASH_MISMATCH", "Dependency package SHA-256 did not match the fixed manifest.");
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
        progress?.Report(Progress(descriptor.Id, DependencyInstallStage.Extracting, "正在安全解压到独立临时目录…"));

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

    private async Task<(string ExecutablePath, bool RolledBack)> InstallPayloadAsync(
        DependencyDescriptor descriptor,
        string payloadDirectory,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string dependencyRoot = Path.Combine(_paths.ToolsDirectory, descriptor.Id);
        Directory.CreateDirectory(dependencyRoot);
        EnsureNotReparsePoint(dependencyRoot);

        string current = Path.Combine(dependencyRoot, "current");
        string previous = Path.Combine(dependencyRoot, "previous");
        bool movedCurrent = false;

        if (Directory.Exists(previous))
        {
            string versionsDirectory = Path.Combine(dependencyRoot, "versions");
            Directory.CreateDirectory(versionsDirectory);
            string retired = Path.Combine(versionsDirectory, $"previous-{DateTime.UtcNow:yyyyMMdd-HHmmssfff}-{Guid.NewGuid():N}");
            Directory.Move(previous, retired);
        }

        if (Directory.Exists(current))
        {
            EnsureNotReparsePoint(current);
            Directory.Move(current, previous);
            movedCurrent = true;
        }

        try
        {
            Directory.Move(payloadDirectory, current);
        }
        catch
        {
            if (movedCurrent && Directory.Exists(previous) && !Directory.Exists(current))
            {
                Directory.Move(previous, current);
            }

            throw;
        }

        await Task.CompletedTask.ConfigureAwait(false);
        CleanupRetiredVersions(dependencyRoot);
        return (Path.Combine(current, descriptor.ExecutableRelativePath), false);
    }

    private async Task<bool> RollBackAsync(
        DependencyDescriptor descriptor,
        IProgress<DependencyInstallProgress>? progress,
        CancellationToken cancellationToken)
    {
        progress?.Report(Progress(descriptor.Id, DependencyInstallStage.RollingBack, "安装后验证失败，正在回滚上一版本…"));
        cancellationToken.ThrowIfCancellationRequested();

        string dependencyRoot = Path.Combine(_paths.ToolsDirectory, descriptor.Id);
        string current = Path.Combine(dependencyRoot, "current");
        string previous = Path.Combine(dependencyRoot, "previous");
        if (!Directory.Exists(previous))
        {
            if (Directory.Exists(current))
            {
                EnsureNotReparsePoint(current);
                string invalid = Path.Combine(dependencyRoot, $"failed-{Guid.NewGuid():N}");
                Directory.Move(current, invalid);
                SafeDeleteDirectory(invalid, dependencyRoot);
                _resolver.Invalidate();
            }

            return false;
        }

        string failed = Path.Combine(dependencyRoot, $"failed-{Guid.NewGuid():N}");
        if (Directory.Exists(current))
        {
            Directory.Move(current, failed);
        }

        Directory.Move(previous, current);
        SafeDeleteDirectory(failed, dependencyRoot);
        _resolver.Invalidate();
        await Task.CompletedTask.ConfigureAwait(false);
        return true;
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

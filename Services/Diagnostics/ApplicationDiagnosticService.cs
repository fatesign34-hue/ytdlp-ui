using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using IDM_UltraV3Pro.Logging;
using IDM_UltraV3Pro.Models.Dependencies;
using IDM_UltraV3Pro.Services.Dependencies;
using IDM_UltraV3Pro.Services.Paths;
using IDM_UltraV3Pro.Services.Settings;

namespace IDM_UltraV3Pro.Services.Diagnostics;

public sealed class ApplicationDiagnosticService : IApplicationDiagnosticService
{
    private readonly IApplicationPathService _paths;
    private readonly ISettingsService _settings;
    private readonly IDependencyInstaller _dependencies;
    private readonly ILoggingService _logging;

    public ApplicationDiagnosticService(
        IApplicationPathService paths,
        ISettingsService settings,
        IDependencyInstaller dependencies,
        ILoggingService logging)
    {
        _paths = paths;
        _settings = settings;
        _dependencies = dependencies;
        _logging = logging;
    }

    public async Task ExportAsync(string destinationPath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        string destination = Path.GetFullPath(destinationPath);
        string? destinationDirectory = Path.GetDirectoryName(destination);
        if (destinationDirectory is null)
        {
            throw new IOException("诊断包输出路径无效。");
        }

        Directory.CreateDirectory(destinationDirectory);
        string temporary = destination + $".{Guid.NewGuid():N}.partial";
        try
        {
            IReadOnlyList<DependencyStatus> statuses = await _dependencies.CheckAllAsync(cancellationToken)
                .ConfigureAwait(false);
            object report = new
            {
                generatedAt = DateTimeOffset.Now,
                application = new
                {
                    name = "IDM Ultra V3 Pro",
                    version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(),
                    framework = RuntimeInformation.FrameworkDescription,
                    operatingSystem = RuntimeInformation.OSDescription,
                    architecture = RuntimeInformation.ProcessArchitecture.ToString()
                },
                paths = new
                {
                    applicationDirectoryWritable = IsDirectoryWritable(_paths.ApplicationDirectory),
                    toolsDirectoryExists = Directory.Exists(_paths.ToolsDirectory),
                    logsDirectoryExists = Directory.Exists(_paths.LogsDirectory)
                },
                settings = new
                {
                    schemaVersion = _settings.Current.SchemaVersion,
                    maxConcurrentDownloads = _settings.Current.MaxConcurrentDownloads,
                    fragmentThreads = _settings.Current.FragmentThreads,
                    useAria2 = _settings.Current.UseAria2,
                    cookiesEnabled = _settings.Current.EnableCookie,
                    clipboardMonitoringEnabled = _settings.Current.ClipboardMonitoringEnabled,
                    debugMode = _settings.Current.DebugMode
                },
                dependencies = statuses.Select(status => new
                {
                    id = status.Descriptor.Id,
                    status = status.Status.ToString(),
                    currentVersion = status.CurrentVersion?.ToString(),
                    targetVersion = status.TargetVersion.ToString(),
                    source = status.ResolutionSource.ToString(),
                    authenticode = status.Validation?.AuthenticodeStatus.ToString(),
                    message = SensitiveDataRedactor.Redact(status.Message ?? status.Validation?.ErrorMessage)
                })
            };

            await using FileStream output = new(
                temporary,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                81920,
                FileOptions.Asynchronous | FileOptions.WriteThrough);
            using (ZipArchive archive = new(output, ZipArchiveMode.Create, leaveOpen: true))
            {
                await WriteJsonEntryAsync(archive, "diagnostics.json", report, cancellationToken).ConfigureAwait(false);
                await WriteJsonEntryAsync(
                    archive,
                    "recent-log.json",
                    _logging.GetRecentEntries().Select(entry => new
                    {
                        entry.Timestamp,
                        level = entry.Level.ToString(),
                        entry.Category,
                        message = SensitiveDataRedactor.Redact(entry.Message),
                        entry.ExceptionType
                    }),
                    cancellationToken).ConfigureAwait(false);
                await WriteTextEntryAsync(
                    archive,
                    "privacy-note.txt",
                    "This package intentionally excludes settings files, cookie data, URLs, history, download paths, downloads and tokens.",
                    cancellationToken).ConfigureAwait(false);
            }

            await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            File.Move(temporary, destination, true);
        }
        finally
        {
            try
            {
                File.Delete(temporary);
            }
            catch (IOException)
            {
            }
        }
    }

    private static async Task WriteJsonEntryAsync<T>(
        ZipArchive archive,
        string name,
        T value,
        CancellationToken cancellationToken)
    {
        ZipArchiveEntry entry = archive.CreateEntry(name, CompressionLevel.Optimal);
        await using Stream stream = entry.Open();
        await JsonSerializer.SerializeAsync(
            stream,
            value,
            new JsonSerializerOptions { WriteIndented = true },
            cancellationToken).ConfigureAwait(false);
    }

    private static async Task WriteTextEntryAsync(
        ZipArchive archive,
        string name,
        string value,
        CancellationToken cancellationToken)
    {
        ZipArchiveEntry entry = archive.CreateEntry(name, CompressionLevel.Optimal);
        await using Stream stream = entry.Open();
        await using StreamWriter writer = new(stream, System.Text.Encoding.UTF8, 1024, leaveOpen: false);
        await writer.WriteAsync(value.AsMemory(), cancellationToken).ConfigureAwait(false);
    }

    private static bool IsDirectoryWritable(string directory)
    {
        try
        {
            return new DirectoryInfo(directory).Attributes.HasFlag(FileAttributes.ReadOnly) is false;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

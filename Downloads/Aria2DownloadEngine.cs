using System.Diagnostics;
using System.Globalization;
using IDM_UltraV3Pro.Logging;
using IDM_UltraV3Pro.Models;
using IDM_UltraV3Pro.Models.Dependencies;
using IDM_UltraV3Pro.Services.Dependencies;
using IDM_UltraV3Pro.Services.Settings;

namespace IDM_UltraV3Pro.Downloads;

public sealed class Aria2DownloadEngine : IDownloadEngine
{
    private readonly IDependencyResolver _dependencies;
    private readonly ISettingsService _settings;
    private readonly IProcessRunner _processRunner;
    private readonly DirectHttpDownloadEngine _fallback;

    public Aria2DownloadEngine(
        IDependencyResolver dependencies,
        ISettingsService settings,
        IProcessRunner processRunner,
        DirectHttpDownloadEngine fallback)
    {
        _dependencies = dependencies;
        _settings = settings;
        _processRunner = processRunner;
        _fallback = fallback;
    }

    public DownloadEngineType EngineType => DownloadEngineType.Aria2;

    public bool SupportsPause => false;

    public Task<MediaInfo?> GetMediaInfoAsync(
        DownloadTask task,
        CancellationToken cancellationToken = default) => Task.FromResult<MediaInfo?>(null);

    public async Task<DownloadEngineResult> DownloadAsync(
        DownloadTask task,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (task.DownloadMode != DownloadMode.DirectFile)
        {
            return DownloadEngineResult.Failed("unsupported_mode", "aria2 仅用于明确的普通文件直链，不用于网页媒体解析。");
        }

        if (!UrlValidator.TryValidateHttps(task.Url, out Uri? uri, out string validationError))
        {
            return DownloadEngineResult.Failed("invalid_url", validationError);
        }

        DependencyResolutionResult resolved = await _dependencies.ResolveAsync("aria2", cancellationToken)
            .ConfigureAwait(false);
        if (!resolved.Found)
        {
            task.AppendInfo("未找到 aria2，已安全降级为内置 HTTPS 下载器。");
            return await _fallback.DownloadAsync(task, progress, cancellationToken).ConfigureAwait(false);
        }

        string folder;
        try
        {
            folder = DownloadDirectoryValidator.EnsureWritable(task.SaveFolder);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return DownloadEngineResult.Failed("download_directory", exception.Message);
        }

        string rawName = Uri.UnescapeDataString(Path.GetFileName(uri!.AbsolutePath));
        string outputPath = FileNameSanitizer.GetNonConflictingPath(
            folder,
            FileNameSanitizer.Sanitize(rawName, "download.bin"));
        int connections = Math.Clamp(_settings.Current.Aria2Connections, 1, 16);
        List<string> arguments = new()
        {
            "--allow-overwrite=false",
            "--auto-file-renaming=false",
            "--check-integrity=true",
            "--continue=true",
            "--console-log-level=notice",
            "--download-result=full",
            "--file-allocation=none",
            "--max-tries=3",
            "--retry-wait=2",
            "--summary-interval=1",
            "--max-connection-per-server", connections.ToString(CultureInfo.InvariantCulture),
            "--split", connections.ToString(CultureInfo.InvariantCulture),
            "--min-split-size", "1M",
            "--dir", folder,
            "--out", Path.GetFileName(outputPath),
            "--",
            task.Url
        };

        Stopwatch stopwatch = Stopwatch.StartNew();
        ProcessResult result = await _processRunner.RunAsync(
            new ProcessRequest
            {
                FileName = resolved.ExecutablePath!,
                Arguments = arguments,
                WorkingDirectory = folder,
                Timeout = TimeSpan.FromHours(24),
                MaximumCapturedCharacters = 1024 * 1024
            },
            line =>
            {
                if (Aria2ProgressParser.TryParse(line.Text, out DownloadProgress parsed))
                {
                    progress?.Report(parsed);
                }
                else if (line.Source == ProcessOutputSource.StandardError)
                {
                    task.AppendError(SensitiveDataRedactor.Redact(line.Text));
                }
            },
            cancellationToken).ConfigureAwait(false);

        if (result.WasCancelled || cancellationToken.IsCancellationRequested)
        {
            return DownloadEngineResult.Cancelled();
        }

        if (result.IsSuccess && File.Exists(outputPath))
        {
            long bytes = new FileInfo(outputPath).Length;
            return new DownloadEngineResult(
                DownloadEngineOutcome.Success,
                new[] { outputPath },
                bytes,
                bytes,
                stopwatch.Elapsed.TotalSeconds > 0 ? bytes / stopwatch.Elapsed.TotalSeconds : 0,
                SuccessfulItems: 1);
        }

        task.AppendInfo("aria2 未能完成下载，正在降级为内置 HTTPS 下载器。");
        TryDeleteAriaControlFile(outputPath + ".aria2");
        return await _fallback.DownloadAsync(task, progress, cancellationToken).ConfigureAwait(false);
    }

    private static void TryDeleteAriaControlFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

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
        string fileName = FileNameSanitizer.Sanitize(rawName, "download.bin");
        string partial = DirectFileOutput.NewPartialPath(folder);
        try
        {
            var result = await DownloadPartialAsync(task, resolved.ExecutablePath!, folder, partial, progress, cancellationToken)
                .ConfigureAwait(false);
            if (result.WasCancelled || cancellationToken.IsCancellationRequested)
            {
                return DownloadEngineResult.Cancelled();
            }

            if (result.IsSuccess && File.Exists(partial) && !File.Exists(partial + ".aria2"))
            {
                long bytes = new FileInfo(partial).Length;
                string outputPath = DirectFileOutput.Publish(partial, fileName);
                return new DownloadEngineResult(
                    DownloadEngineOutcome.Success,
                    new[] { outputPath },
                    bytes,
                    bytes,
                    result.Duration.TotalSeconds > 0 ? bytes / result.Duration.TotalSeconds : 0,
                    SuccessfulItems: 1);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return DownloadEngineResult.Failed("aria2_output", exception.Message);
        }
        finally
        {
            CleanPartial(task, partial);
            CleanPartial(task, partial + ".aria2");
        }

        task.AppendInfo("aria2 未能完成下载，正在降级为内置 HTTPS 下载器。");
        return await _fallback.DownloadAsync(task, progress, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ProcessResult> DownloadPartialAsync(
        DownloadTask task, string executable, string folder, string partial, IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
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
            "--out", Path.GetFileName(partial),
            "--",
            task.Url
        };

        return await _processRunner.RunAsync(
            new ProcessRequest
            {
                FileName = executable,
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
    }

    private static void CleanPartial(DownloadTask task, string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            task.AppendInfo($"无法清理 aria2 临时文件：{ex.GetType().Name}。");
        }
    }
}

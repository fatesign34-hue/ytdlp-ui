using System.Globalization;
using System.Text.Json;
using IDM_UltraV3Pro.Logging;
using IDM_UltraV3Pro.Models.Dependencies;
using IDM_UltraV3Pro.Services.Dependencies;

namespace IDM_UltraV3Pro.Downloads;

public sealed class FfmpegMediaProcessor : IMediaProcessor
{
    private readonly IDependencyResolver _dependencies;
    private readonly IProcessRunner _processRunner;
    private readonly ILoggingService _logging;

    public FfmpegMediaProcessor(
        IDependencyResolver dependencies,
        IProcessRunner processRunner,
        ILoggingService logging)
    {
        _dependencies = dependencies;
        _processRunner = processRunner;
        _logging = logging;
    }

    public async Task<MediaProbeResult> ProbeAsync(string inputPath, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string input = RequireInput(inputPath);
        DependencyResolutionResult ffprobe = await RequireDependencyAsync("ffprobe", cancellationToken)
            .ConfigureAwait(false);
        ProcessResult result = await _processRunner.RunAsync(
            new ProcessRequest
            {
                FileName = ffprobe.ExecutablePath!,
                Arguments = new[]
                {
                    "-v", "error",
                    "-print_format", "json",
                    "-show_format",
                    "-show_streams",
                    "--",
                    input
                },
                WorkingDirectory = Path.GetDirectoryName(input),
                Timeout = TimeSpan.FromMinutes(2),
                MaximumCapturedCharacters = 4 * 1024 * 1024
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        // ProcessRunner returns cancellation as a result, including before Process.Start.
        if (result.WasCancelled || cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }

        if (!result.IsSuccess)
        {
            throw new InvalidOperationException(
                "ffprobe 无法读取媒体信息：" + SensitiveDataRedactor.Redact(result.StandardError));
        }

        return ParseProbeJson(result.StandardOutput);
    }

    public Task<MediaProcessResult> RemuxAsync(
        string inputPath,
        string outputPath,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default) => RunFfmpegAsync(
            new[] { inputPath },
            outputPath,
            new[] { "-map", "0", "-c", "copy" },
            progress,
            cancellationToken);

    public Task<MediaProcessResult> MergeAsync(
        string videoPath,
        string audioPath,
        string outputPath,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default) => RunFfmpegAsync(
            new[] { videoPath, audioPath },
            outputPath,
            new[] { "-map", "0:v:0", "-map", "1:a:0", "-c", "copy", "-shortest" },
            progress,
            cancellationToken);

    public Task<MediaProcessResult> ConvertToMp4Async(
        string inputPath,
        string outputPath,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default) => RunFfmpegAsync(
            new[] { inputPath },
            EnsureExtension(outputPath, ".mp4"),
            new[] { "-c:v", "libx264", "-preset", "medium", "-crf", "20", "-c:a", "aac", "-b:a", "192k", "-movflags", "+faststart" },
            progress,
            cancellationToken);

    public Task<MediaProcessResult> ExtractAudioAsync(
        string inputPath,
        string outputPath,
        string audioFormat,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        (string Extension, IReadOnlyList<string> Arguments) options = audioFormat.Trim().ToLowerInvariant() switch
        {
            "m4a" or "aac" => (".m4a", new[] { "-vn", "-c:a", "aac", "-b:a", "192k" }),
            "opus" => (".opus", new[] { "-vn", "-c:a", "libopus", "-b:a", "160k" }),
            "flac" => (".flac", new[] { "-vn", "-c:a", "flac" }),
            "wav" => (".wav", new[] { "-vn", "-c:a", "pcm_s16le" }),
            _ => (".mp3", new[] { "-vn", "-c:a", "libmp3lame", "-q:a", "2" })
        };
        return RunFfmpegAsync(
            new[] { inputPath },
            EnsureExtension(outputPath, options.Extension),
            options.Arguments,
            progress,
            cancellationToken);
    }

    private async Task<MediaProcessResult> RunFfmpegAsync(
        IReadOnlyList<string> inputPaths,
        string requestedOutputPath,
        IReadOnlyList<string> operationArguments,
        IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return new MediaProcessResult(false, null, "cancelled", "操作已取消。", true);
        }

        string[] inputs;
        string outputPath;
        try
        {
            inputs = inputPaths.Select(RequireInput).ToArray();
            outputPath = PrepareOutputPath(requestedOutputPath, inputs);
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return new MediaProcessResult(false, null, "invalid_media_path", exception.Message);
        }

        DependencyResolutionResult ffmpeg;
        TimeSpan? duration = null;
        try
        {
            ffmpeg = await RequireDependencyAsync("ffmpeg", cancellationToken).ConfigureAwait(false);
            duration = (await ProbeAsync(inputs[0], cancellationToken).ConfigureAwait(false)).Duration;
        }
        catch (OperationCanceledException)
        {
            return new MediaProcessResult(false, null, "cancelled", "操作已取消。", true);
        }
        catch (Exception exception)
        {
            return new MediaProcessResult(false, null, "ffmpeg_dependency", exception.Message);
        }

        string extension = Path.GetExtension(outputPath);
        string temporaryPath = Path.Combine(
            Path.GetDirectoryName(outputPath)!,
            $".{Path.GetFileNameWithoutExtension(outputPath)}.{Guid.NewGuid():N}.tmp{extension}");
        List<string> arguments = new() { "-hide_banner", "-nostdin", "-y" };
        foreach (string input in inputs)
        {
            arguments.Add("-i");
            arguments.Add(input);
        }

        arguments.AddRange(operationArguments);
        arguments.AddRange(new[] { "-progress", "pipe:1", "-nostats", temporaryPath });

        try
        {
            ProcessResult result = await _processRunner.RunAsync(
                new ProcessRequest
                {
                    FileName = ffmpeg.ExecutablePath!,
                    Arguments = arguments,
                    WorkingDirectory = Path.GetDirectoryName(outputPath),
                    Timeout = TimeSpan.FromHours(24),
                    MaximumCapturedCharacters = 1024 * 1024
                },
                line => HandleOutput(line, duration, progress),
                cancellationToken).ConfigureAwait(false);

            if (result.WasCancelled || cancellationToken.IsCancellationRequested)
            {
                return new MediaProcessResult(false, null, "cancelled", "媒体处理已取消。", true);
            }

            if (!result.IsSuccess || !File.Exists(temporaryPath) || new FileInfo(temporaryPath).Length == 0)
            {
                return new MediaProcessResult(
                    false,
                    null,
                    result.TimedOut ? "timeout" : "ffmpeg_failed",
                    result.TimedOut
                        ? "FFmpeg 处理超时。"
                        : "FFmpeg 处理失败：" + LastLine(result.StandardError));
            }

            File.Move(temporaryPath, outputPath);
            return new MediaProcessResult(true, outputPath, null, null);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new MediaProcessResult(false, null, "output_failed", exception.Message);
        }
        finally
        {
            TryDeleteTemporary(temporaryPath);
        }
    }

    private void HandleOutput(
        ProcessOutputLine line,
        TimeSpan? duration,
        IProgress<DownloadProgress>? progress)
    {
        if (line.Source == ProcessOutputSource.StandardError)
        {
            _logging.Debug("FFmpeg", SensitiveDataRedactor.Redact(line.Text));
            return;
        }

        string[] pair = line.Text.Split('=', 2);
        if (pair.Length != 2)
        {
            return;
        }

        if ((pair[0] == "out_time_us" || pair[0] == "out_time_ms")
            && long.TryParse(pair[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out long microseconds))
        {
            TimeSpan elapsed = TimeSpan.FromTicks(microseconds * 10);
            double? percent = duration is { TotalSeconds: > 0 }
                ? Math.Clamp(elapsed.TotalSeconds * 100d / duration.Value.TotalSeconds, 0, 100)
                : null;
            progress?.Report(new DownloadProgress(Percentage: percent, Message: "FFmpeg 后处理", IsPostProcessing: true));
        }
        else if (pair[0] == "progress" && pair[1] == "end")
        {
            progress?.Report(new DownloadProgress(Percentage: 100, Message: "FFmpeg 后处理完成", IsPostProcessing: true));
        }
    }

    private async Task<DependencyResolutionResult> RequireDependencyAsync(
        string id,
        CancellationToken cancellationToken)
    {
        DependencyResolutionResult result = await _dependencies.ResolveAsync(id, cancellationToken).ConfigureAwait(false);
        if (!result.Found)
        {
            throw new FileNotFoundException(result.Message ?? $"缺少依赖：{id}。");
        }

        return result;
    }

    private static string RequireInput(string inputPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        string path = Path.GetFullPath(inputPath);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("输入媒体文件不存在。", path);
        }

        return path;
    }

    private static string PrepareOutputPath(string requestedOutputPath, IReadOnlyCollection<string> inputs)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestedOutputPath);
        string requested = Path.GetFullPath(requestedOutputPath);
        if (inputs.Contains(requested, StringComparer.OrdinalIgnoreCase))
        {
            throw new IOException("输出路径不能覆盖输入文件。");
        }

        string? directory = Path.GetDirectoryName(requested);
        if (directory is null)
        {
            throw new IOException("输出路径无效。");
        }

        DownloadDirectoryValidator.EnsureWritable(directory);
        return FileNameSanitizer.GetNonConflictingPath(directory, Path.GetFileName(requested));
    }

    private static string EnsureExtension(string path, string extension) =>
        string.Equals(Path.GetExtension(path), extension, StringComparison.OrdinalIgnoreCase)
            ? path
            : Path.ChangeExtension(path, extension);

    private static MediaProbeResult ParseProbeJson(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        TimeSpan? duration = null;
        long? size = null;
        string? formatName = null;
        if (root.TryGetProperty("format", out JsonElement format) && format.ValueKind == JsonValueKind.Object)
        {
            if (double.TryParse(GetString(format, "duration"), NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds)
                && seconds >= 0 && seconds < TimeSpan.MaxValue.TotalSeconds)
            {
                duration = TimeSpan.FromSeconds(seconds);
            }

            if (long.TryParse(GetString(format, "size"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsedSize)
                && parsedSize >= 0)
            {
                size = parsedSize;
            }

            formatName = GetString(format, "format_name");
        }

        List<MediaStreamInfo> streams = new();
        if (root.TryGetProperty("streams", out JsonElement streamElements)
            && streamElements.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement stream in streamElements.EnumerateArray())
            {
                if (stream.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                string? language = stream.TryGetProperty("tags", out JsonElement tags)
                    && tags.ValueKind == JsonValueKind.Object
                    ? GetString(tags, "language")
                    : null;
                streams.Add(new MediaStreamInfo(
                    GetInt(stream, "index") ?? -1,
                    GetString(stream, "codec_type"),
                    GetString(stream, "codec_name"),
                    GetInt(stream, "width"),
                    GetInt(stream, "height"),
                    GetInt(stream, "channels"),
                    language));
            }
        }

        return new MediaProbeResult(duration, size, formatName, streams);
    }

    private static string? GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static int? GetInt(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number
        && value.TryGetInt32(out int result) ? result : null;

    private static string LastLine(string value) => SensitiveDataRedactor.Redact(
        value.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .LastOrDefault() ?? "未知错误");

    private void TryDeleteTemporary(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logging.Warning("FFmpeg", $"Unable to remove temporary output ({exception.GetType().Name}).");
        }
    }
}

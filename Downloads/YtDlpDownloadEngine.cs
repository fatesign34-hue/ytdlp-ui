using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using IDM_UltraV3Pro.Infrastructure;
using IDM_UltraV3Pro.Logging;
using IDM_UltraV3Pro.Models;
using IDM_UltraV3Pro.Models.Dependencies;
using IDM_UltraV3Pro.Services.Dependencies;
using IDM_UltraV3Pro.Services.Paths;
using IDM_UltraV3Pro.Services.Settings;

namespace IDM_UltraV3Pro.Downloads;

public sealed class YtDlpDownloadEngine : IDownloadEngine
{
    private const string ProgressTemplate =
        "download:" + YtDlpProgressParser.DownloadPrefix +
        "%(progress.downloaded_bytes)s|%(progress.total_bytes,progress.total_bytes_estimate)s|" +
        "%(progress.speed)s|%(progress.eta)s|%(progress.fragment_index)s|%(progress.fragment_count)s";

    private readonly IDependencyResolver _dependencies;
    private readonly ISettingsService _settings;
    private readonly IApplicationPathService _paths;
    private readonly IProcessRunner _processRunner;
    private readonly ICookieArgumentProvider _cookies;
    private readonly ILoggingService _logging;
    internal YouTubeNetworkPolicy NetworkPolicy { get; init; } = YouTubeNetworkPolicy.SystemDefault;

    public YtDlpDownloadEngine(
        IDependencyResolver dependencies,
        ISettingsService settings,
        IApplicationPathService paths,
        IProcessRunner processRunner,
        ICookieArgumentProvider cookies,
        ILoggingService logging)
    {
        _dependencies = dependencies;
        _settings = settings;
        _paths = paths;
        _processRunner = processRunner;
        _cookies = cookies;
        _logging = logging;
    }

    public DownloadEngineType EngineType => DownloadEngineType.YtDlp;

    public bool SupportsPause => true;

    public async Task<MediaInfo?> GetMediaInfoAsync(
        DownloadTask task,
        CancellationToken cancellationToken = default)
    {
        if (!UrlValidator.TryValidateHttps(task.Url, out Uri? mediaUri, out string error))
        {
            throw new ArgumentException(error, nameof(task));
        }

        ResolvedTools tools = await ResolveToolsAsync(cancellationToken).ConfigureAwait(false);
        AppSettings settings = _settings.Current;
        await using ICookieArgumentLease cookieArguments =
            await _cookies.CreateArgumentsAsync(settings, cancellationToken).ConfigureAwait(false);
        List<string> arguments = BuildCommonArguments(tools, cookieArguments.Arguments, mediaUri!);
        arguments.Add("--dump-single-json");
        arguments.Add("--skip-download");
        AddPlaylistArguments(arguments, task);
        arguments.Add("--");
        arguments.Add(task.Url);

        ProcessResult result = await _processRunner.RunAsync(
            new ProcessRequest
            {
                FileName = tools.YtDlp,
                Arguments = arguments,
                WorkingDirectory = Directory.Exists(task.SaveFolder) ? task.SaveFolder : AppContext.BaseDirectory,
                Timeout = TimeSpan.FromMinutes(2),
                MaximumCapturedCharacters = 8 * 1024 * 1024
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();
        if (!result.IsSuccess)
        {
            if (!task.DownloadPlaylist && result.Started && YouTubeNetworkPolicy.AppliesTo(mediaUri!))
            {
                var (code, key) = YouTubeFailure.ClassifyKey(result);
                if (YouTubeFailure.StopsDownload(code))
                {
                    throw new MediaPreflightException(code, key);
                }
            }

            throw new InvalidOperationException(ClassifyError(result, mediaUri!).Message);
        }

        try
        {
            return ParseMediaInfo(result.StandardOutput);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            string diagnostic = result.OutputWasTruncated
                ? "metadata_truncated: yt-dlp metadata JSON 超出当前捕获上限，输出开头已丢失。"
                : "metadata_parse_error: yt-dlp metadata JSON 无法解析。";
            throw new InvalidDataException(diagnostic, exception);
        }
    }

    public async Task<DownloadEngineResult> DownloadAsync(
        DownloadTask task,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!UrlValidator.TryValidateHttps(task.Url, out Uri? mediaUri, out string validationError))
        {
            return DownloadEngineResult.Failed("invalid_url", validationError);
        }

        string saveFolder;
        ResolvedTools tools;
        AppSettings settings = _settings.Current;
        try
        {
            saveFolder = DownloadDirectoryValidator.EnsureWritable(task.SaveFolder);
            tools = await ResolveToolsAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return DownloadEngineResult.Cancelled();
        }
        catch (Exception exception)
        {
            return DownloadEngineResult.Failed("dependency_or_path", exception.Message);
        }

        ICookieArgumentLease cookieArguments;
        try
        {
            cookieArguments = await _cookies.CreateArgumentsAsync(settings, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return DownloadEngineResult.Cancelled();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return DownloadEngineResult.Failed("cookie_configuration", exception.Message);
        }

        await using ICookieArgumentLease ownedCookieArguments = cookieArguments;

        ConcurrentQueue<string> outputFiles = new();
        int reportedErrors = 0;
        List<string> arguments;
        try
        {
            arguments = BuildDownloadArguments(task, tools, settings, saveFolder, ownedCookieArguments.Arguments, mediaUri!);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return DownloadEngineResult.Failed("cookie_configuration", exception.Message);
        }

        ProcessResult processResult = await _processRunner.RunAsync(
            new ProcessRequest
            {
                FileName = tools.YtDlp,
                Arguments = arguments,
                WorkingDirectory = saveFolder,
                Timeout = TimeSpan.FromHours(24),
                MaximumCapturedCharacters = 2 * 1024 * 1024
            },
            line =>
            {
                if (YtDlpProgressParser.TryParse(line.Text, out DownloadProgress parsed))
                {
                    progress?.Report(parsed);
                    return;
                }

                if (line.Text.StartsWith(YtDlpProgressParser.OutputFilePrefix, StringComparison.Ordinal))
                {
                    string candidate = line.Text[YtDlpProgressParser.OutputFilePrefix.Length..].Trim();
                    if (Path.IsPathFullyQualified(candidate))
                    {
                        outputFiles.Enqueue(Path.GetFullPath(candidate));
                    }

                    return;
                }

                string sanitized = SensitiveDataRedactor.Redact(line.Text);
                if (line.Source == ProcessOutputSource.StandardError
                    && line.Text.Contains("ERROR:", StringComparison.OrdinalIgnoreCase))
                {
                    task.AppendError(sanitized);
                    Interlocked.Increment(ref reportedErrors);
                }
                else
                {
                    task.AppendLog(sanitized);
                }
            },
            cancellationToken).ConfigureAwait(false);

        if (processResult.WasCancelled || cancellationToken.IsCancellationRequested)
        {
            return DownloadEngineResult.Cancelled();
        }

        string[] existingFiles = outputFiles.Distinct(StringComparer.OrdinalIgnoreCase).Where(File.Exists).ToArray();
        long totalOutputBytes = SumFileSizes(existingFiles);
        double averageSpeed = processResult.Duration.TotalSeconds > 0
            ? totalOutputBytes / processResult.Duration.TotalSeconds
            : 0;

        if (processResult.IsSuccess && reportedErrors == 0 && existingFiles.Length > 0)
        {
            return new DownloadEngineResult(
                DownloadEngineOutcome.Success,
                existingFiles,
                totalOutputBytes,
                totalOutputBytes,
                averageSpeed,
                SuccessfulItems: existingFiles.Length);
        }

        if (existingFiles.Length > 0)
        {
            (string Code, string Message) error = ClassifyError(processResult, mediaUri!);
            return new DownloadEngineResult(
                DownloadEngineOutcome.PartialSuccess,
                existingFiles,
                totalOutputBytes,
                totalOutputBytes,
                averageSpeed,
                error.Code,
                $"{UiText.Get("Partial")} · {error.Message}",
                existingFiles.Length,
                Math.Max(1, reportedErrors));
        }

        (string Code, string Message) failure = ClassifyError(processResult, mediaUri!);
        return DownloadEngineResult.Failed(failure.Code, failure.Message);
    }

    private async Task<ResolvedTools> ResolveToolsAsync(CancellationToken cancellationToken)
    {
        DependencyResolutionResult ytDlp = await RequireAsync("yt-dlp", cancellationToken).ConfigureAwait(false);
        DependencyResolutionResult ffmpeg = await RequireAsync("ffmpeg", cancellationToken).ConfigureAwait(false);
        DependencyResolutionResult deno = await RequireAsync("deno", cancellationToken).ConfigureAwait(false);
        return new ResolvedTools(ytDlp.ExecutablePath!, ffmpeg.ExecutablePath!, deno.ExecutablePath!);
    }

    private async Task<DependencyResolutionResult> RequireAsync(string id, CancellationToken cancellationToken)
    {
        DependencyResolutionResult result = await _dependencies.ResolveAsync(id, cancellationToken).ConfigureAwait(false);
        if (!result.Found)
        {
            throw new FileNotFoundException(result.Message ?? $"缺少依赖：{id}。");
        }

        return result;
    }

    private List<string> BuildDownloadArguments(
        DownloadTask task,
        ResolvedTools tools,
        AppSettings settings,
        string saveFolder,
        IReadOnlyList<string> cookieArguments,
        Uri mediaUri)
    {
        List<string> arguments = BuildCommonArguments(tools, cookieArguments, mediaUri);
        arguments.Add("--newline");
        arguments.Add("--progress");
        arguments.Add("--continue");
        arguments.Add("--part");
        // Start above the usual 128 KiB file buffer so an early pause can retain the
        // first full block. Let yt-dlp adapt subsequent reads to the connection.
        arguments.AddRange(["--buffer-size", "160K"]);
        // A missing fragment must not be reported as a complete video.
        arguments.AddRange(["--socket-timeout", "30", "--retries", "4", "--fragment-retries", "4",
            "--retry-sleep", "http:exp=1:8", "--retry-sleep", "fragment:exp=1:8",
            "--abort-on-unavailable-fragments"]);
        arguments.Add("--progress-template");
        arguments.Add(ProgressTemplate);
        arguments.Add("--progress-template");
        arguments.Add("postprocess:" + YtDlpProgressParser.PostProcessPrefix + "%(progress.status)s");
        arguments.Add("--print");
        arguments.Add("after_move:" + YtDlpProgressParser.OutputFilePrefix + "%(filepath)s");
        arguments.Add("--windows-filenames");
        arguments.Add("--trim-filenames");
        arguments.Add("200");
        arguments.Add("--paths");
        arguments.Add(saveFolder);
        arguments.Add("--output");
        string stableOutputStem = EscapeOutputTemplateLiteral(task.GetCommittedOutputStem());
        arguments.Add(task.DownloadPlaylist
            ? stableOutputStem + " [%(id)s].%(ext)s"
            : stableOutputStem + ".%(ext)s");
        AddPlaylistArguments(arguments, task);

        AddFormatArguments(arguments, task, settings);
        AddOptionalArguments(arguments, task, settings);

        arguments.Add("--");
        arguments.Add(task.Url);
        return arguments;
    }

    private static void AddPlaylistArguments(List<string> arguments, DownloadTask task)
    {
        if (task.IsSingleMediaPreview)
        {
            // --no-playlist alone does not limit playlist-only URLs.
            arguments.AddRange(["--no-playlist", "--playlist-items", "1"]);
            return;
        }

        arguments.Add(task.DownloadPlaylist ? "--yes-playlist" : "--no-playlist");
    }

    private List<string> BuildCommonArguments(
        ResolvedTools tools,
        IReadOnlyList<string> cookieArguments,
        Uri mediaUri)
    {
        List<string> arguments = new()
        {
            "--no-config",
            "--encoding", "utf-8",
            "--ffmpeg-location", Path.GetDirectoryName(tools.FFmpeg)!,
            "--js-runtimes", $"deno:{tools.Deno}"
        };
        try
        {
            if (NetworkPolicy.Resolve(mediaUri) is { } proxy)
            {
                arguments.AddRange(["--proxy", proxy]);
                _logging.Debug("yt-dlp", "YouTube: using the Windows local proxy.");
            }
        }
        catch (Exception ex) when (ex is System.Net.WebException or System.Net.Http.HttpRequestException
            or InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception)
        {
            _logging.Warning("yt-dlp", $"Proxy discovery unavailable ({ex.GetType().Name}); keeping yt-dlp defaults.");
        }

        arguments.AddRange(cookieArguments);
        return arguments;
    }

    private static void AddFormatArguments(List<string> arguments, DownloadTask task, AppSettings settings)
    {
        string selected = task.SelectedFormat.Trim();
        // An explicit stream replaces only the selector, never the post-processing options.
        switch (task.DownloadMode)
        {
            case DownloadMode.AudioOnly:
                arguments.AddRange(new[]
                {
                    "--format", selected.Length > 0 ? selected : "bestaudio/best",
                    "--extract-audio",
                    "--audio-format", NormalizeAudioFormat(task.PreferredAudioFormat, settings.PreferredAudioFormat)
                });
                break;

            case DownloadMode.BestCompatible:
                if (selected.Length == 0 && task.Preset == MediaPreset.Compatibility)
                {
                    arguments.AddRange(["--format", "bv*+ba/b", "--format-sort", "vcodec:h264,acodec:aac,ext:mp4:m4a",
                        "--merge-output-format", "mp4", "--remux-video", "mp4"]);
                    break;
                }

                arguments.AddRange(new[]
                {
                    "--format", selected.Length > 0 ? selected : "best[ext=mp4]/best",
                    "--merge-output-format", "mp4"
                });
                break;

            default:
                string resolution = NormalizeResolution(task.PreferredResolution, settings.PreferredResolution);
                string selector = resolution == "best"
                    ? "bestvideo+bestaudio/best"
                    : $"bestvideo[height<={resolution}]+bestaudio/best[height<={resolution}]";
                bool presetVideo = task.Preset is MediaPreset.BestQuality or MediaPreset.SaveSpace or MediaPreset.Mp4FullHd;
                if (presetVideo && selected.Length == 0)
                {
                    selector = resolution == "best" ? "bv*+ba/b" : $"bv*[height<={resolution}]+ba/b[height<={resolution}]";
                    if (task.Preset == MediaPreset.SaveSpace)
                    {
                        arguments.AddRange(["--format-sort", "res,+size,+br"]);
                    }
                }

                arguments.AddRange(new[] { "--format", selected.Length > 0 ? selected : selector });
                string container = NormalizeContainer(task.PreferredContainer, settings.PreferredVideoContainer);
                arguments.AddRange(new[] { "--merge-output-format", container });
                if (selected.Length > 0 || presetVideo || settings.ForceMp4 && container == "mp4")
                {
                    arguments.AddRange(new[] { "--remux-video", container });
                }

                break;
        }
    }

    private void AddOptionalArguments(List<string> arguments, DownloadTask task, AppSettings settings)
    {
        int fragments = Math.Clamp(settings.FragmentThreads, 1, 32);
        arguments.AddRange(new[] { "--concurrent-fragments", fragments.ToString(CultureInfo.InvariantCulture) });

        if (task.DownloadSubtitles || !task.UsePreviewOptions && settings.DownloadSubtitle)
        {
            arguments.Add(task.AutomaticSubtitles ? "--write-auto-subs" : "--write-subs");
            string languages = string.IsNullOrWhiteSpace(task.SubtitleLanguages)
                ? settings.SubtitleLanguages
                : task.SubtitleLanguages;
            if (!string.IsNullOrWhiteSpace(languages))
            {
                arguments.AddRange(new[] { "--sub-langs", languages });
            }
        }

        if (task.DownloadThumbnail || !task.UsePreviewOptions && settings.DownloadThumbnail)
        {
            arguments.Add("--write-thumbnail");
        }

        if (settings.UseDownloadArchive)
        {
            Directory.CreateDirectory(_paths.ArchivesDirectory);
            arguments.AddRange(new[] { "--download-archive", Path.Combine(_paths.ArchivesDirectory, "downloads.txt") });
        }
    }

    private static string EscapeOutputTemplateLiteral(string value) =>
        value.Replace("%", "%%", StringComparison.Ordinal);

    private static string NormalizeResolution(string primary, string fallback)
    {
        string value = string.IsNullOrWhiteSpace(primary) ? fallback : primary;
        value = value.Trim().ToLowerInvariant().Replace("p", string.Empty, StringComparison.Ordinal);
        return value == "best" || int.TryParse(value, out int height) && height is >= 144 and <= 4320
            ? value
            : "best";
    }

    private static string NormalizeContainer(string primary, string fallback)
    {
        string value = (string.IsNullOrWhiteSpace(primary) ? fallback : primary).Trim().ToLowerInvariant();
        return value is "mp4" or "mkv" or "webm" ? value : "mp4";
    }

    private static string NormalizeAudioFormat(string primary, string fallback)
    {
        string value = (string.IsNullOrWhiteSpace(primary) ? fallback : primary).Trim().ToLowerInvariant();
        return value is "best" or "mp3" or "m4a" or "opus" or "flac" or "wav" or "aac" ? value : "mp3";
    }

    private static MediaInfo ParseMediaInfo(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        string title = ReadString(root, "title") ?? "未命名媒体";
        string? uploader = ReadString(root, "uploader") ?? ReadString(root, "channel");
        string? thumbnail = ReadString(root, "thumbnail");
        double? durationSeconds = ReadDouble(root, "duration");
        bool isPlaylist = ReadString(root, "_type") is "playlist" or "multi_video"
            || root.TryGetProperty("entries", out JsonElement entries) && entries.ValueKind == JsonValueKind.Array;
        int? playlistCount = ReadInt(root, "playlist_count");

        List<MediaFormatInfo> formats = new();
        if (root.TryGetProperty("formats", out JsonElement formatArray) && formatArray.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement format in formatArray.EnumerateArray())
            {
                if (format.ValueKind != JsonValueKind.Object ||
                    format.TryGetProperty("has_drm", out JsonElement drm) && drm.ValueKind == JsonValueKind.True)
                {
                    continue;
                }

                long? size = ReadLong(format, "filesize");
                long? estimate = ReadLong(format, "filesize_approx");
                formats.Add(new MediaFormatInfo(
                    ReadString(format, "format_id") ?? string.Empty,
                    ReadString(format, "format") ?? ReadString(format, "format_note") ?? string.Empty,
                    ReadString(format, "ext"),
                    ReadInt(format, "width"),
                    ReadInt(format, "height"),
                    ReadDouble(format, "fps"),
                    ReadString(format, "vcodec"),
                    ReadString(format, "acodec"),
                    size is > 0 ? size : estimate is > 0 ? estimate : null,
                    ReadDouble(format, "tbr"),
                    size is not > 0 && estimate is > 0,
                    ReadString(format, "dynamic_range"),
                    ReadString(format, "language")));
            }
        }

        return new MediaInfo(
            title,
            uploader,
            durationSeconds is > 0 && durationSeconds < TimeSpan.MaxValue.TotalSeconds
                ? TimeSpan.FromSeconds(durationSeconds.Value) : null,
            thumbnail,
            isPlaylist,
            playlistCount,
            formats)
        {
            Subtitles = ReadSubtitles(root, "subtitles", false)
                .Concat(ReadSubtitles(root, "automatic_captions", true)).ToArray()
        };
    }

    private static IEnumerable<SubtitleTrack> ReadSubtitles(JsonElement root, string property, bool automatic)
    {
        if (!root.TryGetProperty(property, out JsonElement tracks) || tracks.ValueKind != JsonValueKind.Object)
        {
            yield break;
        }

        foreach (JsonProperty track in tracks.EnumerateObject())
        {
            string key = track.Name;
            if (track.Value.ValueKind == JsonValueKind.Array && track.Value.GetArrayLength() > 0
                && key.Length is > 0 and <= 40 && char.IsAsciiLetter(key[0]) && key is not ("live_chat" or "all")
                && key.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            {
                yield return new SubtitleTrack(key, automatic);
            }
        }
    }

    private static (string Code, string Message) ClassifyError(ProcessResult result, Uri mediaUri)
    {
        if (YouTubeNetworkPolicy.AppliesTo(mediaUri) && result.Started)
        {
            return YouTubeFailure.Classify(result);
        }

        if (result.TimedOut)
        {
            return ("timeout", UiText.Get("YtProcessTimeout"));
        }

        // Only the final diagnostic describes the outcome; warnings can mention unrelated cookies.
        string detail = string.IsNullOrWhiteSpace(result.StandardError)
            ? result.StartError ?? UiText.Get("Unknown") : result.StandardError;
        string[] lines = detail.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string last = SensitiveDataRedactor.Redact(
            lines.LastOrDefault(line => line.StartsWith("ERROR:", StringComparison.OrdinalIgnoreCase))
                ?? lines.LastOrDefault() ?? UiText.Get("Unknown"));
        string lower = last.ToLowerInvariant();
        if (lower.Contains("postprocessing: conversion failed"))
        {
            return ("yt_dlp_failed", UiText.Get("ConversionFailed"));
        }

        if (lower.Contains("login") || lower.Contains("sign in") || lower.Contains("cookies"))
        {
            return ("authentication_required", UiText.Get("MediaLogin"));
        }

        if (lower.Contains("geo") || lower.Contains("not available in your country"))
        {
            return ("region_restricted", UiText.Get("YtRegion"));
        }

        if (lower.Contains("private video") || lower.Contains("members-only") || lower.Contains("paid"))
        {
            return ("access_restricted", UiText.Get("YtAccess"));
        }

        if (lower.Contains("requested format") || lower.Contains("format is not available"))
        {
            return ("format_unavailable", UiText.Get("YtFormat"));
        }

        if (lower.Contains("unable to download") || lower.Contains("network") || lower.Contains("timed out"))
        {
            return ("network", UiText.Format("MediaNetwork", last));
        }

        return ("yt_dlp_failed", UiText.Format("MediaFailure", last));
    }

    private static long SumFileSizes(IEnumerable<string> files)
    {
        long total = 0;
        foreach (string file in files)
        {
            try
            {
                total = checked(total + new FileInfo(file).Length);
            }
            catch (Exception) when (total >= 0)
            {
                return total;
            }
        }

        return total;
    }

    private static string? ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static int? ReadInt(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) &&
        value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt32(out int result)
            ? result
            : null;

    private static long? ReadLong(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) &&
        value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt64(out long result)
            ? result
            : null;

    private static double? ReadDouble(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) &&
        value.ValueKind == JsonValueKind.Number &&
            value.TryGetDouble(out double result) && double.IsFinite(result)
            ? result
            : null;

    private sealed record ResolvedTools(string YtDlp, string FFmpeg, string Deno);
}

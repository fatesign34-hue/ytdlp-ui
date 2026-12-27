using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using IDM_UltraV3Pro.Infrastructure;
using IDM_UltraV3Pro.Models;

namespace IDM_UltraV3Pro.Downloads;

public sealed class DirectHttpDownloadEngine : IDownloadEngine, IDisposable
{
    private const int MaximumRedirects = 10;
    private readonly HttpClient _client;
    internal TimeSpan InactivityTimeout { get; init; } = TimeSpan.FromMinutes(1);

    public DirectHttpDownloadEngine(HttpMessageHandler? handler = null)
    {
        if (handler is null)
        {
            handler = new HttpClientHandler
            {
                AllowAutoRedirect = false,
                AutomaticDecompression = DecompressionMethods.All
            };
        }

        _client = new HttpClient(handler)
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
        _client.DefaultRequestHeaders.UserAgent.Add(
            new ProductInfoHeaderValue(ApplicationVersion.Name, ApplicationVersion.Product));
    }

    public DownloadEngineType EngineType => DownloadEngineType.DirectHttp;

    public bool SupportsPause => false;

    public Task<MediaInfo?> GetMediaInfoAsync(
        DownloadTask task,
        CancellationToken cancellationToken = default) => Task.FromResult<MediaInfo?>(null);

    public async Task<DownloadEngineResult> DownloadAsync(
        DownloadTask task,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!UrlValidator.TryValidateHttps(task.Url, out Uri? uri, out string error))
        {
            return DownloadEngineResult.Failed("invalid_url", error);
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

        HttpResponseMessage? response = null;
        string? partialPath = null;
        Stopwatch stopwatch = Stopwatch.StartNew();
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            idle.CancelAfter(InactivityTimeout);
            response = await SendWithSafeRedirectsAsync(uri!, idle.Token).ConfigureAwait(false);
            idle.CancelAfter(Timeout.InfiniteTimeSpan);
            // This engine never requests byte ranges. A partial response is not the whole file.
            if (response.StatusCode == HttpStatusCode.PartialContent || response.Content.Headers.ContentRange is not null)
            {
                return DownloadEngineResult.Failed("unexpected_range", "服务器仅返回部分内容，未保存不完整文件。请重试。");
            }

            if (!response.IsSuccessStatusCode)
            {
                return DownloadEngineResult.Failed(
                    "http_error",
                    $"服务器返回 HTTP {(int)response.StatusCode} ({response.ReasonPhrase})。");
            }

            long? totalBytes = response.Content.Headers.ContentLength;
            EnsureDiskSpace(folder, totalBytes);

            string fileName = SelectFileName(response.Content.Headers.ContentDisposition, response.RequestMessage?.RequestUri ?? uri!);
            string candidate = DirectFileOutput.NewPartialPath(folder);
            long downloaded = 0;
            idle.CancelAfter(InactivityTimeout);
            await using Stream input = await response.Content.ReadAsStreamAsync(idle.Token).ConfigureAwait(false);
            idle.CancelAfter(Timeout.InfiniteTimeSpan);
            await using (FileStream output = new(
                candidate,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                128 * 1024,
                FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                // Only a successful CreateNew gives this task ownership of the partial file.
                partialPath = candidate;
                byte[] buffer = new byte[128 * 1024];
                long lastReported = 0;
                while (true)
                {
                    // No deadline for the whole file. Count only time spent waiting for the network.
                    idle.CancelAfter(InactivityTimeout);
                    int read = await input.ReadAsync(buffer, idle.Token).ConfigureAwait(false);
                    idle.CancelAfter(Timeout.InfiniteTimeSpan);
                    idle.Token.ThrowIfCancellationRequested();
                    if (read == 0)
                    {
                        break;
                    }

                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    downloaded += read;
                    if (downloaded - lastReported >= 256 * 1024 || downloaded == totalBytes)
                    {
                        lastReported = downloaded;
                        double speed = stopwatch.Elapsed.TotalSeconds > 0 ? downloaded / stopwatch.Elapsed.TotalSeconds : 0;
                        TimeSpan? eta = speed > 0 && totalBytes > downloaded
                            ? TimeSpan.FromSeconds((totalBytes.Value - downloaded) / speed)
                            : null;
                        progress?.Report(new DownloadProgress(
                            totalBytes is > 0 ? downloaded * 100d / totalBytes.Value : null,
                            downloaded,
                            totalBytes,
                            speed,
                            eta));
                    }
                }

                await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (totalBytes.HasValue && downloaded != totalBytes.Value)
            {
                return DownloadEngineResult.Failed(
                    "length_mismatch",
                    $"下载长度不匹配：预期 {totalBytes.Value} 字节，实际 {downloaded} 字节。");
            }

            string outputPath = DirectFileOutput.Publish(partialPath, fileName);
            partialPath = null;
            double averageSpeed = stopwatch.Elapsed.TotalSeconds > 0 ? downloaded / stopwatch.Elapsed.TotalSeconds : 0;
            return new DownloadEngineResult(
                DownloadEngineOutcome.Success,
                new[] { outputPath },
                downloaded,
                totalBytes ?? downloaded,
                averageSpeed,
                SuccessfulItems: 1);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return DownloadEngineResult.Cancelled();
        }
        catch (OperationCanceledException) when (idle.IsCancellationRequested)
        {
            return DownloadEngineResult.Failed("direct_timeout", "服务器长时间没有返回数据，请检查网络后重试。");
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or UnauthorizedAccessException)
        {
            return DownloadEngineResult.Failed("direct_download_failed", exception.Message);
        }
        finally
        {
            response?.Dispose();
            if (partialPath is not null)
            {
                TryDeletePartial(task, partialPath);
            }
        }
    }

    public void Dispose() => _client.Dispose();

    private async Task<HttpResponseMessage> SendWithSafeRedirectsAsync(Uri initialUri, CancellationToken cancellationToken)
    {
        Uri current = initialUri;
        for (int redirect = 0; redirect <= MaximumRedirects; redirect++)
        {
            using HttpRequestMessage request = new(HttpMethod.Get, current);
            HttpResponseMessage response = await _client.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);

            if (!IsRedirect(response.StatusCode))
            {
                return response;
            }

            Uri? location = response.Headers.Location;
            response.Dispose();
            if (location is null)
            {
                throw new HttpRequestException("服务器返回重定向但没有 Location 标头。");
            }

            current = location.IsAbsoluteUri ? location : new Uri(current, location);
            if (!UrlValidator.TryValidateHttps(current.AbsoluteUri, out _, out string error))
            {
                throw new HttpRequestException($"拒绝不安全的重定向：{error}");
            }
        }

        throw new HttpRequestException("重定向次数超过安全限制。");
    }

    private static bool IsRedirect(HttpStatusCode statusCode) => statusCode is
        HttpStatusCode.Moved or
        HttpStatusCode.Redirect or
        HttpStatusCode.RedirectMethod or
        HttpStatusCode.TemporaryRedirect or
        HttpStatusCode.PermanentRedirect;

    private static string SelectFileName(ContentDispositionHeaderValue? disposition, Uri uri)
    {
        string? candidate = disposition?.FileNameStar ?? disposition?.FileName;
        candidate = candidate?.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(candidate))
        {
            candidate = Uri.UnescapeDataString(Path.GetFileName(uri.AbsolutePath));
        }

        return FileNameSanitizer.Sanitize(candidate, "download.bin");
    }

    private static void EnsureDiskSpace(string directory, long? contentLength)
    {
        if (contentLength is not > 0)
        {
            return;
        }

        string? root = Path.GetPathRoot(directory);
        if (root is null)
        {
            return;
        }

        DriveInfo drive = new(root);
        long reserve = Math.Max(64L * 1024 * 1024, contentLength.Value / 20);
        if (drive.AvailableFreeSpace - reserve < contentLength.Value)
        {
            throw new IOException("磁盘空间不足，无法安全完成下载。");
        }
    }

    private static void TryDeletePartial(DownloadTask task, string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            task.AppendInfo($"无法清理直链临时文件：{ex.GetType().Name}。");
        }
    }
}

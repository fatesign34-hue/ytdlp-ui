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
        _client.DefaultRequestHeaders.UserAgent.ParseAdd(
            $"IDM-UltraV3Pro/{ApplicationVersion.Product}");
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
        try
        {
            response = await SendWithSafeRedirectsAsync(uri!, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return DownloadEngineResult.Failed(
                    "http_error",
                    $"服务器返回 HTTP {(int)response.StatusCode} ({response.ReasonPhrase})。");
            }

            long? totalBytes = response.Content.Headers.ContentLength;
            EnsureDiskSpace(folder, totalBytes);

            string fileName = SelectFileName(response.Content.Headers.ContentDisposition, response.RequestMessage?.RequestUri ?? uri!);
            string outputPath = FileNameSanitizer.GetNonConflictingPath(folder, fileName);
            partialPath = outputPath + ".part";

            await using Stream input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using FileStream output = new(
                partialPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                128 * 1024,
                FileOptions.Asynchronous | FileOptions.SequentialScan);

            byte[] buffer = new byte[128 * 1024];
            long downloaded = 0;
            long lastReported = 0;
            while (true)
            {
                int read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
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
            if (totalBytes.HasValue && downloaded != totalBytes.Value)
            {
                return DownloadEngineResult.Failed(
                    "length_mismatch",
                    $"下载长度不匹配：预期 {totalBytes.Value} 字节，实际 {downloaded} 字节。");
            }

            File.Move(partialPath, outputPath);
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
        catch (Exception exception) when (exception is HttpRequestException or IOException or UnauthorizedAccessException)
        {
            return DownloadEngineResult.Failed("direct_download_failed", exception.Message);
        }
        finally
        {
            response?.Dispose();
            if (partialPath is not null)
            {
                TryDeletePartial(partialPath);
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
        if (drive.AvailableFreeSpace < contentLength.Value + reserve)
        {
            throw new IOException("磁盘空间不足，无法安全完成下载。");
        }
    }

    private static void TryDeletePartial(string path)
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

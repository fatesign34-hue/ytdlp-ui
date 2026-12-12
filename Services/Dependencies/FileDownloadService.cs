using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using IDM_UltraV3Pro.Infrastructure;
using IDM_UltraV3Pro.Logging;
using IDM_UltraV3Pro.Models.Dependencies;

namespace IDM_UltraV3Pro.Services.Dependencies;

public sealed class FileDownloadService : IFileDownloadService, IDisposable
{
    private const int MaximumRedirects = 5;
    private const int MaximumAttempts = 3;
    private const long MaximumDownloadBytes = 512L * 1024 * 1024;
    private static readonly TimeSpan AttemptTimeout = TimeSpan.FromMinutes(15);

    private readonly HttpClient _httpClient;
    private readonly TrustedDownloadSourcePolicy _sourcePolicy;
    private readonly ILoggingService _logging;
    private bool _disposed;

    public FileDownloadService(TrustedDownloadSourcePolicy sourcePolicy, ILoggingService logging)
    {
        _sourcePolicy = sourcePolicy;
        _logging = logging;

        SocketsHttpHandler handler = new()
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.None,
            ConnectTimeout = TimeSpan.FromSeconds(20),
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            UseCookies = false
        };

        _httpClient = new HttpClient(handler)
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
        _httpClient.DefaultRequestHeaders.UserAgent.Add(
            new ProductInfoHeaderValue("IDM-Ultra-V3-Pro", ApplicationVersion.Product));
    }

    public async Task<FileDownloadResult> DownloadAsync(
        Uri source,
        string partialDestinationPath,
        long? expectedLength,
        IProgress<DependencyInstallProgress>? progress,
        string dependencyId,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_sourcePolicy.IsAllowedInitialUri(source))
        {
            throw new InvalidOperationException("The dependency download URI is not on the fixed allowlist.");
        }

        string destination = Path.GetFullPath(partialDestinationPath);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        Exception? lastException = null;

        for (int attempt = 1; attempt <= MaximumAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                using CancellationTokenSource timeoutSource = new(AttemptTimeout);
                using CancellationTokenSource linkedSource = CancellationTokenSource.CreateLinkedTokenSource(
                    cancellationToken,
                    timeoutSource.Token);

                using HttpResponseMessage response = await SendWithValidatedRedirectsAsync(source, linkedSource.Token)
                    .ConfigureAwait(false);

                if (IsTransient(response.StatusCode))
                {
                    throw new TransientDownloadException($"Server returned HTTP {(int)response.StatusCode}.");
                }

                response.EnsureSuccessStatusCode();
                long? contentLength = response.Content.Headers.ContentLength;
                long? effectiveExpectedLength = expectedLength ?? contentLength;

                if (expectedLength.HasValue && contentLength.HasValue && expectedLength.Value != contentLength.Value)
                {
                    throw new InvalidDataException(
                        $"Content-Length mismatch. Manifest={expectedLength.Value}, server={contentLength.Value}.");
                }

                if (effectiveExpectedLength > MaximumDownloadBytes)
                {
                    throw new InvalidDataException("The dependency package exceeds the 512 MiB safety limit.");
                }

                long bytesWritten = await CopyResponseAsync(
                        response,
                        destination,
                        effectiveExpectedLength,
                        progress,
                        dependencyId,
                        linkedSource.Token)
                    .ConfigureAwait(false);

                if (effectiveExpectedLength.HasValue && bytesWritten != effectiveExpectedLength.Value)
                {
                    throw new EndOfStreamException(
                        $"Downloaded length mismatch. Expected={effectiveExpectedLength.Value}, actual={bytesWritten}.");
                }

                return new FileDownloadResult(
                    true,
                    false,
                    destination,
                    bytesWritten,
                    effectiveExpectedLength,
                    attempt,
                    null);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                DeletePartialFile(destination);
                return new FileDownloadResult(false, true, destination, 0, expectedLength, attempt, "Download cancelled.");
            }
            catch (Exception exception) when (IsRetryable(exception) && attempt < MaximumAttempts)
            {
                lastException = exception;
                DeletePartialFile(destination);
                TimeSpan delay = TimeSpan.FromSeconds(Math.Pow(2, attempt - 1));
                _logging.Warning(
                    "DependencyDownload",
                    $"Download attempt {attempt} for '{dependencyId}' failed; retrying in {delay.TotalSeconds:0} second(s).",
                    exception);
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                lastException = exception;
                break;
            }
        }

        DeletePartialFile(destination);
        string error = SensitiveDataRedactor.Redact(lastException?.Message ?? "Dependency download failed.");
        _logging.Error("DependencyDownload", $"Download failed for '{dependencyId}': {error}", lastException);
        return new FileDownloadResult(false, false, destination, 0, expectedLength, MaximumAttempts, error);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _httpClient.Dispose();
    }

    private async Task<HttpResponseMessage> SendWithValidatedRedirectsAsync(Uri initialUri, CancellationToken cancellationToken)
    {
        Uri current = initialUri;

        for (int redirect = 0; redirect <= MaximumRedirects; redirect++)
        {
            using HttpRequestMessage request = new(HttpMethod.Get, current);
            HttpResponseMessage response = await _httpClient.SendAsync(
                    request,
                    HttpCompletionOption.ResponseHeadersRead,
                    cancellationToken)
                .ConfigureAwait(false);

            if (!IsRedirect(response.StatusCode))
            {
                return response;
            }

            Uri? location = response.Headers.Location;
            response.Dispose();
            if (location is null)
            {
                throw new HttpRequestException("Redirect response did not include a Location header.");
            }

            Uri next = location.IsAbsoluteUri ? location : new Uri(current, location);
            if (!_sourcePolicy.IsAllowedRedirectUri(next))
            {
                throw new InvalidOperationException("A dependency download redirect left the fixed allowlist.");
            }

            current = next;
        }

        throw new HttpRequestException($"Dependency download exceeded {MaximumRedirects} redirects.");
    }

    private static async Task<long> CopyResponseAsync(
        HttpResponseMessage response,
        string destination,
        long? totalBytes,
        IProgress<DependencyInstallProgress>? progress,
        string dependencyId,
        CancellationToken cancellationToken)
    {
        await using Stream input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using FileStream output = new(
            destination,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            81920,
            FileOptions.Asynchronous | FileOptions.WriteThrough);

        byte[] buffer = new byte[81920];
        long totalWritten = 0;
        long lastReported = 0;

        while (true)
        {
            int read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            totalWritten += read;
            if (totalWritten > MaximumDownloadBytes)
            {
                throw new InvalidDataException("The dependency package exceeded the 512 MiB safety limit.");
            }

            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);

            if (totalWritten - lastReported >= 256 * 1024 || totalBytes == totalWritten)
            {
                lastReported = totalWritten;
                double? percentage = totalBytes > 0 ? totalWritten * 100d / totalBytes.Value : null;
                progress?.Report(new DependencyInstallProgress(
                    dependencyId,
                    DependencyInstallStage.Downloading,
                    totalWritten,
                    totalBytes,
                    percentage,
                    "正在下载并验证传输长度…"));
            }
        }

        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
        return totalWritten;
    }

    private static bool IsRedirect(HttpStatusCode statusCode)
    {
        return statusCode is HttpStatusCode.Moved
            or HttpStatusCode.Redirect
            or HttpStatusCode.RedirectMethod
            or HttpStatusCode.TemporaryRedirect
            or HttpStatusCode.PermanentRedirect;
    }

    private static bool IsTransient(HttpStatusCode statusCode)
    {
        return statusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests
               || (int)statusCode >= 500;
    }

    private static bool IsRetryable(Exception exception)
    {
        return exception is HttpRequestException or IOException or TransientDownloadException or TaskCanceledException;
    }

    private static void DeletePartialFile(string destination)
    {
        try
        {
            if (File.Exists(destination))
            {
                File.Delete(destination);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private sealed class TransientDownloadException : Exception
    {
        public TransientDownloadException(string message)
            : base(message)
        {
        }
    }
}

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
    private const int MaximumAttempts = 5;
    private const long MaximumDownloadBytes = 512L * 1024 * 1024;
    private readonly TimeSpan _idleTimeout;
    private readonly TimeSpan _retryDelay;

    private readonly HttpClient _httpClient;
    private readonly TrustedDownloadSourcePolicy _sourcePolicy;
    private readonly ILoggingService _logging;
    private bool _disposed;

    public FileDownloadService(TrustedDownloadSourcePolicy sourcePolicy, ILoggingService logging)
        : this(sourcePolicy, logging, new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.None,
            ConnectTimeout = TimeSpan.FromSeconds(20),
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            UseCookies = false
        }, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(2))
    {
    }

    internal FileDownloadService(TrustedDownloadSourcePolicy sourcePolicy, ILoggingService logging,
        HttpMessageHandler handler, TimeSpan idleTimeout, TimeSpan retryDelay)
    {
        _sourcePolicy = sourcePolicy;
        _logging = logging;
        _idleTimeout = idleTimeout;
        _retryDelay = retryDelay;
        _httpClient = new HttpClient(handler)
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
        _httpClient.DefaultRequestHeaders.UserAgent.Add(
            new ProductInfoHeaderValue(ApplicationVersion.Name, ApplicationVersion.Product));
    }

    public Task<FileDownloadResult> DownloadAsync(
        Uri source,
        string partialDestinationPath,
        long? expectedLength,
        IProgress<DependencyInstallProgress>? progress,
        string dependencyId,
        CancellationToken cancellationToken = default) =>
        TransferAsync(source, partialDestinationPath, expectedLength, progress, dependencyId, null, cancellationToken);

    public Task<FileDownloadResult> DownloadPackageAsync(
        DependencyDescriptor descriptor,
        string partialDestinationPath,
        string cacheDirectory,
        IProgress<DependencyInstallProgress>? progress,
        CancellationToken cancellationToken = default)
    {
        DependencyCheckpoint.CheckPath(cacheDirectory);
        return TransferAsync(descriptor.DownloadUri, partialDestinationPath, descriptor.ExpectedSizeBytes,
            progress, descriptor.Id, new DependencyCheckpoint(descriptor, cacheDirectory), cancellationToken);
    }

    private async Task<FileDownloadResult> TransferAsync(
        Uri source,
        string partialDestinationPath,
        long? expectedLength,
        IProgress<DependencyInstallProgress>? progress,
        string dependencyId,
        DependencyCheckpoint? checkpoint,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_sourcePolicy.IsAllowedInitialUri(source))
        {
            throw new InvalidOperationException("The dependency download URI is not on the fixed allowlist.");
        }

        string destination = Path.GetFullPath(partialDestinationPath);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        FileStream? output = null;
        bool completed = false;
        int attempt = 0;
        EntityTagHeaderValue? tag = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (expectedLength is <= 0 or > MaximumDownloadBytes)
            {
                return Failure("LENGTH_MISMATCH", UiText.Get("ToolLength"));
            }

            output = new FileStream(destination, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, true);
            if (checkpoint != null)
            {
                tag = await checkpoint.RestoreAsync(output, cancellationToken).ConfigureAwait(false);
            }

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int hop = 0;
                bool reading = false;
                TimeSpan? retryAfter = null;
                try
                {
                    attempt++;
                    long offset = output.Position;
                    using var idle = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    idle.CancelAfter(_idleTimeout);
                    using var response = await SendWithValidatedRedirectsAsync(source, offset, tag, n => hop = n, idle.Token)
                        .ConfigureAwait(false);

                    if (offset > 0 && response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
                    {
                        // A 416 is not proof we have the whole file. Drop the prefix and request a full response once.
                        output.SetLength(0);
                        tag = null;
                        if (attempt < MaximumAttempts)
                        {
                            continue;
                        }
                    }

                    if (!response.IsSuccessStatusCode)
                    {
                        var after = response.Headers.RetryAfter;
                        retryAfter = after?.Delta ?? (after?.Date - DateTimeOffset.UtcNow);
                        throw new HttpRequestException(null, null, response.StatusCode);
                    }

                    long? total = ValidateResponse(response, offset, expectedLength, tag);
                    if (response.StatusCode == HttpStatusCode.OK)
                    {
                        output.SetLength(0);
                        tag = null;
                    }

                    if (response.Headers.ETag is { IsWeak: false, Tag: not "*" } strong)
                    {
                        tag = strong;
                    }

                    reading = true;
                    long written = await CopyResponseAsync(response, output, total, progress, dependencyId, idle)
                        .ConfigureAwait(false);
                    cancellationToken.ThrowIfCancellationRequested();
                    if (total.HasValue && total.Value != written)
                    {
                        throw new EndOfStreamException();
                    }

                    completed = true;
                    return new FileDownloadResult(true, false, destination, written, total, attempt, null);
                }
                catch (Exception error) when (!cancellationToken.IsCancellationRequested)
                {
                    var failure = DependencyTransferFailure.Classify(error, reading);
                    string details = $"{dependencyId} {failure.Code} attempt={attempt}/{MaximumAttempts} hop={hop} bytes={output.Position}";
                    if (failure.Retryable && (expectedLength == null || output.Position >= expectedLength || (tag == null && checkpoint == null)))
                    {
                        output.SetLength(0);
                        tag = null;
                    }

                    if (!failure.Retryable || attempt == MaximumAttempts || retryAfter > TimeSpan.FromMinutes(1))
                    {
                        _logging.Error("DependencyDownload", details);
                        if (failure.Retryable && checkpoint != null)
                        {
                            await checkpoint.SaveAsync(output, tag, cancellationToken).ConfigureAwait(false);
                        }

                        return Failure(failure.Code, failure.Message);
                    }

                    _logging.Warning("DependencyDownload", details);
                    TimeSpan delay = _retryDelay * Math.Pow(2, attempt - 1);
                    if (retryAfter > delay)
                    {
                        delay = retryAfter.Value;
                    }

                    progress?.Report(new DependencyInstallProgress(dependencyId, DependencyInstallStage.Downloading,
                        output.Position, expectedLength, expectedLength > 0 ? 100d * output.Position / expectedLength : 0,
                        $"{UiText.Get("Retry")} {attempt + 1}/{MaximumAttempts} · {failure.Code} · {delay.TotalSeconds:0}s"));
                    await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (Exception error) when (cancellationToken.IsCancellationRequested || error is IOException or UnauthorizedAccessException or TransferRejectedException)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return new FileDownloadResult(false, true, destination, 0, expectedLength, attempt, UiText.Get("Cancelled"));
            }

            var failure = DependencyTransferFailure.Classify(error, false);
            _logging.Error("DependencyDownload", $"{dependencyId} {failure.Code} {error.GetType().Name}");
            return Failure(failure.Code, failure.Message);
        }
        finally
        {
            if (output != null)
            {
                await output.DisposeAsync().ConfigureAwait(false);
                if (!completed)
                {
                    DeletePartialFile(destination);
                }
            }
        }

        FileDownloadResult Failure(string code, string message) =>
            new(false, false, destination, 0, expectedLength, Math.Max(1, attempt), message) { ErrorCode = code };
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _httpClient.Dispose();
        }
    }

    private static long? ValidateResponse(HttpResponseMessage response, long offset, long? expected,
        EntityTagHeaderValue? original)
    {
        var headers = response.Content.Headers;
        if (headers.ContentEncoding.Any(value => !value.Equals("identity", StringComparison.OrdinalIgnoreCase)))
        {
            throw new TransferRejectedException("INVALID_ENCODING", "ToolLength");
        }

        long? length = headers.ContentLength;
        if (response.StatusCode == HttpStatusCode.PartialContent)
        {
            var range = headers.ContentRange;
            if (offset <= 0 || expected == null || range == null ||
                !string.Equals(range.Unit, "bytes", StringComparison.OrdinalIgnoreCase) ||
                range.From != offset || range.To != expected - 1 || range.Length != expected ||
                (length.HasValue && length != expected - offset) ||
                (original != null && response.Headers.ETag is { } actual && !original.Equals(actual)))
            {
                throw new TransferRejectedException("INVALID_RANGE", "ToolRange");
            }

            return expected;
        }

        if (response.StatusCode != HttpStatusCode.OK || headers.Contains("Content-Range") ||
            length > MaximumDownloadBytes || (expected.HasValue && length.HasValue && expected != length))
        {
            throw new TransferRejectedException("LENGTH_MISMATCH", "ToolLength");
        }

        return expected ?? length;
    }

    private async Task<HttpResponseMessage> SendWithValidatedRedirectsAsync(Uri initialUri, long offset,
        EntityTagHeaderValue? tag, Action<int> reportHop, CancellationToken cancellationToken)
    {
        Uri current = initialUri;

        for (int redirect = 0; redirect <= MaximumRedirects; redirect++)
        {
            using HttpRequestMessage request = new(HttpMethod.Get, current);
            reportHop(redirect);
            request.Headers.AcceptEncoding.ParseAdd("identity");
            if (offset > 0)
            {
                request.Headers.Range = new RangeHeaderValue(offset, null);
                if (tag != null)
                {
                    request.Headers.IfRange = new RangeConditionHeaderValue(tag);
                }
            }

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
                throw new TransferRejectedException("REDIRECT_REJECTED", "ToolRedirect");
            }

            Uri next = location.IsAbsoluteUri ? location : new Uri(current, location);
            if (!_sourcePolicy.IsAllowedRedirectUri(next))
            {
                throw new TransferRejectedException("REDIRECT_REJECTED", "ToolRedirect");
            }

            current = next;
        }

        throw new TransferRejectedException("REDIRECT_REJECTED", "ToolRedirect");
    }

    private async Task<long> CopyResponseAsync(
        HttpResponseMessage response,
        FileStream output,
        long? totalBytes,
        IProgress<DependencyInstallProgress>? progress,
        string dependencyId,
        CancellationTokenSource idle)
    {
        CancellationToken cancellationToken = idle.Token;
        await using Stream input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        byte[] buffer = new byte[81920];
        long totalWritten = output.Position;
        long lastReported = totalWritten;
        if (totalWritten > 0)
        {
            progress?.Report(new DependencyInstallProgress(dependencyId, DependencyInstallStage.Downloading,
                totalWritten, totalBytes, totalWritten * 100d / totalBytes, UiText.Get("Resume")));
        }

        while (true)
        {
            // Measure network silence, not the duration of a healthy large transfer.
            idle.CancelAfter(_idleTimeout);
            int read;
            try
            {
                read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            }
            catch (IOException error) when (error.GetType() == typeof(IOException) && error.InnerException is null)
            {
                // SslStream can report a truncated TLS frame as a bare IOException. Only a body
                // read may use the interrupted-response path; local writes must not be retried.
                cancellationToken.ThrowIfCancellationRequested();
                throw new EndOfStreamException("The dependency response stream was interrupted.", error);
            }

            idle.CancelAfter(Timeout.InfiniteTimeSpan);
            if (read == 0)
            {
                break;
            }

            totalWritten += read;
            if (totalWritten > totalBytes || totalWritten > MaximumDownloadBytes)
            {
                throw new TransferRejectedException("LENGTH_MISMATCH", "ToolLength");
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
                    string.Empty));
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

    private void DeletePartialFile(string destination)
    {
        try
        {
            if (File.Exists(destination))
            {
                File.Delete(destination);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logging.Warning("DependencyDownload", "Could not clean the temporary package.", exception);
        }
    }
}

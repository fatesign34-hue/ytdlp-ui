using System.Security.Cryptography;
using System.Text;

namespace IDM_UltraV3Pro.Persistence;

/// <summary>
/// Cross-process lease backed by a named semaphore. Unlike a mutex, a semaphore
/// can be released after an async continuation resumes on a different thread.
/// </summary>
internal sealed class NamedMutexLease : IDisposable
{
    private readonly Semaphore _semaphore;
    private bool _ownsLease;

    private NamedMutexLease(Semaphore semaphore)
    {
        _semaphore = semaphore;
        _ownsLease = true;
    }

    public static async Task<NamedMutexLease> AcquireAsync(
        string resourcePath,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        string normalizedPath = Path.GetFullPath(resourcePath).ToUpperInvariant();
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalizedPath)));
        Semaphore semaphore = new(1, 1, $"Local\\IDM_UltraV3Pro_FileSemaphore_{hash}");
        DateTimeOffset deadline = DateTimeOffset.UtcNow + timeout;

        try
        {
            while (DateTimeOffset.UtcNow < deadline)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (semaphore.WaitOne(TimeSpan.FromMilliseconds(100)))
                {
                    return new NamedMutexLease(semaphore);
                }

                await Task.Yield();
            }
        }
        catch
        {
            semaphore.Dispose();
            throw;
        }

        semaphore.Dispose();
        throw new TimeoutException($"Timed out waiting for exclusive access to '{resourcePath}'.");
    }

    public void Dispose()
    {
        if (_ownsLease)
        {
            _ownsLease = false;
            _semaphore.Release();
        }

        _semaphore.Dispose();
    }
}

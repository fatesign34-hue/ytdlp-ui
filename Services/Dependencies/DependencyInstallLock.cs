namespace IDM_UltraV3Pro.Services.Dependencies;

/// <summary>
/// Serializes dependency installation across application processes. A semaphore is used because,
/// unlike a mutex, it can be released after an async continuation resumes on another thread.
/// </summary>
internal sealed class DependencyInstallLock : IDisposable
{
    private readonly Semaphore _semaphore;
    private bool _ownsLease;

    private DependencyInstallLock(Semaphore semaphore)
    {
        _semaphore = semaphore;
        _ownsLease = true;
    }

    public static async Task<DependencyInstallLock> AcquireAsync(CancellationToken cancellationToken)
    {
        Semaphore semaphore = new(1, 1, @"Local\IDM_UltraV3Pro_DependencyInstaller_70C1193E");
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddMinutes(2);

        try
        {
            while (DateTimeOffset.UtcNow < deadline)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (semaphore.WaitOne(TimeSpan.FromMilliseconds(200)))
                {
                    return new DependencyInstallLock(semaphore);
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
        throw new TimeoutException("Another application instance is installing dependencies.");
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

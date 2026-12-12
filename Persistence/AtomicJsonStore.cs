using System.Text.Json;

namespace IDM_UltraV3Pro.Persistence;

public sealed class AtomicJsonStore : IAtomicJsonStore
{
    private static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(15);

    private readonly JsonSerializerOptions _jsonOptions;

    public AtomicJsonStore(JsonSerializerOptions? jsonOptions = null)
    {
        _jsonOptions = jsonOptions ?? new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            WriteIndented = true
        };
    }

    public async Task<PersistenceReadResult<T>> ReadAsync<T>(
        string path,
        Func<T> defaultFactory,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(defaultFactory);

        string fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

        using NamedMutexLease lease = await NamedMutexLease.AcquireAsync(
                fullPath,
                LockTimeout,
                cancellationToken)
            .ConfigureAwait(false);

        if (!File.Exists(fullPath))
        {
            return new PersistenceReadResult<T>(defaultFactory(), false, false, null, null);
        }

        try
        {
            T value = await DeserializeAsync<T>(fullPath, cancellationToken).ConfigureAwait(false);
            return new PersistenceReadResult<T>(value, true, false, null, null);
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException or IOException)
        {
            string corruptPath = BuildCorruptPath(fullPath);
            File.Move(fullPath, corruptPath, true);
            string backupPath = fullPath + ".bak";

            if (File.Exists(backupPath))
            {
                try
                {
                    T recovered = await DeserializeAsync<T>(backupPath, cancellationToken).ConfigureAwait(false);
                    await WriteCoreAsync(fullPath, recovered, cancellationToken).ConfigureAwait(false);
                    return new PersistenceReadResult<T>(
                        recovered,
                        true,
                        true,
                        corruptPath,
                        $"The data file was corrupt and was restored from '{backupPath}'.");
                }
                catch (Exception backupException) when (backupException is JsonException or NotSupportedException or IOException)
                {
                    string corruptBackupPath = BuildCorruptPath(backupPath);
                    File.Move(backupPath, corruptBackupPath, true);
                }
            }

            return new PersistenceReadResult<T>(
                defaultFactory(),
                true,
                false,
                corruptPath,
                "The data file was corrupt and no valid backup was available; defaults were loaded.");
        }
    }

    public async Task WriteAsync<T>(string path, T value, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(value);

        string fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

        using NamedMutexLease lease = await NamedMutexLease.AcquireAsync(
                fullPath,
                LockTimeout,
                cancellationToken)
            .ConfigureAwait(false);

        await WriteCoreAsync(fullPath, value, cancellationToken).ConfigureAwait(false);
    }

    private async Task<T> DeserializeAsync<T>(string path, CancellationToken cancellationToken)
    {
        await using FileStream stream = new(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            81920,
            FileOptions.Asynchronous | FileOptions.SequentialScan);

        T? value = await JsonSerializer.DeserializeAsync<T>(stream, _jsonOptions, cancellationToken)
            .ConfigureAwait(false);

        return value ?? throw new JsonException($"'{path}' contained a null JSON document.");
    }

    private async Task WriteCoreAsync<T>(string fullPath, T value, CancellationToken cancellationToken)
    {
        string temporaryPath = fullPath + $".{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        string backupPath = fullPath + ".bak";

        try
        {
            await using (FileStream stream = new(
                             temporaryPath,
                             FileMode.CreateNew,
                             FileAccess.Write,
                             FileShare.None,
                             81920,
                             FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(stream, value, _jsonOptions, cancellationToken)
                    .ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            if (File.Exists(fullPath))
            {
                File.Copy(fullPath, backupPath, true);
            }

            File.Move(temporaryPath, fullPath, true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    private static string BuildCorruptPath(string path)
    {
        return $"{path}.corrupt-{DateTime.UtcNow:yyyyMMdd-HHmmssfff}";
    }
}

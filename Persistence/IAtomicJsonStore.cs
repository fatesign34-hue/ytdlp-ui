namespace IDM_UltraV3Pro.Persistence;

public interface IAtomicJsonStore
{
    Task<PersistenceReadResult<T>> ReadAsync<T>(
        string path,
        Func<T> defaultFactory,
        CancellationToken cancellationToken = default);

    Task WriteAsync<T>(string path, T value, CancellationToken cancellationToken = default);
}

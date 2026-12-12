namespace IDM_UltraV3Pro.Persistence;

public sealed record PersistenceReadResult<T>(
    T Value,
    bool FileExisted,
    bool RecoveredFromBackup,
    string? CorruptFilePath,
    string? Warning);

namespace IDM_UltraV3Pro.Logging;

public interface ILoggingService : IAsyncDisposable
{
    event EventHandler<LogEntry>? EntryWritten;

    string CurrentLogFilePath { get; }

    IReadOnlyList<LogEntry> GetRecentEntries();

    void Log(LogLevel level, string category, string message, Exception? exception = null);

    void Debug(string category, string message);

    void Information(string category, string message);

    void Warning(string category, string message, Exception? exception = null);

    void Error(string category, string message, Exception? exception = null);

    void Critical(string category, string message, Exception? exception = null);

    Task FlushAsync(CancellationToken cancellationToken = default);
}

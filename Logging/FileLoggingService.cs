using System.Collections.Concurrent;
using System.Text;
using System.Threading.Channels;
using IDM_UltraV3Pro.Persistence;
using IDM_UltraV3Pro.Services.Paths;

namespace IDM_UltraV3Pro.Logging;

public sealed class FileLoggingService : ILoggingService
{
    private const long MaxLogFileBytes = 5 * 1024 * 1024;
    private const int MaxRecentEntries = 500;
    private static readonly TimeSpan Retention = TimeSpan.FromDays(14);

    private readonly IApplicationPathService _paths;
    private readonly record struct WriteRequest(LogEntry? Entry, TaskCompletionSource<bool>? Flush);

    private readonly Channel<WriteRequest> _channel;
    private readonly ConcurrentQueue<LogEntry> _recentEntries = new();
    private readonly CancellationTokenSource _shutdown = new();
    private readonly Task _writerTask;
    private Exception? _writeFailure;
    private bool _disposed;

    public FileLoggingService(IApplicationPathService paths)
    {
        _paths = paths;
        Directory.CreateDirectory(paths.LogsDirectory);
        CurrentLogFilePath = Path.Combine(paths.LogsDirectory, $"app-{DateTime.UtcNow:yyyyMMdd}.log");
        _channel = Channel.CreateUnbounded<WriteRequest>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false,
            AllowSynchronousContinuations = false
        });
        _writerTask = Task.Run(WriteLoopAsync);
    }

    public event EventHandler<LogEntry>? EntryWritten;

    public string CurrentLogFilePath { get; private set; }

    public IReadOnlyList<LogEntry> GetRecentEntries() => _recentEntries.ToArray();

    public void Log(LogLevel level, string category, string message, Exception? exception = null)
    {
        if (_disposed)
        {
            return;
        }

        string sanitizedMessage = SensitiveDataRedactor.Redact(message);
        if (exception is not null)
        {
            string exceptionText = SensitiveDataRedactor.Redact(exception.ToString());
            sanitizedMessage = $"{sanitizedMessage}{Environment.NewLine}{exceptionText}";
        }

        LogEntry entry = new(
            DateTimeOffset.Now,
            level,
            string.IsNullOrWhiteSpace(category) ? "Application" : category,
            sanitizedMessage,
            exception?.GetType().FullName);

        _recentEntries.Enqueue(entry);
        while (_recentEntries.Count > MaxRecentEntries && _recentEntries.TryDequeue(out _))
        {
        }

        _channel.Writer.TryWrite(new WriteRequest(entry, null));
        EntryWritten?.Invoke(this, entry);
    }

    public void Debug(string category, string message) => Log(LogLevel.Debug, category, message);

    public void Information(string category, string message) => Log(LogLevel.Information, category, message);

    public void Warning(string category, string message, Exception? exception = null) =>
        Log(LogLevel.Warning, category, message, exception);

    public void Error(string category, string message, Exception? exception = null) =>
        Log(LogLevel.Error, category, message, exception);

    public void Critical(string category, string message, Exception? exception = null) =>
        Log(LogLevel.Critical, category, message, exception);

    public async Task FlushAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // A FIFO barrier acknowledges the last append, even if the reader has already dequeued it.
        TaskCompletionSource<bool> barrier = new(TaskCreationOptions.RunContinuationsAsynchronously);
        if (_channel.Writer.TryWrite(new WriteRequest(null, barrier)) &&
            await barrier.Task.WaitAsync(cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        await _writerTask.WaitAsync(cancellationToken).ConfigureAwait(false);
        if (_writeFailure is not null)
        {
            throw new IOException("The log writer stopped before flushing.", _writeFailure);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _channel.Writer.TryComplete();

        try
        {
            await _writerTask.ConfigureAwait(false);
        }
        finally
        {
            _shutdown.Cancel();
            _shutdown.Dispose();
        }
    }

    private async Task WriteLoopAsync()
    {
        try
        {
            DeleteExpiredLogs();

            await foreach (WriteRequest request in _channel.Reader.ReadAllAsync(_shutdown.Token).ConfigureAwait(false))
            {
                if (request.Flush is not null)
                {
                    request.Flush.TrySetResult(true);
                    continue;
                }

                await RotateIfNeededAsync().ConfigureAwait(false);
                string line = FormatEntry(request.Entry!);

                using NamedMutexLease lease = await NamedMutexLease.AcquireAsync(
                        CurrentLogFilePath,
                        TimeSpan.FromSeconds(10),
                        _shutdown.Token)
                    .ConfigureAwait(false);

                await File.AppendAllTextAsync(
                        CurrentLogFilePath,
                        line,
                        new UTF8Encoding(false),
                        _shutdown.Token)
                    .ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            _writeFailure = exception;
            System.Diagnostics.Debug.WriteLine($"Logging failed: {exception}");
        }
        finally
        {
            _channel.Writer.TryComplete();
            while (_channel.Reader.TryRead(out WriteRequest pending))
            {
                pending.Flush?.TrySetResult(false);
            }
        }
    }

    private async Task RotateIfNeededAsync()
    {
        string expectedDailyPath = Path.Combine(_paths.LogsDirectory, $"app-{DateTime.UtcNow:yyyyMMdd}.log");
        if (!string.Equals(expectedDailyPath, CurrentLogFilePath, StringComparison.OrdinalIgnoreCase))
        {
            CurrentLogFilePath = expectedDailyPath;
        }

        if (!File.Exists(CurrentLogFilePath) || new FileInfo(CurrentLogFilePath).Length < MaxLogFileBytes)
        {
            return;
        }

        string archivePath = Path.Combine(
            _paths.LogsDirectory,
            $"app-{DateTime.UtcNow:yyyyMMdd-HHmmssfff}.log");

        using NamedMutexLease lease = await NamedMutexLease.AcquireAsync(
                CurrentLogFilePath,
                TimeSpan.FromSeconds(10),
                _shutdown.Token)
            .ConfigureAwait(false);
        File.Move(CurrentLogFilePath, archivePath, true);
    }

    private void DeleteExpiredLogs()
    {
        DateTime cutoff = DateTime.UtcNow - Retention;
        foreach (string file in Directory.EnumerateFiles(_paths.LogsDirectory, "app-*.log"))
        {
            try
            {
                if (File.GetLastWriteTimeUtc(file) < cutoff)
                {
                    File.Delete(file);
                }
            }
            catch (IOException exception)
            {
                System.Diagnostics.Debug.WriteLine($"Unable to delete expired log '{file}': {exception.Message}");
            }
            catch (UnauthorizedAccessException exception)
            {
                System.Diagnostics.Debug.WriteLine($"Unable to delete expired log '{file}': {exception.Message}");
            }
        }
    }

    private static string FormatEntry(LogEntry entry)
    {
        string singleLineMessage = entry.Message.Replace("\r", "\\r").Replace("\n", "\\n");
        return $"{entry.Timestamp:O}\t{entry.Level}\t{entry.Category}\t{singleLineMessage}{Environment.NewLine}";
    }
}

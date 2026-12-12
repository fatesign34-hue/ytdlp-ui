using System.Collections.Concurrent;
using IDM_UltraV3Pro.Downloads;
using IDM_UltraV3Pro.Logging;
using IDM_UltraV3Pro.Models;
using IDM_UltraV3Pro.Models.Dependencies;
using IDM_UltraV3Pro.Services.Dependencies;
using IDM_UltraV3Pro.Services.Paths;
using IDM_UltraV3Pro.Services.Settings;

namespace IDM_UltraV3Pro.Tests;

internal sealed class TestDirectory : IDisposable
{
    public TestDirectory()
    {
        Root = Path.Combine(Path.GetTempPath(), "IDM_UltraV3Pro.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }

    public string Combine(params string[] segments) =>
        segments.Aggregate(Root, Path.Combine);

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

internal sealed class TestApplicationPathService : IApplicationPathService
{
    public TestApplicationPathService(string root)
    {
        UserRootDirectory = Path.Combine(root, "User");
        ApplicationDirectory = Path.Combine(root, "Application");
        ConfigDirectory = Path.Combine(UserRootDirectory, "Config");
        DataDirectory = Path.Combine(UserRootDirectory, "Data");
        LogsDirectory = Path.Combine(UserRootDirectory, "Logs");
        CacheDirectory = Path.Combine(UserRootDirectory, "Cache");
        ToolsDirectory = Path.Combine(UserRootDirectory, "Tools");
        TempDirectory = Path.Combine(UserRootDirectory, "Temp");
        ArchivesDirectory = Path.Combine(DataDirectory, "Archives");
        LocksDirectory = Path.Combine(UserRootDirectory, "Locks");
        DefaultDownloadDirectory = Path.Combine(root, "Downloads");
        SettingsFilePath = Path.Combine(ConfigDirectory, "settings.json");
        HistoryFilePath = Path.Combine(DataDirectory, "history.json");
        StatisticsFilePath = Path.Combine(DataDirectory, "statistics.json");
    }

    public string ApplicationDirectory { get; }
    public string UserRootDirectory { get; }
    public string ConfigDirectory { get; }
    public string DataDirectory { get; }
    public string LogsDirectory { get; }
    public string CacheDirectory { get; }
    public string ToolsDirectory { get; }
    public string TempDirectory { get; }
    public string ArchivesDirectory { get; }
    public string LocksDirectory { get; }
    public string DefaultDownloadDirectory { get; }
    public string SettingsFilePath { get; }
    public string HistoryFilePath { get; }
    public string StatisticsFilePath { get; }

    public Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        foreach (string directory in new[]
                 {
                     ApplicationDirectory,
                     ConfigDirectory,
                     DataDirectory,
                     LogsDirectory,
                     CacheDirectory,
                     ToolsDirectory,
                     TempDirectory,
                     ArchivesDirectory,
                     LocksDirectory,
                     DefaultDownloadDirectory
                 })
        {
            Directory.CreateDirectory(directory);
        }

        return Task.CompletedTask;
    }
}

internal sealed class TestLoggingService : ILoggingService
{
    private readonly ConcurrentQueue<LogEntry> _entries = new();

    public event EventHandler<LogEntry>? EntryWritten;

    public string CurrentLogFilePath => string.Empty;

    public IReadOnlyList<LogEntry> GetRecentEntries() => _entries.ToArray();

    public void Log(LogLevel level, string category, string message, Exception? exception = null)
    {
        LogEntry entry = new(DateTimeOffset.Now, level, category, SensitiveDataRedactor.Redact(message),
            exception is null ? null : SensitiveDataRedactor.Redact(exception.ToString()));
        _entries.Enqueue(entry);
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
    public Task FlushAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

internal sealed class TestSettingsService : ISettingsService
{
    private AppSettings _current;

    public TestSettingsService(AppSettings settings)
    {
        _current = settings.Clone();
    }

    public event EventHandler<AppSettings>? SettingsChanged;

    public AppSettings Current => _current.Clone();

    public Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Current);

    public Task<SettingsValidationResult> SaveAsync(
        AppSettings settings,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _current = settings.Clone();
        SettingsChanged?.Invoke(this, Current);
        return Task.FromResult(new SettingsValidationResult(Array.Empty<SettingsValidationError>()));
    }

    public Task<AppSettings> ResetAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Current);

    public Task<SettingsValidationResult> ImportAsync(
        string sourcePath,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new SettingsValidationResult(Array.Empty<SettingsValidationError>()));

    public Task ExportAsync(string destinationPath, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public SettingsValidationResult Validate(AppSettings settings, bool verifyFileSystem = true) =>
        new(Array.Empty<SettingsValidationError>());
}

internal sealed class TestManifestService : IDependencyManifestService
{
    private readonly DependencyManifest _manifest;

    public TestManifestService(params DependencyDescriptor[] descriptors)
    {
        _manifest = new DependencyManifest { Dependencies = descriptors };
    }

    public Task<DependencyManifest> LoadAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(_manifest);

    public Task<DependencyDescriptor> GetAsync(
        string dependencyId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(_manifest.Dependencies.Single(item => item.Id == dependencyId));
}

internal sealed class ControllableDownloadEngine : IDownloadEngine
{
    private readonly TimeSpan? _workDuration;
    private int _current;
    private int _maximum;

    public ControllableDownloadEngine(TimeSpan? workDuration = null)
    {
        _workDuration = workDuration;
    }

    public DownloadEngineType EngineType => DownloadEngineType.DirectHttp;
    public bool SupportsPause => false;
    public ConcurrentQueue<Guid> StartedTaskIds { get; } = new();
    public TaskCompletionSource<bool> FirstStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource<bool> Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public int MaximumObserved => Volatile.Read(ref _maximum);

    public Task<MediaInfo?> GetMediaInfoAsync(
        DownloadTask task,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<MediaInfo?>(null);

    public async Task<DownloadEngineResult> DownloadAsync(
        DownloadTask task,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        StartedTaskIds.Enqueue(task.Id);
        int current = Interlocked.Increment(ref _current);
        UpdateMaximum(current);
        FirstStarted.TrySetResult(true);

        try
        {
            if (_workDuration.HasValue)
            {
                await Task.Delay(_workDuration.Value, cancellationToken);
            }
            else
            {
                await Release.Task.WaitAsync(cancellationToken);
            }

            return new DownloadEngineResult(
                DownloadEngineOutcome.Success,
                Array.Empty<string>(),
                1,
                1,
                1,
                SuccessfulItems: 1);
        }
        finally
        {
            Interlocked.Decrement(ref _current);
        }
    }

    private void UpdateMaximum(int value)
    {
        int observed;
        do
        {
            observed = Volatile.Read(ref _maximum);
            if (observed >= value)
            {
                return;
            }
        }
        while (Interlocked.CompareExchange(ref _maximum, value, observed) != observed);
    }
}

internal sealed class PausableDownloadEngine : IDownloadEngine
{
    private int _runCount;
    private int _cancelledRuns;

    public DownloadEngineType EngineType => DownloadEngineType.YtDlp;

    public bool SupportsPause => true;

    public TaskCompletionSource<bool> FirstStarted { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public TaskCompletionSource<bool> SecondStarted { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public TaskCompletionSource<bool> CompleteResumedRun { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public ConcurrentQueue<Guid> StartedTaskIds { get; } = new();

    public int RunCount => Volatile.Read(ref _runCount);

    public int CancelledRuns => Volatile.Read(ref _cancelledRuns);

    public Task<MediaInfo?> GetMediaInfoAsync(
        DownloadTask task,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<MediaInfo?>(null);

    public async Task<DownloadEngineResult> DownloadAsync(
        DownloadTask task,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        int run = Interlocked.Increment(ref _runCount);
        StartedTaskIds.Enqueue(task.Id);

        if (run == 1)
        {
            progress?.Report(new DownloadProgress(
                Percentage: 37,
                DownloadedBytes: 370,
                TotalBytes: 1000,
                SpeedBytesPerSecond: 100,
                EstimatedTimeRemaining: TimeSpan.FromSeconds(6)));

            FirstStarted.TrySetResult(true);

            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                Interlocked.Increment(ref _cancelledRuns);
                return DownloadEngineResult.Cancelled();
            }
        }
        else
        {
            SecondStarted.TrySetResult(true);

            try
            {
                await CompleteResumedRun.Task.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                Interlocked.Increment(ref _cancelledRuns);
                return DownloadEngineResult.Cancelled();
            }
        }

        return new DownloadEngineResult(
            DownloadEngineOutcome.Success,
            Array.Empty<string>(),
            1000,
            1000,
            100,
            SuccessfulItems: 1);
    }
}

internal static class TestWait
{
    public static async Task UntilAsync(Func<bool> condition, TimeSpan? timeout = null)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow + (timeout ?? TimeSpan.FromSeconds(10));
        while (!condition())
        {
            if (DateTimeOffset.UtcNow >= deadline)
            {
                throw new TimeoutException("The test condition did not become true before the deadline.");
            }

            await Task.Delay(20);
        }
    }
}

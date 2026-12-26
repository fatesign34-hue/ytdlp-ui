using IDM_UltraV3Pro.Downloads;
using IDM_UltraV3Pro.Logging;
using IDM_UltraV3Pro.Models;
using IDM_UltraV3Pro.Persistence;
using IDM_UltraV3Pro.Services.Paths;

namespace IDM_UltraV3Pro.Services.Statistics;

public sealed class StatisticsService : IStatisticsService
{
    private readonly IApplicationPathService _paths;
    private readonly IAtomicJsonStore _store;
    private readonly ILoggingService _logging;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private DownloadStatistics _statistics = new();
    private int _initialized;

    public StatisticsService(
        IApplicationPathService paths,
        IAtomicJsonStore store,
        ILoggingService logging)
    {
        _paths = paths;
        _store = store;
        _logging = logging;
    }

    public event EventHandler? Changed;

    public DownloadStatistics Current
    {
        get
        {
            _gate.Wait();
            try
            {
                return Clone(_statistics);
            }
            finally
            {
                _gate.Release();
            }
        }
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _initialized, 1) != 0)
        {
            return;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            PersistenceReadResult<DownloadStatistics> read = await _store.ReadAsync(
                    _paths.StatisticsFilePath,
                    () => new DownloadStatistics(),
                    cancellationToken)
                .ConfigureAwait(false);
            _statistics = Normalize(read.Value);
            if (!string.IsNullOrWhiteSpace(read.Warning))
            {
                _logging.Warning("Statistics", read.Warning);
            }

            if (_statistics.SchemaVersion != DownloadStatistics.CurrentSchemaVersion)
            {
                _statistics.SchemaVersion = DownloadStatistics.CurrentSchemaVersion;
                await PersistLockedAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<bool> RecordAsync(
        DownloadTask task,
        DownloadEngineResult? result,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(task);
        return RecordAttemptAsync(task.CaptureAttempt(), result, cancellationToken);
    }

    public async Task<bool> RecordAttemptAsync(
        DownloadAttempt task,
        DownloadEngineResult? result,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(task);
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        bool recorded = false;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!_statistics.RecordedTaskIds.Add(task.AttemptId))
            {
                return false;
            }

            recorded = true;
            _statistics.TotalDownloads++;
            _statistics.LastDownloadAt = task.CompletedAt ?? DateTimeOffset.Now;
            DownloadEngineOutcome? outcome = result?.Outcome;
            if (outcome == DownloadEngineOutcome.PartialSuccess)
            {
                _statistics.PartialDownloads++;
            }
            else if (task.Status == DownloadStatus.Completed)
            {
                _statistics.SuccessfulDownloads++;
            }
            else if (task.Status == DownloadStatus.Cancelled)
            {
                _statistics.CancelledDownloads++;
            }
            else
            {
                _statistics.FailedDownloads++;
            }

            long bytes = task.Status == DownloadStatus.Completed ? Math.Max(0, task.DownloadedBytes) : 0;
            _statistics.TotalDownloadedBytes = checked(_statistics.TotalDownloadedBytes + bytes);
            if (task.Status == DownloadStatus.Completed && task.StartedAt.HasValue && task.CompletedAt.HasValue)
            {
                double seconds = (task.CompletedAt.Value - task.StartedAt.Value).TotalSeconds;
                if (seconds > 0)
                {
                    _statistics.TotalSuccessfulDurationSeconds += seconds;
                }
            }

            string dateKey = (_statistics.LastDownloadAt ?? DateTimeOffset.Now).ToLocalTime().ToString("yyyy-MM-dd");
            DownloadStatisticsBucket daily = GetOrAdd(_statistics.Daily, dateKey);
            IncrementBucket(daily, task.Status, outcome, bytes);
            Increment(_statistics.BySite, GetSite(task.Url));
            Increment(_statistics.ByEngine, task.EngineType.ToString());
            Increment(_statistics.ByFormat, string.IsNullOrWhiteSpace(task.SelectedFormat)
                ? task.DownloadMode.ToString()
                : task.SelectedFormat);

            TrimDaily(_statistics.Daily, 90);
            await PersistLockedAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }

        if (recorded)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return recorded;
    }

    public IReadOnlyDictionary<string, DownloadStatisticsBucket> GetRecentDays(int days = 7)
    {
        days = Math.Clamp(days, 1, 90);
        DateOnly minimum = DateOnly.FromDateTime(DateTime.Today.AddDays(-(days - 1)));
        _gate.Wait();
        try
        {
            return _statistics.Daily
                .Where(item => DateOnly.TryParse(item.Key, out DateOnly date) && date >= minimum)
                .OrderBy(item => item.Key, StringComparer.Ordinal)
                .ToDictionary(item => item.Key, item => Clone(item.Value), StringComparer.Ordinal);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task ResetAsync(CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _statistics = new DownloadStatistics();
            await PersistLockedAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private async Task EnsureInitializedAsync(CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _initialized) == 0)
        {
            await InitializeAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private Task PersistLockedAsync(CancellationToken cancellationToken) =>
        _store.WriteAsync(_paths.StatisticsFilePath, _statistics, cancellationToken);

    private static DownloadStatistics Normalize(DownloadStatistics statistics)
    {
        statistics.RecordedTaskIds ??= new HashSet<Guid>();
        statistics.Daily = new Dictionary<string, DownloadStatisticsBucket>(
            statistics.Daily ?? new Dictionary<string, DownloadStatisticsBucket>(),
            StringComparer.Ordinal);
        statistics.BySite = new Dictionary<string, long>(
            statistics.BySite ?? new Dictionary<string, long>(),
            StringComparer.OrdinalIgnoreCase);
        statistics.ByEngine = new Dictionary<string, long>(
            statistics.ByEngine ?? new Dictionary<string, long>(),
            StringComparer.OrdinalIgnoreCase);
        statistics.ByFormat = new Dictionary<string, long>(
            statistics.ByFormat ?? new Dictionary<string, long>(),
            StringComparer.OrdinalIgnoreCase);
        statistics.TotalDownloadedBytes = Math.Max(0, statistics.TotalDownloadedBytes);
        statistics.TotalSuccessfulDurationSeconds = Math.Max(0, statistics.TotalSuccessfulDurationSeconds);
        return statistics;
    }

    private static DownloadStatistics Clone(DownloadStatistics source) => new()
    {
        SchemaVersion = source.SchemaVersion,
        TotalDownloads = source.TotalDownloads,
        SuccessfulDownloads = source.SuccessfulDownloads,
        PartialDownloads = source.PartialDownloads,
        FailedDownloads = source.FailedDownloads,
        CancelledDownloads = source.CancelledDownloads,
        TotalDownloadedBytes = source.TotalDownloadedBytes,
        TotalSuccessfulDurationSeconds = source.TotalSuccessfulDurationSeconds,
        LastDownloadAt = source.LastDownloadAt,
        RecordedTaskIds = new HashSet<Guid>(source.RecordedTaskIds),
        Daily = source.Daily.ToDictionary(item => item.Key, item => Clone(item.Value), StringComparer.Ordinal),
        BySite = new Dictionary<string, long>(source.BySite, StringComparer.OrdinalIgnoreCase),
        ByEngine = new Dictionary<string, long>(source.ByEngine, StringComparer.OrdinalIgnoreCase),
        ByFormat = new Dictionary<string, long>(source.ByFormat, StringComparer.OrdinalIgnoreCase)
    };

    private static DownloadStatisticsBucket Clone(DownloadStatisticsBucket bucket) => new()
    {
        Total = bucket.Total,
        Successful = bucket.Successful,
        Partial = bucket.Partial,
        Failed = bucket.Failed,
        Cancelled = bucket.Cancelled,
        Bytes = bucket.Bytes
    };

    private static DownloadStatisticsBucket GetOrAdd(
        IDictionary<string, DownloadStatisticsBucket> dictionary,
        string key)
    {
        if (!dictionary.TryGetValue(key, out DownloadStatisticsBucket? bucket))
        {
            bucket = new DownloadStatisticsBucket();
            dictionary[key] = bucket;
        }

        return bucket;
    }

    private static void IncrementBucket(
        DownloadStatisticsBucket bucket,
        DownloadStatus status,
        DownloadEngineOutcome? outcome,
        long bytes)
    {
        bucket.Total++;
        bucket.Bytes = checked(bucket.Bytes + bytes);
        if (outcome == DownloadEngineOutcome.PartialSuccess)
        {
            bucket.Partial++;
        }
        else if (status == DownloadStatus.Completed)
        {
            bucket.Successful++;
        }
        else if (status == DownloadStatus.Cancelled)
        {
            bucket.Cancelled++;
        }
        else
        {
            bucket.Failed++;
        }
    }

    private static void Increment(IDictionary<string, long> dictionary, string key)
    {
        key = string.IsNullOrWhiteSpace(key) ? "unknown" : key;
        dictionary[key] = dictionary.TryGetValue(key, out long count) ? count + 1 : 1;
    }

    private static string GetSite(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) ? uri.Host : "unknown";

    private static void TrimDaily(IDictionary<string, DownloadStatisticsBucket> daily, int maximumDays)
    {
        foreach (string oldKey in daily.Keys.OrderByDescending(key => key, StringComparer.Ordinal).Skip(maximumDays).ToArray())
        {
            daily.Remove(oldKey);
        }
    }
}

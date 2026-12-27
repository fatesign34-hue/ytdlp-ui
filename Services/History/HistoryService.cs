using System.Text.Json;
using IDM_UltraV3Pro.Downloads;
using IDM_UltraV3Pro.Logging;
using IDM_UltraV3Pro.Models;
using IDM_UltraV3Pro.Persistence;
using IDM_UltraV3Pro.Services.Paths;

namespace IDM_UltraV3Pro.Services.History;

public sealed class HistoryService : IHistoryService
{
    private const int MaximumRecords = 20_000;
    private readonly IApplicationPathService _paths;
    private readonly IAtomicJsonStore _store;
    private readonly ILoggingService _logging;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private HistoryDocument _document = new();
    private int _initialized;

    public HistoryService(
        IApplicationPathService paths,
        IAtomicJsonStore store,
        ILoggingService logging)
    {
        _paths = paths;
        _store = store;
        _logging = logging;
    }

    public event EventHandler? Changed;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _initialized, 1) != 0)
        {
            return;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            HistoryDocument? migrated = await TryReadLegacyArrayAsync(cancellationToken).ConfigureAwait(false);
            if (migrated is not null)
            {
                _document = migrated;
                await _store.WriteAsync(_paths.HistoryFilePath, _document, cancellationToken).ConfigureAwait(false);
                _logging.Information("History", $"Migrated {_document.Items.Count} legacy history records.");
                return;
            }

            PersistenceReadResult<HistoryDocument> read = await _store.ReadAsync(
                    _paths.HistoryFilePath,
                    () => new HistoryDocument(),
                    cancellationToken)
                .ConfigureAwait(false);
            _document = Normalize(read.Value);
            if (!string.IsNullOrWhiteSpace(read.Warning))
            {
                _logging.Warning("History", read.Warning);
            }

            if (_document.SchemaVersion != HistoryDocument.CurrentSchemaVersion)
            {
                _document.SchemaVersion = HistoryDocument.CurrentSchemaVersion;
                await PersistLockedAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public IReadOnlyList<DownloadHistoryItem> GetSnapshot()
    {
        _gate.Wait();
        try
        {
            return _document.Items.OrderByDescending(item => item.DownloadTime).ToArray();
        }
        finally
        {
            _gate.Release();
        }
    }

    public IReadOnlyList<DownloadHistoryItem> Search(string? keyword, string? status = null)
    {
        string term = keyword?.Trim() ?? string.Empty;
        return GetSnapshot().Where(item =>
                (string.IsNullOrWhiteSpace(status)
                 || string.Equals(item.Status, status, StringComparison.OrdinalIgnoreCase))
                && (term.Length == 0
                    || item.Title.Contains(term, StringComparison.CurrentCultureIgnoreCase)
                    || item.Url.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || item.FilePath.Contains(term, StringComparison.CurrentCultureIgnoreCase)))
            .ToArray();
    }

    public Task RecordAsync(
        DownloadTask task,
        DownloadEngineResult? result,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(task);
        return RecordAttemptAsync(task.CaptureAttempt(), result, cancellationToken);
    }

    public async Task RecordAttemptAsync(
        DownloadAttempt task,
        DownloadEngineResult? result,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(task);
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        DownloadHistoryItem item = CreateItem(task, result);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _document.Items.Add(item);
            if (_document.Items.Count > MaximumRecords)
            {
                _document.Items = _document.Items
                    .OrderByDescending(record => record.DownloadTime)
                    .Take(MaximumRecords)
                    .ToList();
            }

            await PersistLockedAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task<bool> RemoveAsync(Guid recordId, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        bool removed;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            removed = _document.Items.RemoveAll(item => item.Id == recordId) > 0;
            if (removed)
            {
                await PersistLockedAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }

        if (removed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return removed;
    }

    public async Task ClearAsync(CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _document.Items.Clear();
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
        _store.WriteAsync(_paths.HistoryFilePath, _document, cancellationToken);

    private async Task<HistoryDocument?> TryReadLegacyArrayAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_paths.HistoryFilePath))
        {
            return null;
        }

        try
        {
            string json = await File.ReadAllTextAsync(_paths.HistoryFilePath, cancellationToken).ConfigureAwait(false);
            if (!json.AsSpan().TrimStart().StartsWith("[", StringComparison.Ordinal))
            {
                return null;
            }

            List<LegacyHistoryItem>? legacy = JsonSerializer.Deserialize<List<LegacyHistoryItem>>(
                json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return new HistoryDocument
            {
                Items = legacy?.OfType<LegacyHistoryItem>().Select(MapLegacy).ToList() ?? new List<DownloadHistoryItem>()
            };
        }
        catch (JsonException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static DownloadHistoryItem CreateItem(DownloadAttempt task, DownloadEngineResult? result)
    {
        string[] outputs = task.OutputFiles.Where(path => !string.IsNullOrWhiteSpace(path)).ToArray();
        long bytes = SumFileSizes(outputs);
        string status = result?.Outcome == DownloadEngineOutcome.PartialSuccess
            ? nameof(DownloadEngineOutcome.PartialSuccess)
            : task.Status.ToString();
        return new DownloadHistoryItem
        {
            TaskId = task.Id,
            Url = task.Url,
            Site = Uri.TryCreate(task.Url, UriKind.Absolute, out Uri? uri) ? uri.Host : string.Empty,
            Title = task.Title,
            SaveFolder = task.SaveFolder,
            FilePath = task.OutputFilePath,
            OutputFiles = outputs.ToList(),
            Engine = task.EngineType.ToString(),
            DownloadMode = task.DownloadMode.ToString(),
            SelectedFormat = task.SelectedFormat,
            Status = status,
            ErrorSummary = SensitiveDataRedactor.Redact(task.ErrorMessage),
            CreatedAt = task.CreatedAt,
            StartedAt = task.StartedAt,
            CompletedAt = task.CompletedAt,
            FileSize = bytes > 0 ? bytes : task.DownloadedBytes,
            AverageSpeedBytesPerSecond = task.AverageSpeedBytesPerSecond,
            RetryCount = task.RetryCount
        };
    }

    private static long SumFileSizes(IEnumerable<string> files)
    {
        long total = 0;
        foreach (string file in files)
        {
            try
            {
                if (File.Exists(file))
                {
                    total = checked(total + new FileInfo(file).Length);
                }
            }
            catch (Exception) when (total >= 0)
            {
                return total;
            }
        }

        return total;
    }

    private static HistoryDocument Normalize(HistoryDocument document)
    {
        document.Items ??= new List<DownloadHistoryItem>();
        // JSON may contain null entries even when the model uses non-nullable types.
        document.Items.RemoveAll(item => item is null);
        foreach (DownloadHistoryItem item in document.Items)
        {
            item.OutputFiles ??= new List<string>();
            item.OutputFiles.RemoveAll(string.IsNullOrWhiteSpace);
            item.Url ??= string.Empty;
            item.Title ??= string.Empty;
            item.FilePath ??= string.Empty;
        }

        return document;
    }

    private static DownloadHistoryItem MapLegacy(LegacyHistoryItem legacy)
    {
        DateTimeOffset created = legacy.CreateTime == default
            ? DateTimeOffset.Now
            : new DateTimeOffset(legacy.CreateTime);
        DateTimeOffset? completed = legacy.FinishTime == default
            ? null
            : new DateTimeOffset(legacy.FinishTime);
        return new DownloadHistoryItem
        {
            TaskId = legacy.Id,
            Url = legacy.Url ?? string.Empty,
            Site = Uri.TryCreate(legacy.Url, UriKind.Absolute, out Uri? uri) ? uri.Host : string.Empty,
            Title = legacy.Title ?? string.Empty,
            SaveFolder = legacy.SaveFolder ?? string.Empty,
            FilePath = legacy.FilePath ?? string.Empty,
            OutputFiles = string.IsNullOrWhiteSpace(legacy.FilePath) ? new List<string>() : new List<string> { legacy.FilePath },
            Engine = legacy.Engine ?? string.Empty,
            Status = legacy.Status ?? string.Empty,
            CreatedAt = created,
            StartedAt = null,
            CompletedAt = completed,
            FileSize = Math.Max(0, legacy.FileSize)
        };
    }

    private sealed class LegacyHistoryItem
    {
        public Guid Id { get; set; }
        public string? Url { get; set; }
        public string? Title { get; set; }
        public string? SaveFolder { get; set; }
        public string? FilePath { get; set; }
        public string? Engine { get; set; }
        public string? Status { get; set; }
        public DateTime CreateTime { get; set; }
        public DateTime FinishTime { get; set; }
        public long FileSize { get; set; }
    }
}

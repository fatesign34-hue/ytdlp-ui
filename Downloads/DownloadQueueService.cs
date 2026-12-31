using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using IDM_UltraV3Pro.Infrastructure;
using IDM_UltraV3Pro.Logging;
using IDM_UltraV3Pro.Models;
using IDM_UltraV3Pro.Services.Settings;

namespace IDM_UltraV3Pro.Downloads;

public sealed class DownloadQueueService : IDownloadQueueService
{
    private const int MaximumWorkers = 16;
    private static readonly TimeSpan SessionStopTimeout = TimeSpan.FromSeconds(15);

    // A cancelled queue entry may still be waiting at the concurrency gate when its task is retried.
    private sealed record QueuedDownload(DownloadTask Task, Guid AttemptId, CancellationToken Cancellation);

    private readonly Channel<QueuedDownload> _channel;
    private readonly Dictionary<DownloadEngineType, IDownloadEngine> _engines;
    private readonly ISettingsService _settings;
    private readonly IUiDispatcher _dispatcher;
    private readonly ILoggingService _logging;
    private readonly DynamicConcurrencyGate _gate;
    private readonly CancellationTokenSource _shutdown = new();
    private readonly ConcurrentDictionary<Guid, DownloadTask> _taskIndex = new();
    private readonly ConcurrentDictionary<Guid, Guid> _queued = new();
    private readonly ConcurrentDictionary<Guid, byte> _running = new();
    private readonly ConcurrentDictionary<Guid, ActiveDownloadSession> _activeSessions = new();
    private readonly Lazy<Task> _stop;
    private readonly ObservableCollection<DownloadTask> _mutableTasks = new();
    private readonly OutputStemReservation _outputStems = new();
    private readonly ConditionalWeakTable<DownloadTask, PreviewStamp> _previews = new();
    private readonly TimeProvider _clock;
    private int _settingsRevision;
    private readonly Task[] _workers;
    private int _queuePaused;
    private int _stopped;

    public DownloadQueueService(
        IEnumerable<IDownloadEngine> engines,
        ISettingsService settings,
        IUiDispatcher dispatcher,
        ILoggingService logging,
        TimeProvider? clock = null)
    {
        _clock = clock ?? TimeProvider.System;
        _stop = new Lazy<Task>(StopCoreAsync);
        _engines = engines.ToDictionary(engine => engine.EngineType);
        _settings = settings;
        _dispatcher = dispatcher;
        _logging = logging;
        _gate = new DynamicConcurrencyGate(settings.Current.MaxConcurrentDownloads);
        _channel = Channel.CreateUnbounded<QueuedDownload>(new UnboundedChannelOptions
        {
            AllowSynchronousContinuations = false,
            SingleReader = false,
            SingleWriter = false
        });
        Tasks = new ReadOnlyObservableCollection<DownloadTask>(_mutableTasks);
        _settings.SettingsChanged += OnSettingsChanged;
        _workers = Enumerable.Range(0, MaximumWorkers)
            .Select(_ => Task.Run(() => WorkerAsync(_shutdown.Token)))
            .ToArray();
    }

    public event EventHandler<DownloadTaskTerminalEventArgs>? TaskTerminal;

    public event EventHandler? QueueChanged;

    public ReadOnlyObservableCollection<DownloadTask> Tasks { get; }

    public bool IsQueuePaused => Volatile.Read(ref _queuePaused) != 0;

    public int RunningCount => _running.Count;

    public int QueuedCount => _queued.Count;

    private sealed record PreviewStamp(string Url, int SettingsRevision, long Timestamp);

    /// <summary>Resolve one unqueued task. Never retain extractor JSON or signed resource URLs in the cache.</summary>
    public async Task<MediaInfo> PreviewMediaAsync(DownloadTask task, CancellationToken cancellationToken)
    {
        ThrowIfStopped();
        if (task.Status != DownloadStatus.Created || task.EngineType != DownloadEngineType.YtDlp
            || task.DownloadPlaylist || task.DownloadMode == DownloadMode.DirectFile)
        {
            throw new InvalidOperationException(UiText.Get("SingleOnly"));
        }

        string url = task.Url;
        if (!UrlValidator.TryValidateHttps(url, out _, out string error))
        {
            throw new ArgumentException(error);
        }

        _previews.Remove(task);
        int revision = Volatile.Read(ref _settingsRevision);
        task.IsSingleMediaPreview = true;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdown.Token);
        IDownloadEngine engine = _engines[DownloadEngineType.YtDlp];
        MediaInfo? info = await Task.Run(() => engine.GetMediaInfoAsync(task, linked.Token), linked.Token);
        linked.Token.ThrowIfCancellationRequested();
        if (info is null || info.IsPlaylist)
        {
            throw new InvalidOperationException(UiText.Get("PlaylistHint"));
        }

        if (task.Status != DownloadStatus.Created || url != task.Url || revision != Volatile.Read(ref _settingsRevision))
        {
            throw new InvalidOperationException(UiText.Get("Stale"));
        }

        task.ApplyMetadata(info with { ThumbnailUrl = null });
        _previews.AddOrUpdate(task, new PreviewStamp(url, revision, _clock.GetTimestamp()));
        return info;
    }

    public Task<string> PreviewOutputStemAsync(string folder, string title, CancellationToken cancellationToken) =>
        Task.Run(() => _outputStems.Preview(folder, title, cancellationToken), cancellationToken);

    private bool ConsumePreview(DownloadTask task)
    {
        return _previews.Remove(task, out PreviewStamp? stamp)
            && task.IsSingleMediaPreview && !task.DownloadPlaylist && task.RetryCount == 0
            && task.EngineType == DownloadEngineType.YtDlp && task.Url == stamp.Url
            && stamp.SettingsRevision == Volatile.Read(ref _settingsRevision)
            && _clock.GetElapsedTime(stamp.Timestamp) < TimeSpan.FromMinutes(5);
    }

    public async Task EnqueueAsync(DownloadTask task, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(task);
        ThrowIfStopped();
        cancellationToken.ThrowIfCancellationRequested();
        if (!UrlValidator.TryValidateHttps(task.Url, out _, out string error))
        {
            throw new ArgumentException(error, nameof(task));
        }

        if (string.IsNullOrWhiteSpace(task.SaveFolder))
        {
            task.SaveFolder = _settings.Current.DownloadPath;
        }

        // A cancelled dispatcher operation must not leave a hidden task in the index.
        await _dispatcher.InvokeAsync(() =>
        {
            ThrowIfStopped();
            cancellationToken.ThrowIfCancellationRequested();
            task.PrepareForQueue(isRetry: false);
            if (_taskIndex.TryAdd(task.Id, task))
            {
                _mutableTasks.Add(task);
            }
        }, cancellationToken).ConfigureAwait(false);

        try
        {
            await WriteQueuedAsync(task, _shutdown.Token).ConfigureAwait(false);
        }
        catch
        {
            _queued.TryRemove(task.Id, out _);
            if (task.Status == DownloadStatus.Queued)
            {
                task.MarkCancelled();
                NotifyTerminalOnce(task, null);
            }

            throw;
        }

        RaiseQueueChanged();
    }

    public Task<TaskOperationResult> CancelAsync(DownloadTask task)
    {
        ArgumentNullException.ThrowIfNull(task);
        if (!task.CanCancel)
        {
            return Task.FromResult(TaskOperationResult.Localized(false, "NoCancel"));
        }

        if (task.Status == DownloadStatus.Paused)
        {
            task.RequestCancellation();
            task.MarkCancelled();
            NotifyTerminalOnce(task, null);
            RaiseQueueChanged();
            return Task.FromResult(TaskOperationResult.Localized(true, "CancelledPaused"));
        }

        if (_activeSessions.TryGetValue(task.Id, out ActiveDownloadSession? session))
        {
            if (!session.TryRequestStop(DownloadStopReason.Cancel))
            {
                return Task.FromResult(TaskOperationResult.Localized(false, "Busy"));
            }

            task.RequestCancellation();
            session.Cancel();
            if (task.Status == DownloadStatus.WaitingForDependency)
            {
                HandleInterruptedTask(task, session);
            }

            RaiseQueueChanged();
            return Task.FromResult(TaskOperationResult.Localized(true, "CancelRequested"));
        }

        task.RequestCancellation();
        if (!_running.ContainsKey(task.Id)
            && task.Status is DownloadStatus.Queued or DownloadStatus.WaitingForDependency or DownloadStatus.Created)
        {
            _queued.TryRemove(task.Id, out _);
            task.MarkCancelled();
            NotifyTerminalOnce(task, null);
        }

        RaiseQueueChanged();
        return Task.FromResult(TaskOperationResult.Localized(true, "CancelRequested"));
    }

    public async Task<TaskOperationResult> RetryAsync(
        DownloadTask task,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(task);
        ThrowIfStopped();
        bool isRetry = task.Status is DownloadStatus.Failed or DownloadStatus.Cancelled;
        if (!isRetry && task.Status != DownloadStatus.WaitingForDependency)
        {
            return TaskOperationResult.Localized(false, "NoRetry");
        }

        if (_activeSessions.TryGetValue(task.Id, out ActiveDownloadSession? previous))
        {
            await previous.Completion.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            ThrowIfStopped();
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (!_taskIndex.ContainsKey(task.Id)
            || (!task.CanRetry && task.Status != DownloadStatus.WaitingForDependency))
        {
            return TaskOperationResult.Localized(false, "NoRetry");
        }

        task.PrepareForQueue(task.CanRetry);
        await WriteQueuedAsync(task, _shutdown.Token).ConfigureAwait(false);
        RaiseQueueChanged();
        return TaskOperationResult.Localized(true, "Requeued");
    }

    public async Task<TaskOperationResult> PauseAsync(DownloadTask task)
    {
        ArgumentNullException.ThrowIfNull(task);
        ThrowIfStopped();

        if (!task.CanPause)
        {
            return TaskOperationResult.Localized(false, "NoPause");
        }

        if (!_activeSessions.TryGetValue(task.Id, out ActiveDownloadSession? session))
        {
            return TaskOperationResult.Localized(false, "NoSession");
        }

        if (!session.TryRequestStop(DownloadStopReason.Pause))
        {
            return TaskOperationResult.Localized(false, "Busy");
        }

        session.Cancel();

        try
        {
            await session.Completion.Task.WaitAsync(SessionStopTimeout).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return TaskOperationResult.Localized(false, "PauseTimeout");
        }

        return task.Status switch
        {
            DownloadStatus.Paused => TaskOperationResult.Localized(true, "SoftPaused"),
            DownloadStatus.Completed => TaskOperationResult.Localized(true, "AlreadyDone"),
            _ => TaskOperationResult.Failure($"暂停结束后任务状态为 {task.Status}。")
        };
    }

    public async Task<TaskOperationResult> ResumeAsync(DownloadTask task)
    {
        ArgumentNullException.ThrowIfNull(task);
        ThrowIfStopped();

        if (!task.CanResume)
        {
            return TaskOperationResult.Localized(false, "NotPaused");
        }

        if (_activeSessions.ContainsKey(task.Id) || _running.ContainsKey(task.Id))
        {
            return TaskOperationResult.Localized(false, "Running");
        }

        task.PrepareForResume();

        try
        {
            await WriteQueuedAsync(task, _shutdown.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is OperationCanceledException or ChannelClosedException)
        {
            _queued.TryRemove(task.Id, out _);
            if (task.Status == DownloadStatus.Queued)
            {
                task.MarkCancelled();
                NotifyTerminalOnce(task, null);
            }

            RaiseQueueChanged();
            return TaskOperationResult.Localized(false, "Stopping");
        }

        RaiseQueueChanged();
        return TaskOperationResult.Localized(true, "Resuming");
    }

    public void PauseQueue()
    {
        Interlocked.Exchange(ref _queuePaused, 1);
        _gate.SetPaused(true);
        RaiseQueueChanged();
    }

    public void ResumeQueue()
    {
        Interlocked.Exchange(ref _queuePaused, 0);
        _gate.SetPaused(false);
        RaiseQueueChanged();
    }

    public async Task<bool> RemoveAsync(DownloadTask task, bool deleteDownloadedFiles = false)
    {
        ArgumentNullException.ThrowIfNull(task);
        if (task.CanCancel || _running.ContainsKey(task.Id) || _activeSessions.ContainsKey(task.Id)
            || !_taskIndex.ContainsKey(task.Id))
        {
            return false;
        }

        if (deleteDownloadedFiles)
        {
            foreach (string file in task.OutputFiles)
            {
                if (File.Exists(file))
                {
                    File.Delete(file);
                }
            }
        }

        if (!_taskIndex.TryRemove(task.Id, out _))
        {
            return false;
        }

        await _dispatcher.InvokeAsync(() => _mutableTasks.Remove(task)).ConfigureAwait(false);
        _outputStems.Release(task);
        task.Dispose();
        RaiseQueueChanged();
        return true;
    }

    public async Task<int> ClearCompletedAsync()
    {
        DownloadTask[] completed = _taskIndex.Values
            .Where(task => task.Status == DownloadStatus.Completed)
            .ToArray();
        int removed = 0;
        foreach (DownloadTask task in completed)
        {
            if (await RemoveAsync(task).ConfigureAwait(false))
            {
                removed++;
            }
        }

        return removed;
    }

    // A caller may abandon its wait, but cleanup is shared with all subsequent callers and disposal.
    public Task StopAsync(CancellationToken cancellationToken = default) =>
        _stop.Value.WaitAsync(cancellationToken);

    private async Task StopCoreAsync()
    {
        Interlocked.Exchange(ref _stopped, 1);
        _settings.SettingsChanged -= OnSettingsChanged;
        _channel.Writer.TryComplete();

        foreach (KeyValuePair<Guid, ActiveDownloadSession> pair in _activeSessions)
        {
            Guid taskId = pair.Key;
            ActiveDownloadSession session = pair.Value;
            session.TryRequestStop(DownloadStopReason.Shutdown);
            if (_taskIndex.TryGetValue(taskId, out DownloadTask? task))
            {
                task.RequestCancellation();
            }

            session.Cancel();
        }

        _shutdown.Cancel();

        foreach (DownloadTask task in _taskIndex.Values.Where(task => task.CanCancel))
        {
            task.RequestCancellation();
            if (!_running.ContainsKey(task.Id)
                && task.Status is (DownloadStatus.Queued
                    or DownloadStatus.WaitingForDependency
                    or DownloadStatus.Created
                    or DownloadStatus.Paused))
            {
                _queued.TryRemove(task.Id, out _);
                task.MarkCancelled();
                NotifyTerminalOnce(task, null);
            }
        }

        await Task.WhenAll(_workers).ConfigureAwait(false);

        foreach (DownloadTask task in _taskIndex.Values.Where(task => task.CanCancel))
        {
            _queued.TryRemove(task.Id, out _);
            task.MarkCancelled();
            NotifyTerminalOnce(task, null);
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await StopAsync().ConfigureAwait(false);
        }
        finally
        {
            _shutdown.Dispose();
            foreach (IDownloadEngine engine in _engines.Values.Distinct())
            {
                if (engine is IDisposable disposable)
                {
                    disposable.Dispose();
                }
            }
        }
    }

    private ValueTask WriteQueuedAsync(DownloadTask task, CancellationToken cancellationToken)
    {
        var entry = new QueuedDownload(task, task.AttemptId, task.CancellationToken);
        _queued[task.Id] = entry.AttemptId;
        return _channel.Writer.WriteAsync(entry, cancellationToken);
    }

    private async Task WorkerAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (QueuedDownload work in _channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                DownloadTask task = work.Task;
                var entry = new KeyValuePair<Guid, Guid>(task.Id, work.AttemptId);
                if (work.Cancellation.IsCancellationRequested || task.Status != DownloadStatus.Queued)
                {
                    _queued.TryRemove(entry);
                    continue;
                }

                using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(
                    cancellationToken,
                    work.Cancellation);
                IDisposable? lease = null;
                ActiveDownloadSession? session = null;

                try
                {
                    lease = await _gate.AcquireAsync(linked.Token).ConfigureAwait(false);
                    if (linked.IsCancellationRequested || task.Status != DownloadStatus.Queued || !_queued.TryRemove(entry))
                    {
                        continue;
                    }

                    session = new ActiveDownloadSession(
                        CancellationTokenSource.CreateLinkedTokenSource(linked.Token));
                    if (!_activeSessions.TryAdd(task.Id, session))
                    {
                        session.Dispose();
                        session = null;
                        throw new InvalidOperationException("Task already has an active download session.");
                    }

                    linked.Token.ThrowIfCancellationRequested();
                    _running[task.Id] = 0;
                    RaiseQueueChanged();
                    await ExecuteTaskAsync(task, session).ConfigureAwait(false);
                }
                catch (Exception exception) when (
                    (exception is OperationCanceledException or IOException or ObjectDisposedException)
                    && (linked.IsCancellationRequested || session?.Cancellation.IsCancellationRequested == true))
                {
                    if (session is not null && task.AttemptId == work.AttemptId)
                    {
                        HandleInterruptedTask(task, session);
                    }
                }
                catch (Exception exception)
                {
                    _logging.Error("DownloadQueue", $"Unhandled task execution error for {task.Id}.", exception);
                    if (session?.StopReason == DownloadStopReason.Pause)
                    {
                        HandleInterruptedTask(task, session);
                    }
                    else if (!IsTerminal(task.Status))
                    {
                        task.MarkFailed("internal_error", "下载协调器发生内部错误。详情已写入日志。");
                        NotifyTerminalOnce(task, null);
                    }
                }
                finally
                {
                    _queued.TryRemove(entry);

                    if (session is not null)
                    {
                        _running.TryRemove(task.Id, out _);
                        _activeSessions.TryRemove(task.Id, out _);
                        session.Completion.TrySetResult(true);
                        session.Dispose();
                    }

                    lease?.Dispose();
                    RaiseQueueChanged();
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private async Task ExecuteTaskAsync(DownloadTask task, ActiveDownloadSession session)
    {
        CancellationToken cancellationToken = session.Cancellation.Token;

        if (!_engines.TryGetValue(task.EngineType, out IDownloadEngine? engine))
        {
            task.TransitionTo(DownloadStatus.Resolving);
            task.MarkFailed("engine_missing", $"没有注册下载引擎：{task.EngineType}。");
            NotifyTerminalOnce(task, null);
            return;
        }

        task.TransitionTo(DownloadStatus.Resolving);
        task.SetSupportsPause(engine.SupportsPause);

        bool skipMetadataPreflight = task.ConsumeMetadataPreflightBypass();
        if (skipMetadataPreflight)
        {
            task.AppendInfo(UiText.Get("ContinueTransfer"));
        }
        else if (ConsumePreview(task))
        {
            task.AppendInfo(UiText.Get("ReusedPreview"));
        }
        else
        {
            try
            {
                MediaInfo? info = await engine.GetMediaInfoAsync(task, cancellationToken).ConfigureAwait(false);
                if (info is not null)
                {
                    task.ApplyMetadata(info);
                }
            }
            catch (FileNotFoundException exception)
            {
                cancellationToken.ThrowIfCancellationRequested();
                task.AppendInfo(exception.Message);
                task.TransitionTo(DownloadStatus.WaitingForDependency);
                cancellationToken.ThrowIfCancellationRequested();
                return;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                HandleInterruptedTask(task, session);
                return;
            }
            catch (MediaPreflightException exception)
            {
                cancellationToken.ThrowIfCancellationRequested();
                task.MarkFailed(exception.Code, exception.Message);
                NotifyTerminalOnce(task, DownloadEngineResult.Failed(exception.Code, exception.Message));
                return;
            }
            catch (Exception exception)
            {
                task.AppendInfo(UiText.Format("PreflightFallback", exception.Message));
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (task.EngineType == DownloadEngineType.YtDlp)
        {
            try
            {
                _outputStems.Commit(task);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                task.MarkFailed("output_name_reservation", "无法安全保留输出文件名：" + exception.Message);
                NotifyTerminalOnce(task, null);
                return;
            }
        }

        task.TransitionTo(DownloadStatus.Downloading);
        InlineProgress<DownloadProgress> progress = new(value =>
        {
            if (value.IsPostProcessing && task.Status == DownloadStatus.Downloading)
            {
                task.TransitionTo(DownloadStatus.PostProcessing);
            }

            task.ApplyProgress(value);
        });

        DownloadEngineResult result = await engine.DownloadAsync(task, progress, cancellationToken)
            .ConfigureAwait(false);

        if (session.StopReason == DownloadStopReason.Pause)
        {
            if (result.Outcome is DownloadEngineOutcome.Success or DownloadEngineOutcome.PartialSuccess)
            {
                task.MarkCompleted(result);
                NotifyTerminalOnce(task, result);
            }
            else
            {
                MarkPausedOrRecordRaceFailure(task);
            }

            return;
        }

        if (session.StopReason is DownloadStopReason.Cancel or DownloadStopReason.Shutdown)
        {
            if (result.Outcome is DownloadEngineOutcome.Success or DownloadEngineOutcome.PartialSuccess)
            {
                task.MarkCompleted(result);
            }
            else if (!IsTerminal(task.Status))
            {
                task.MarkCancelled();
            }

            NotifyTerminalOnce(task, result);
            return;
        }

        switch (result.Outcome)
        {
            case DownloadEngineOutcome.Success:
            case DownloadEngineOutcome.PartialSuccess:
                task.MarkCompleted(result);
                break;

            case DownloadEngineOutcome.Cancelled:
                task.MarkCancelled();
                break;

            default:
                task.MarkFailed(result.ErrorCode ?? "download_failed", result.ErrorMessage ?? "下载失败。");
                break;
        }

        NotifyTerminalOnce(task, result);
    }

    private void HandleInterruptedTask(DownloadTask task, ActiveDownloadSession? session)
    {
        if (IsTerminal(task.Status))
        {
            return;
        }

        if (session?.StopReason == DownloadStopReason.Pause)
        {
            MarkPausedOrRecordRaceFailure(task);
            return;
        }

        if (task.CanCancel)
        {
            task.MarkCancelled();
            NotifyTerminalOnce(task, null);
        }
    }

    private void MarkPausedOrRecordRaceFailure(DownloadTask task)
    {
        if (task.Status == DownloadStatus.Downloading)
        {
            task.MarkPaused();
            return;
        }

        if (task.Status == DownloadStatus.PostProcessing)
        {
            task.MarkFailed(
                "pause_postprocessing_race",
                "暂停请求到达时任务已经进入后处理阶段。为避免损坏中间文件，本次任务已停止；请使用重试重新验证输出。");
            NotifyTerminalOnce(task, null);
            return;
        }

        if (!IsTerminal(task.Status))
        {
            task.MarkFailed("pause_state_error", $"无法从状态 {task.Status} 安全进入暂停状态。");
            NotifyTerminalOnce(task, null);
        }
    }

    private static bool IsTerminal(DownloadStatus status) =>
        status is DownloadStatus.Completed or DownloadStatus.Failed or DownloadStatus.Cancelled;

    private void NotifyTerminalOnce(DownloadTask task, DownloadEngineResult? result)
    {
        if (task.TryMarkTerminalReported())
        {
            TaskTerminal?.Invoke(this, new DownloadTaskTerminalEventArgs(task, result));
        }
    }

    private void RaiseQueueChanged() => QueueChanged?.Invoke(this, EventArgs.Empty);

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        Interlocked.Increment(ref _settingsRevision);
        _gate.SetLimit(settings.MaxConcurrentDownloads);
        RaiseQueueChanged();
    }

    private void ThrowIfStopped()
    {
        if (Volatile.Read(ref _stopped) != 0)
        {
            throw new ObjectDisposedException(nameof(DownloadQueueService));
        }
    }

    private sealed class ActiveDownloadSession : IDisposable
    {
        private int _stopReason;
        private int _disposed;

        public ActiveDownloadSession(CancellationTokenSource cancellation)
        {
            Cancellation = cancellation;
        }

        public CancellationTokenSource Cancellation { get; }

        public TaskCompletionSource<bool> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public DownloadStopReason StopReason =>
            (DownloadStopReason)Volatile.Read(ref _stopReason);

        public bool TryRequestStop(DownloadStopReason reason)
        {
            if (reason == DownloadStopReason.None)
            {
                throw new ArgumentOutOfRangeException(nameof(reason));
            }

            return Interlocked.CompareExchange(
                       ref _stopReason,
                       (int)reason,
                       (int)DownloadStopReason.None) ==
                   (int)DownloadStopReason.None;
        }

        public void Cancel()
        {
            try
            {
                Cancellation.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                Cancellation.Dispose();
            }
        }
    }
}

using System.Collections.Concurrent;
using System.Collections.ObjectModel;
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

    private readonly Channel<DownloadTask> _channel;
    private readonly Dictionary<DownloadEngineType, IDownloadEngine> _engines;
    private readonly ISettingsService _settings;
    private readonly IUiDispatcher _dispatcher;
    private readonly ILoggingService _logging;
    private readonly DynamicConcurrencyGate _gate;
    private readonly CancellationTokenSource _shutdown = new();
    private readonly ConcurrentDictionary<Guid, DownloadTask> _taskIndex = new();
    private readonly ConcurrentDictionary<Guid, byte> _queued = new();
    private readonly ConcurrentDictionary<Guid, byte> _running = new();
    private readonly ConcurrentDictionary<Guid, ActiveDownloadSession> _activeSessions = new();
    private readonly ConcurrentDictionary<(Guid Id, int Retry), byte> _terminalNotifications = new();
    private readonly ObservableCollection<DownloadTask> _mutableTasks = new();
    private readonly OutputStemReservation _outputStems = new();
    private readonly Task[] _workers;
    private int _queuePaused;
    private int _stopped;

    public DownloadQueueService(
        IEnumerable<IDownloadEngine> engines,
        ISettingsService settings,
        IUiDispatcher dispatcher,
        ILoggingService logging)
    {
        _engines = engines.ToDictionary(engine => engine.EngineType);
        _settings = settings;
        _dispatcher = dispatcher;
        _logging = logging;
        _gate = new DynamicConcurrencyGate(settings.Current.MaxConcurrentDownloads);
        _channel = Channel.CreateUnbounded<DownloadTask>(new UnboundedChannelOptions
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

    public async Task EnqueueAsync(DownloadTask task, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(task);
        ThrowIfStopped();
        if (!UrlValidator.TryValidateHttps(task.Url, out _, out string error))
        {
            throw new ArgumentException(error, nameof(task));
        }

        if (string.IsNullOrWhiteSpace(task.SaveFolder))
        {
            task.SaveFolder = _settings.Current.DownloadPath;
        }

        bool alreadyTracked = _taskIndex.ContainsKey(task.Id);
        task.PrepareForQueue(isRetry: false);
        if (!alreadyTracked)
        {
            _taskIndex[task.Id] = task;
            await _dispatcher.InvokeAsync(() => _mutableTasks.Add(task), cancellationToken).ConfigureAwait(false);
        }

        _queued[task.Id] = 0;
        try
        {
            await _channel.Writer.WriteAsync(task, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            _queued.TryRemove(task.Id, out _);
            if (task.Status == DownloadStatus.Queued)
            {
                task.MarkCancelled();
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
            return Task.FromResult(TaskOperationResult.Failure("该任务当前不能取消。"));
        }

        if (task.Status == DownloadStatus.Paused)
        {
            task.RequestCancellation();
            task.MarkCancelled();
            NotifyTerminalOnce(task, null);
            RaiseQueueChanged();
            return Task.FromResult(TaskOperationResult.Success("已取消暂停中的任务；临时文件保持不变。"));
        }

        if (_activeSessions.TryGetValue(task.Id, out ActiveDownloadSession? session))
        {
            if (!session.TryRequestStop(DownloadStopReason.Cancel))
            {
                return Task.FromResult(TaskOperationResult.Failure("任务已经在停止、暂停或取消过程中。"));
            }

            task.RequestCancellation();
            session.Cancel();
            RaiseQueueChanged();
            return Task.FromResult(TaskOperationResult.Success("已请求取消任务。"));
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
        return Task.FromResult(TaskOperationResult.Success("已请求取消任务。"));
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
            return TaskOperationResult.Failure("只有失败、取消或等待依赖的任务可以重新排队。");
        }

        task.PrepareForQueue(isRetry);
        _queued[task.Id] = 0;
        await _channel.Writer.WriteAsync(task, cancellationToken).ConfigureAwait(false);
        RaiseQueueChanged();
        return TaskOperationResult.Success("任务已重新加入队列。");
    }

    public async Task<TaskOperationResult> PauseAsync(DownloadTask task)
    {
        ArgumentNullException.ThrowIfNull(task);
        ThrowIfStopped();

        if (!task.CanPause)
        {
            return TaskOperationResult.Failure("当前任务不处于可暂停的 yt-dlp 下载阶段。");
        }

        if (!_activeSessions.TryGetValue(task.Id, out ActiveDownloadSession? session))
        {
            return TaskOperationResult.Failure("没有找到任务的活动下载会话。");
        }

        if (!session.TryRequestStop(DownloadStopReason.Pause))
        {
            return TaskOperationResult.Failure("任务已经在停止、暂停或取消过程中。");
        }

        session.Cancel();

        try
        {
            await session.Completion.Task.WaitAsync(SessionStopTimeout).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return TaskOperationResult.Failure("暂停请求已发送，但下载进程未在限定时间内退出。请查看任务日志。");
        }

        return task.Status switch
        {
            DownloadStatus.Paused => TaskOperationResult.Success("任务已软暂停，临时文件已保留。"),
            DownloadStatus.Completed => TaskOperationResult.Success("任务在暂停请求生效前已经完成。"),
            _ => TaskOperationResult.Failure($"暂停结束后任务状态为 {task.Status}。")
        };
    }

    public async Task<TaskOperationResult> ResumeAsync(DownloadTask task)
    {
        ArgumentNullException.ThrowIfNull(task);
        ThrowIfStopped();

        if (!task.CanResume)
        {
            return TaskOperationResult.Failure("该任务当前不处于已暂停状态。");
        }

        if (_activeSessions.ContainsKey(task.Id) || _running.ContainsKey(task.Id))
        {
            return TaskOperationResult.Failure("该任务仍存在活动运行会话，暂时不能恢复。");
        }

        task.PrepareForResume();
        _queued[task.Id] = 0;

        try
        {
            await _channel.Writer.WriteAsync(task, _shutdown.Token).ConfigureAwait(false);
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
            return TaskOperationResult.Failure("队列正在停止，无法恢复任务。");
        }

        RaiseQueueChanged();
        return TaskOperationResult.Success("任务已重新加入队列，将尝试从已有临时文件继续。");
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
        if (task.CanCancel || _running.ContainsKey(task.Id) || _activeSessions.ContainsKey(task.Id))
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

        _taskIndex.TryRemove(task.Id, out _);
        await _dispatcher.InvokeAsync(() => _mutableTasks.Remove(task)).ConfigureAwait(false);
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

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _stopped, 1) != 0)
        {
            return;
        }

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

        await Task.WhenAll(_workers).WaitAsync(cancellationToken).ConfigureAwait(false);

        foreach (DownloadTask task in _taskIndex.Values.Where(task => task.Status == DownloadStatus.Paused))
        {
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

    private async Task WorkerAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (DownloadTask task in _channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                if (task.Status != DownloadStatus.Queued)
                {
                    _queued.TryRemove(task.Id, out _);
                    continue;
                }

                using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(
                    cancellationToken,
                    task.CancellationToken);
                IDisposable? lease = null;
                ActiveDownloadSession? session = null;

                try
                {
                    lease = await _gate.AcquireAsync(linked.Token).ConfigureAwait(false);
                    if (task.Status != DownloadStatus.Queued)
                    {
                        continue;
                    }

                    _queued.TryRemove(task.Id, out _);

                    session = new ActiveDownloadSession(
                        CancellationTokenSource.CreateLinkedTokenSource(linked.Token));
                    if (!_activeSessions.TryAdd(task.Id, session))
                    {
                        session.Dispose();
                        session = null;
                        throw new InvalidOperationException("Task already has an active download session.");
                    }

                    _running[task.Id] = 0;
                    RaiseQueueChanged();
                    await ExecuteTaskAsync(task, session).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                    when (linked.IsCancellationRequested || session?.Cancellation.IsCancellationRequested == true)
                {
                    HandleInterruptedTask(task, session);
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
                    lease?.Dispose();
                    _queued.TryRemove(task.Id, out _);
                    _running.TryRemove(task.Id, out _);

                    if (session is not null)
                    {
                        _activeSessions.TryRemove(task.Id, out _);
                        session.Completion.TrySetResult(true);
                        session.Dispose();
                    }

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
            task.AppendInfo("恢复任务：已跳过重复媒体信息预检，直接尝试从已有临时文件继续。");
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
                task.AppendInfo(exception.Message);
                task.TransitionTo(DownloadStatus.WaitingForDependency);
                return;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                HandleInterruptedTask(task, session);
                return;
            }
            catch (Exception exception)
            {
                task.AppendInfo("媒体信息预检失败，将由下载阶段返回最终诊断：" + exception.Message);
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
        if (_terminalNotifications.TryAdd((task.Id, task.RetryCount), 0))
        {
            TaskTerminal?.Invoke(this, new DownloadTaskTerminalEventArgs(task, result));
        }
    }

    private void RaiseQueueChanged() => QueueChanged?.Invoke(this, EventArgs.Empty);

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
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

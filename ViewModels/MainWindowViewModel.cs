using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using IDM_UltraV3Pro.AppServices;
using IDM_UltraV3Pro.Downloads;
using IDM_UltraV3Pro.Models;
using IDM_UltraV3Pro.Models.Dependencies;

namespace IDM_UltraV3Pro.ViewModels;

public sealed class MainWindowViewModel : ObservableObject, IDisposable
{
    private readonly ApplicationServices _services;
    private readonly SynchronizationContext _uiContext;

    private string _urlInput = string.Empty;
    private string _statusMessage = "正在初始化…";
    private string _dependencySummary = "正在检查下载组件…";
    private string _pendingClipboardUrl = string.Empty;

    private DownloadMode _selectedMode;
    private string _selectedResolution;
    private string _selectedContainer;

    private bool _dependenciesReady;
    private bool _clipboardNoticeVisible;

    private int _runningCount;
    private int _queuedCount;
    private int _historyCount;

    private long _totalDownloads;
    private long _successfulDownloads;
    private long _totalBytes;

    private double _averageSpeed;
    private bool _disposed;

    public MainWindowViewModel(ApplicationServices services)
    {
        _services = services;
        _uiContext = SynchronizationContext.Current ?? new SynchronizationContext();

        AppSettings settings = services.Settings.Current;

        _selectedMode = settings.DefaultDownloadMode;
        _selectedResolution = settings.PreferredResolution;
        _selectedContainer = settings.PreferredVideoContainer;

        AddUrlCommand = new AsyncRelayCommand(
            AddUrlAsync,
            CanAddUrl,
            ReportError);

        PasteCommand = new RelayCommand(PasteFromClipboard);

        PauseQueueCommand = new RelayCommand(PauseQueue);

        ResumeQueueCommand = new RelayCommand(ResumeQueue);

        ClearCompletedCommand = new AsyncRelayCommand(
            ClearCompletedAsync,
            onError: ReportError);

        PauseTaskCommand = new AsyncRelayCommand(
            PauseTaskAsync,
            parameter => parameter is DownloadTask task && task.CanPause,
            ReportError);

        ResumeTaskCommand = new AsyncRelayCommand(
            ResumeTaskAsync,
            parameter => parameter is DownloadTask task && task.CanResume,
            ReportError);

        CancelTaskCommand = new AsyncRelayCommand(
            CancelTaskAsync,
            parameter => parameter is DownloadTask task && task.CanCancel,
            ReportError);

        RetryTaskCommand = new AsyncRelayCommand(
            RetryTaskAsync,
            parameter => parameter is DownloadTask task && task.CanRetry,
            ReportError);

        RemoveTaskCommand = new AsyncRelayCommand(
            RemoveTaskAsync,
            parameter => parameter is DownloadTask task &&
                task.Status is DownloadStatus.Completed
                    or DownloadStatus.Failed
                    or DownloadStatus.Cancelled,
            ReportError);

        OpenFileCommand = new RelayCommand(
            OpenFile,
            parameter => parameter is DownloadTask task &&
                !string.IsNullOrWhiteSpace(task.OutputFilePath) &&
                File.Exists(task.OutputFilePath));

        OpenFolderCommand = new RelayCommand(
            OpenFolder,
            parameter => parameter is DownloadTask);

        ViewTaskLogCommand = new RelayCommand(parameter =>
        {
            if (parameter is DownloadTask task)
            {
                TaskLogRequested?.Invoke(this, task);
            }
        });

        AcceptClipboardCommand = new AsyncRelayCommand(
            AcceptClipboardAsync,
            () => ClipboardNoticeVisible,
            ReportError);

        DismissClipboardCommand = new RelayCommand(
            DismissClipboardNotice);

        OpenHistoryCommand = NavigationCommand(
            MainWindowRequest.History);

        OpenStatisticsCommand = NavigationCommand(
            MainWindowRequest.Statistics);

        OpenDependenciesCommand = NavigationCommand(
            MainWindowRequest.Dependencies);

        OpenSettingsCommand = NavigationCommand(
            MainWindowRequest.Settings);

        OpenLogsCommand = NavigationCommand(
            MainWindowRequest.Logs);

        foreach (DownloadTask task in Tasks)
        {
            AttachTask(task);
        }

        if (Tasks is INotifyCollectionChanged observableTasks)
        {
            observableTasks.CollectionChanged += OnTasksCollectionChanged;
        }

        services.DownloadQueue.QueueChanged += OnQueueChanged;
        services.History.Changed += OnPersistentDataChanged;
        services.Statistics.Changed += OnPersistentDataChanged;
        services.Settings.SettingsChanged += OnSettingsChanged;

        RefreshCounts();
        RefreshTaskCommandStates();
    }

    public event EventHandler<MainWindowRequest>? WindowRequested;

    public event EventHandler<DownloadTask>? TaskLogRequested;

    public ReadOnlyObservableCollection<DownloadTask> Tasks =>
        _services.DownloadQueue.Tasks;

    public IReadOnlyList<DownloadMode> DownloadModes { get; } =
        Enum.GetValues<DownloadMode>();

    public IReadOnlyList<string> Resolutions { get; } =
        new[]
        {
            "best",
            "2160",
            "1440",
            "1080",
            "720",
            "480",
            "360"
        };

    public IReadOnlyList<string> Containers { get; } =
        new[]
        {
            "mp4",
            "mkv",
            "webm"
        };

    public string UrlInput
    {
        get => _urlInput;

        set
        {
            if (SetProperty(ref _urlInput, value))
            {
                AddUrlCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public DownloadMode SelectedMode
    {
        get => _selectedMode;

        set
        {
            if (SetProperty(ref _selectedMode, value))
            {
                OnPropertyChanged(nameof(CanAddMedia));
                AddUrlCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string SelectedResolution
    {
        get => _selectedResolution;
        set => SetProperty(ref _selectedResolution, value);
    }

    public string SelectedContainer
    {
        get => _selectedContainer;
        set => SetProperty(ref _selectedContainer, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public string DependencySummary
    {
        get => _dependencySummary;
        private set => SetProperty(ref _dependencySummary, value);
    }

    public bool DependenciesReady
    {
        get => _dependenciesReady;

        private set
        {
            if (SetProperty(ref _dependenciesReady, value))
            {
                OnPropertyChanged(nameof(HasDependencyIssue));
                OnPropertyChanged(nameof(CanAddMedia));
                AddUrlCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool HasDependencyIssue => !DependenciesReady;

    public bool CanAddMedia =>
        SelectedMode == DownloadMode.DirectFile ||
        DependenciesReady;

    public bool ClipboardNoticeVisible
    {
        get => _clipboardNoticeVisible;

        private set
        {
            if (SetProperty(ref _clipboardNoticeVisible, value))
            {
                AcceptClipboardCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string PendingClipboardUrl
    {
        get => _pendingClipboardUrl;
        private set => SetProperty(ref _pendingClipboardUrl, value);
    }

    public int RunningCount
    {
        get => _runningCount;
        private set => SetProperty(ref _runningCount, value);
    }

    public int QueuedCount
    {
        get => _queuedCount;
        private set => SetProperty(ref _queuedCount, value);
    }

    public int HistoryCount
    {
        get => _historyCount;
        private set => SetProperty(ref _historyCount, value);
    }

    public long TotalDownloads
    {
        get => _totalDownloads;
        private set => SetProperty(ref _totalDownloads, value);
    }

    public long SuccessfulDownloads
    {
        get => _successfulDownloads;
        private set => SetProperty(ref _successfulDownloads, value);
    }

    public long TotalBytes
    {
        get => _totalBytes;
        private set => SetProperty(ref _totalBytes, value);
    }

    public double AverageSpeed
    {
        get => _averageSpeed;
        private set => SetProperty(ref _averageSpeed, value);
    }

    public AsyncRelayCommand AddUrlCommand { get; }

    public RelayCommand PasteCommand { get; }

    public RelayCommand PauseQueueCommand { get; }

    public RelayCommand ResumeQueueCommand { get; }

    public AsyncRelayCommand ClearCompletedCommand { get; }

    public AsyncRelayCommand PauseTaskCommand { get; }

    public AsyncRelayCommand ResumeTaskCommand { get; }

    public AsyncRelayCommand CancelTaskCommand { get; }

    public AsyncRelayCommand RetryTaskCommand { get; }

    public AsyncRelayCommand RemoveTaskCommand { get; }

    public RelayCommand OpenFileCommand { get; }

    public RelayCommand OpenFolderCommand { get; }

    public RelayCommand ViewTaskLogCommand { get; }

    public AsyncRelayCommand AcceptClipboardCommand { get; }

    public RelayCommand DismissClipboardCommand { get; }

    public RelayCommand OpenHistoryCommand { get; }

    public RelayCommand OpenStatisticsCommand { get; }

    public RelayCommand OpenDependenciesCommand { get; }

    public RelayCommand OpenSettingsCommand { get; }

    public RelayCommand OpenLogsCommand { get; }

    public async Task InitializeAsync()
    {
        await RefreshDependenciesAsync();

        RefreshCounts();

        StatusMessage = DependenciesReady
            ? "系统就绪，可以添加下载。"
            : "关键下载组件尚未就绪；普通 HTTPS 文件仍可使用内置下载器。";
    }

    public async Task RefreshDependenciesAsync()
    {
        try
        {
            IReadOnlyList<DependencyStatus> statuses =
                await _services.DependencyInstaller.CheckAllAsync();

            DependencyStatus[] required = statuses
                .Where(status => status.Descriptor.Required)
                .ToArray();

            DependenciesReady = required.All(
                status => status.Status == DependencyStatusKind.Ready);

            int ready = statuses.Count(
                status => status.Status == DependencyStatusKind.Ready);

            DependencySummary = DependenciesReady
                ? $"核心组件已验证 · {ready}/{statuses.Count} 就绪"
                : $"需要处理依赖 · {ready}/{statuses.Count} 就绪";
        }
        catch (Exception exception)
        {
            DependenciesReady = false;

            DependencySummary =
                "依赖检查失败，可打开依赖管理重试";

            _services.Logging.Error(
                "MainViewModel",
                "Dependency status refresh failed.",
                exception);
        }
    }

    public void HandleClipboardUrl(string url)
    {
        AppSettings settings = _services.Settings.Current;

        if (!settings.ClipboardMonitoringEnabled)
        {
            return;
        }

        UrlInput = url;

        if (settings.ClipboardBehavior ==
            ClipboardBehavior.AskBeforeAdding)
        {
            PendingClipboardUrl = url;
            ClipboardNoticeVisible = true;
            StatusMessage = "检测到 HTTPS 链接，等待您的确认。";
        }
        else
        {
            StatusMessage =
                "已从剪贴板填入链接；不会自动下载。";
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (Tasks is INotifyCollectionChanged observableTasks)
        {
            observableTasks.CollectionChanged -=
                OnTasksCollectionChanged;
        }

        foreach (DownloadTask task in Tasks)
        {
            DetachTask(task);
        }

        _services.DownloadQueue.QueueChanged -= OnQueueChanged;
        _services.History.Changed -= OnPersistentDataChanged;
        _services.Statistics.Changed -= OnPersistentDataChanged;
        _services.Settings.SettingsChanged -= OnSettingsChanged;
    }

    private bool CanAddUrl()
    {
        return !string.IsNullOrWhiteSpace(UrlInput) &&
               CanAddMedia;
    }

    private async Task AddUrlAsync()
    {
        string url = UrlInput.Trim();

        if (!UrlValidator.TryValidateHttps(
                url,
                out Uri? uri,
                out string error))
        {
            StatusMessage = error;
            return;
        }

        if (SelectedMode != DownloadMode.DirectFile &&
            !DependenciesReady)
        {
            StatusMessage = "请先安装并验证核心依赖。";

            WindowRequested?.Invoke(
                this,
                MainWindowRequest.Dependencies);

            return;
        }

        AppSettings settings = _services.Settings.Current;

        DownloadTask task = new()
        {
            Url = url,
            Title = uri!.Host,
            SaveFolder = settings.DownloadPath,
            DownloadMode = SelectedMode,

            EngineType = SelectedMode == DownloadMode.DirectFile
                ? settings.UseAria2
                    ? DownloadEngineType.Aria2
                    : DownloadEngineType.DirectHttp
                : DownloadEngineType.YtDlp,

            DownloadPlaylist = settings.DownloadPlaylist,
            PreferredResolution = SelectedResolution,
            PreferredContainer = SelectedContainer,
            PreferredAudioFormat = settings.PreferredAudioFormat,
            DownloadSubtitles = settings.DownloadSubtitle,
            SubtitleLanguages = settings.SubtitleLanguages,
            DownloadThumbnail = settings.DownloadThumbnail
        };

        try
        {
            await _services.DownloadQueue.EnqueueAsync(task);

            UrlInput = string.Empty;
            StatusMessage = "任务已加入安全下载队列。";
        }
        catch
        {
            task.Dispose();
            throw;
        }
    }

    private void PasteFromClipboard()
    {
        try
        {
            if (!Clipboard.ContainsText())
            {
                return;
            }

            string value = Clipboard.GetText().Trim();

            if (UrlValidator.TryValidateHttps(
                    value,
                    out _,
                    out string error))
            {
                UrlInput = value;
                StatusMessage = "已粘贴 HTTPS 链接。";
            }
            else
            {
                StatusMessage = error;
            }
        }
        catch (Exception exception)
        {
            ReportError(exception);
        }
    }

    private void PauseQueue()
    {
        _services.DownloadQueue.PauseQueue();

        StatusMessage =
            "队列已暂停；正在运行的任务不会被伪装为暂停。";
    }

    private void ResumeQueue()
    {
        _services.DownloadQueue.ResumeQueue();
        StatusMessage = "队列已继续。";
    }

    private async Task ClearCompletedAsync()
    {
        int removed =
            await _services.DownloadQueue.ClearCompletedAsync();

        StatusMessage =
            $"已从列表移除 {removed} 个已完成任务；下载文件保持不变。";
    }

    private async Task PauseTaskAsync(object? parameter)
    {
        if (parameter is not DownloadTask task)
        {
            return;
        }

        TaskOperationResult result =
            await _services.DownloadQueue.PauseAsync(task);

        StatusMessage = result.Message;
    }

    private async Task ResumeTaskAsync(object? parameter)
    {
        if (parameter is not DownloadTask task)
        {
            return;
        }

        TaskOperationResult result =
            await _services.DownloadQueue.ResumeAsync(task);

        StatusMessage = result.Message;
    }

    private async Task CancelTaskAsync(object? parameter)
    {
        if (parameter is not DownloadTask task)
        {
            return;
        }

        TaskOperationResult result =
            await _services.DownloadQueue.CancelAsync(task);

        StatusMessage = result.Message;
    }

    private async Task RetryTaskAsync(object? parameter)
    {
        if (parameter is not DownloadTask task)
        {
            return;
        }

        TaskOperationResult result =
            await _services.DownloadQueue.RetryAsync(task);

        StatusMessage = result.Message;
    }

    private async Task RemoveTaskAsync(object? parameter)
    {
        if (parameter is not DownloadTask task)
        {
            return;
        }

        bool removed =
            await _services.DownloadQueue.RemoveAsync(task);

        StatusMessage = removed
            ? "任务已从列表移除，文件未删除。"
            : "只有已完成、失败或已取消任务可以移除。";
    }

    private static void OpenFile(object? parameter)
    {
        if (parameter is not DownloadTask task ||
            string.IsNullOrWhiteSpace(task.OutputFilePath) ||
            !File.Exists(task.OutputFilePath))
        {
            return;
        }

        Process.Start(
            new ProcessStartInfo(task.OutputFilePath)
            {
                UseShellExecute = true
            });
    }

    private static void OpenFolder(object? parameter)
    {
        if (parameter is not DownloadTask task)
        {
            return;
        }

        string? directory =
            !string.IsNullOrWhiteSpace(task.OutputFilePath)
                ? Path.GetDirectoryName(task.OutputFilePath)
                : task.SaveFolder;

        if (string.IsNullOrWhiteSpace(directory) ||
            !Directory.Exists(directory))
        {
            return;
        }

        Process.Start(
            new ProcessStartInfo(directory)
            {
                UseShellExecute = true
            });
    }

    private async Task AcceptClipboardAsync()
    {
        UrlInput = PendingClipboardUrl;

        DismissClipboardNotice();

        await AddUrlAsync();
    }

    private void DismissClipboardNotice()
    {
        PendingClipboardUrl = string.Empty;
        ClipboardNoticeVisible = false;
    }

    private RelayCommand NavigationCommand(
        MainWindowRequest request)
    {
        return new RelayCommand(
            () => WindowRequested?.Invoke(this, request));
    }

    private void AttachTask(DownloadTask task)
    {
        ArgumentNullException.ThrowIfNull(task);

        task.PropertyChanged -= OnTaskPropertyChanged;
        task.PropertyChanged += OnTaskPropertyChanged;
    }

    private void DetachTask(DownloadTask task)
    {
        ArgumentNullException.ThrowIfNull(task);

        task.PropertyChanged -= OnTaskPropertyChanged;
    }

    private void OnTasksCollectionChanged(
        object? sender,
        NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
        {
            foreach (object? item in e.OldItems)
            {
                if (item is DownloadTask task)
                {
                    DetachTask(task);
                }
            }
        }

        if (e.NewItems is not null)
        {
            foreach (object? item in e.NewItems)
            {
                if (item is DownloadTask task)
                {
                    AttachTask(task);
                }
            }
        }

        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            foreach (DownloadTask task in Tasks)
            {
                AttachTask(task);
            }
        }

        RefreshTaskCommandStates();
    }

    private void OnTaskPropertyChanged(
        object? sender,
        PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DownloadTask.Status)
            or nameof(DownloadTask.CanPause)
            or nameof(DownloadTask.CanResume)
            or nameof(DownloadTask.CanCancel)
            or nameof(DownloadTask.CanRetry)
            or nameof(DownloadTask.OutputFilePath))
        {
            RefreshTaskCommandStates();
        }
    }

    private void RefreshTaskCommandStates()
    {
        void Refresh()
        {
            PauseTaskCommand.RaiseCanExecuteChanged();
            ResumeTaskCommand.RaiseCanExecuteChanged();
            CancelTaskCommand.RaiseCanExecuteChanged();
            RetryTaskCommand.RaiseCanExecuteChanged();
            RemoveTaskCommand.RaiseCanExecuteChanged();
            OpenFileCommand.RaiseCanExecuteChanged();
            OpenFolderCommand.RaiseCanExecuteChanged();
            ViewTaskLogCommand.RaiseCanExecuteChanged();
        }

        var dispatcher = Application.Current?.Dispatcher;

        if (dispatcher is null || dispatcher.CheckAccess())
        {
            Refresh();
            return;
        }

        _ = dispatcher.BeginInvoke((Action)Refresh);
    }

    private void OnQueueChanged(
        object? sender,
        EventArgs e)
    {
        PostRefresh();
        RefreshTaskCommandStates();
    }

    private void OnPersistentDataChanged(
        object? sender,
        EventArgs e)
    {
        PostRefresh();
    }

    private void OnSettingsChanged(
        object? sender,
        AppSettings settings)
    {
        _selectedMode = settings.DefaultDownloadMode;
        _selectedResolution = settings.PreferredResolution;
        _selectedContainer = settings.PreferredVideoContainer;

        PostRefresh();
    }

    private void PostRefresh()
    {
        _uiContext.Post(
            _ =>
            {
                RefreshCounts();
                RefreshTaskCommandStates();
            },
            null);
    }

    private void RefreshCounts()
    {
        RunningCount =
            _services.DownloadQueue.RunningCount;

        QueuedCount =
            _services.DownloadQueue.QueuedCount;

        HistoryCount =
            _services.History.GetSnapshot().Count;

        DownloadStatistics statistics =
            _services.Statistics.Current;

        TotalDownloads =
            statistics.TotalDownloads;

        SuccessfulDownloads =
            statistics.SuccessfulDownloads;

        TotalBytes =
            statistics.TotalDownloadedBytes;

        AverageSpeed =
            statistics.AverageDownloadSpeedBytesPerSecond;

        OnPropertyChanged(nameof(SelectedMode));
        OnPropertyChanged(nameof(SelectedResolution));
        OnPropertyChanged(nameof(SelectedContainer));
    }

    private void ReportError(Exception exception)
    {
        _services.Logging.Error(
            "MainViewModel",
            "UI command failed.",
            exception);

        StatusMessage =
            "操作失败：" + exception.Message;
    }
}

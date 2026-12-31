using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using IDM_UltraV3Pro.AppServices;
using IDM_UltraV3Pro.Downloads;
using IDM_UltraV3Pro.Infrastructure;
using IDM_UltraV3Pro.Logging;
using IDM_UltraV3Pro.Models;
using IDM_UltraV3Pro.Models.Dependencies;

namespace IDM_UltraV3Pro.ViewModels;

public sealed class MainWindowViewModel : ObservableObject, IDisposable
{
    private readonly ApplicationServices _services;
    private readonly SynchronizationContext _uiContext;

    private string _urlInput = string.Empty;
    private Func<string> _message = () => UiText.Get("Initializing");
    private Guid? _queueNoticeId;
    private Func<string> _summary = () => UiText.Get("Checking");
    private string _pendingClipboardUrl = string.Empty;

    private DownloadMode _selectedMode;
    private MediaPreset _preset;
    private bool _changingPreset;
    private string _previewError = string.Empty;
    private string? _previewErrorKey;
    private string _selectedResolution;
    private string _selectedContainer;
    private string _selectedAudioFormat;
    private string _downloadFolder;
    private AppSettings _defaults;
    private CancellationTokenSource? _preview;
    private Task<MediaInfo>? _pendingPreview;

    private bool _dependenciesReady;
    private bool _clipboardNoticeVisible;

    private bool _disposed;

    public MainWindowViewModel(ApplicationServices services)
    {
        _services = services;
        _uiContext = SynchronizationContext.Current ??
            new System.Windows.Threading.DispatcherSynchronizationContext();

        AppSettings settings = _defaults = services.Settings.Current;

        _selectedMode = settings.DefaultDownloadMode;
        _selectedResolution = settings.PreferredResolution;
        _selectedContainer = settings.PreferredVideoContainer;
        _selectedAudioFormat = settings.PreferredAudioFormat;
        _downloadFolder = settings.DownloadPath;
        TaskList = new TaskListViewModel(Tasks);

        AddUrlCommand = new AsyncRelayCommand(
            () => AddUrlAsync(false),
            CanAddUrl,
            ReportError);

        PreviewCommand = new AsyncRelayCommand(
            () => AddUrlAsync(true),
            () => CanAddUrl() && SelectedMode != DownloadMode.DirectFile,
            ReportError);
        StopPreviewCommand = new RelayCommand(() => _preview?.Cancel());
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
            () => ClipboardNoticeVisible && !IsPreviewing,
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

        CookieSettingsCommand = NavigationCommand(MainWindowRequest.CookieSettings);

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

        services.Settings.SettingsChanged += OnSettingsChanged;
        UiText.Current.PropertyChanged += OnLanguageChanged;

        RefreshTaskCommandStates();
    }

    public event EventHandler<MainWindowRequest>? WindowRequested;

    public event EventHandler<DownloadTask>? TaskLogRequested;

    internal Func<MediaSelectionViewModel, bool>? ShowMediaSelection { get; set; }

    public TaskListViewModel TaskList { get; }

    public bool IsPreviewing => _preview != null;

    public bool IsVideo => SelectedMode == DownloadMode.Video;

    public bool IsQueuePaused => _services.DownloadQueue.IsQueuePaused;

    public string DownloadFolder
    {
        get => _downloadFolder;
        set => SetProperty(ref _downloadFolder, value);
    }

    public ReadOnlyObservableCollection<DownloadTask> Tasks =>
        _services.DownloadQueue.Tasks;

    public IReadOnlyList<DownloadMode> DownloadModes { get; } =
        Enum.GetValues<DownloadMode>();

    public IReadOnlyList<MediaPreset> Presets { get; } = Enum.GetValues<MediaPreset>();

    public MediaPreset Preset
    {
        get => _preset;
        set
        {
            if (_preset == value || !Presets.Contains(value))
            {
                return;
            }

            _changingPreset = true;
            try
            {
                switch (value)
                {
                    case MediaPreset.OriginalAudio:
                    case MediaPreset.Mp3Audio:
                        SelectedMode = DownloadMode.AudioOnly;
                        SelectedAudioFormat = value == MediaPreset.OriginalAudio ? "best" : "mp3";
                        break;
                    case MediaPreset.BestQuality:
                    case MediaPreset.Mp4FullHd:
                    case MediaPreset.SaveSpace:
                    case MediaPreset.Compatibility:
                        SelectedMode = value == MediaPreset.Compatibility ? DownloadMode.BestCompatible : DownloadMode.Video;
                        SelectedContainer = value == MediaPreset.BestQuality ? "mkv" : "mp4";
                        SelectedResolution = value switch
                        {
                            MediaPreset.Mp4FullHd => "1080",
                            MediaPreset.SaveSpace => "720",
                            _ => "best"
                        };
                        break;
                }

                SetProperty(ref _preset, value);
            }
            finally
            {
                _changingPreset = false;
            }
        }
    }

    private void MediaChoiceChanged()
    {
        _preview?.Cancel();
        if (!_changingPreset)
        {
            Preset = MediaPreset.Custom;
        }
    }

    public IReadOnlyList<string> Resolutions => MediaOptions.Resolutions;
    public IReadOnlyList<string> Containers => MediaOptions.VideoContainers;
    public IReadOnlyList<string> AudioFormats => MediaOptions.AudioFormats;
    public bool IsAudio => SelectedMode == DownloadMode.AudioOnly;

    public string SelectedAudioFormat
    {
        get => _selectedAudioFormat;
        set
        {
            if (SetProperty(ref _selectedAudioFormat, value) && IsAudio)
            {
                MediaChoiceChanged();
            }
        }
    }

    public string UrlInput
    {
        get => _urlInput;

        set
        {
            if (SetProperty(ref _urlInput, value))
            {
                ClearPreviewError();
                _preview?.Cancel();
                RefreshAddCommands();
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
                ClearPreviewError();
                MediaChoiceChanged();
                OnPropertyChanged(nameof(IsVideo));
                OnPropertyChanged(nameof(IsAudio));
                OnPropertyChanged(nameof(CanAddMedia));
                RefreshAddCommands();
            }
        }
    }

    public string SelectedResolution
    {
        get => _selectedResolution;
        set
        {
            if (SetProperty(ref _selectedResolution, value) && IsVideo)
            {
                MediaChoiceChanged();
            }
        }
    }

    public string SelectedContainer
    {
        get => _selectedContainer;
        set
        {
            if (SetProperty(ref _selectedContainer, value) && IsVideo)
            {
                MediaChoiceChanged();
            }
        }
    }

    public string PreviewError => _previewErrorKey == null ? _previewError : UiText.Get(_previewErrorKey);
    public string PreviewDetail => _previewErrorKey == "CheckFailed" ? _previewError : PreviewError;
    public bool HasPreviewError => _previewError.Length != 0;

    private void ClearPreviewError()
    {
        if (HasPreviewError)
        {
            _previewErrorKey = null;
            _previewError = string.Empty;
            NotifyPreviewError();
            SetStatus(DependenciesReady ? "Ready" : "ToolsUnavailable");
        }
    }

    private void NotifyPreviewError()
    {
        OnPropertyChanged(nameof(PreviewError));
        OnPropertyChanged(nameof(PreviewDetail));
        OnPropertyChanged(nameof(HasPreviewError));
    }

    public string StatusMessage => _message();
    public string DependencySummary => _summary();

    private void OnLanguageChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(UiText.Code))
        {
            OnPropertyChanged(nameof(StatusMessage));
            OnPropertyChanged(nameof(DependencySummary));
            OnPropertyChanged(nameof(PreviewError));
            OnPropertyChanged(nameof(PreviewDetail));
        }
    }

    private void SetStatus(string key, params object[] values)
    {
        _queueNoticeId = null;
        _message = () => UiText.Format(key, values);
        OnPropertyChanged(nameof(StatusMessage));
    }

    private void SetQueueNotice(DownloadTask task, string key)
    {
        SetStatus(key);
        _queueNoticeId = task.Id;
        RefreshQueueNotice(task);
    }

    private void RefreshQueueNotice(DownloadTask task)
    {
        // Do not overwrite a newer notification (for example, a failed preview for another link).
        if (_queueNoticeId != task.Id || !(task.IsCompleted || task.IsFailed || task.IsCancelled))
        {
            return;
        }

        _queueNoticeId = null;
        string key = task.IsCompleted && task.ErrorCode.Length > 0 ? "Partial" : task.Status.ToString();
        string name = task.OutputFilePath.Length > 0 ? Path.GetFileName(task.OutputFilePath) : task.Title;
        _message = () => $"{UiText.Get(key)} · {name}";
        OnPropertyChanged(nameof(StatusMessage));
    }

    private void SetOperationStatus(DownloadTask task, TaskOperationResult result)
    {
        if (result.Succeeded && result.MessageKey is "Resuming" or "Requeued" or "CancelRequested")
        {
            SetQueueNotice(task, result.MessageKey);
        }
        else if (result.MessageKey is { } key)
        {
            SetStatus(key);
        }
        else
        {
            SetStatus("Literal", result.Message);
        }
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
                RefreshAddCommands();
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

    public AsyncRelayCommand AddUrlCommand { get; }

    public AsyncRelayCommand PreviewCommand { get; }

    public RelayCommand StopPreviewCommand { get; }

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

    public RelayCommand CookieSettingsCommand { get; }

    public RelayCommand OpenLogsCommand { get; }

    public async Task InitializeAsync()
    {
        await RefreshDependenciesAsync();

        SetStatus(DependenciesReady ? "Ready" : "ToolsUnavailable");
    }

    internal void SetDependencyStatus(bool ready, string key, params object[] values)
    {
        DependenciesReady = ready;
        _summary = () => UiText.Format(key, values);
        OnPropertyChanged(nameof(DependencySummary));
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

            bool available = required.All(
                status => status.Status == DependencyStatusKind.Ready);

            int ready = statuses.Count(
                status => status.Status == DependencyStatusKind.Ready);

            SetDependencyStatus(available, available ? "ToolsReady" : "ToolsNeeded", ready, statuses.Count);
        }
        catch (Exception exception)
        {
            SetDependencyStatus(false, "CheckFailed");

            _services.Logging.Error(
                "MainViewModel",
                "Dependency status refresh failed.",
                exception);
        }
    }

    public void HandleClipboardUrl(string url)
    {
        AppSettings settings = _services.Settings.Current;

        if (!settings.ClipboardMonitoringEnabled || IsPreviewing)
        {
            return;
        }

        UrlInput = url;

        if (settings.ClipboardBehavior ==
            ClipboardBehavior.AskBeforeAdding)
        {
            PendingClipboardUrl = url;
            ClipboardNoticeVisible = true;
            SetStatus("ClipboardFound");
        }
        else
        {
            SetStatus("ClipboardFilled");
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _preview?.Cancel();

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

        _services.Settings.SettingsChanged -= OnSettingsChanged;
        UiText.Current.PropertyChanged -= OnLanguageChanged;
    }

    internal async Task StopPreviewAsync()
    {
        _preview?.Cancel();
        if (_pendingPreview != null)
        {
            // AddUrlAsync owns error reporting. Wait for yt-dlp to release its Cookie lease before closing.
            await ((Task)_pendingPreview).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
        }
    }

    private void RefreshAddCommands()
    {
        OnPropertyChanged(nameof(IsPreviewing));
        AddUrlCommand.RaiseCanExecuteChanged();
        PreviewCommand.RaiseCanExecuteChanged();
        AcceptClipboardCommand.RaiseCanExecuteChanged();
    }

    private bool CanAddUrl()
    {
        return !string.IsNullOrWhiteSpace(UrlInput) &&
               CanAddMedia && !IsPreviewing;
    }

    private async Task AddUrlAsync(bool preview)
    {
        string url = UrlInput.Trim();

        if (!UrlValidator.TryValidateHttpsKey(
                url,
                out Uri? uri,
                out string error))
        {
            SetStatus(error);
            return;
        }

        if (SelectedMode != DownloadMode.DirectFile &&
            !DependenciesReady)
        {
            SetStatus("InstallFirst");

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
            SaveFolder = DownloadFolder,
            DownloadMode = SelectedMode,
            Preset = Preset,

            EngineType = SelectedMode == DownloadMode.DirectFile
                ? settings.UseAria2
                    ? DownloadEngineType.Aria2
                    : DownloadEngineType.DirectHttp
                : DownloadEngineType.YtDlp,

            DownloadPlaylist = !preview && settings.DownloadPlaylist,
            PreferredResolution = SelectedResolution,
            PreferredContainer = SelectedContainer,
            PreferredAudioFormat = SelectedAudioFormat,
            DownloadSubtitles = settings.DownloadSubtitle,
            SubtitleLanguages = settings.SubtitleLanguages,
            DownloadThumbnail = settings.DownloadThumbnail
        };

        try
        {
            if (preview && !await ConfirmPreviewAsync(task))
            {
                task.Dispose();
                return;
            }

            await _services.DownloadQueue.EnqueueAsync(task);

            TaskList.ClearFiltersCommand.Execute(null);
            if (UrlInput.Trim() == url)
            {
                UrlInput = string.Empty;
            }

            DismissClipboardNotice();
            SetQueueNotice(task, IsQueuePaused ? "AddedPaused" : "Added");
        }
        catch
        {
            task.Dispose();
            throw;
        }
    }

    private async Task<bool> ConfirmPreviewAsync(DownloadTask task)
    {
        using CancellationTokenSource cancellation = new();
        _preview = cancellation;
        ClearPreviewError();
        RefreshAddCommands();
        SetStatus("Inspecting");
        try
        {
            _pendingPreview = _services.DownloadQueue.PreviewMediaAsync(task, cancellation.Token);
            MediaInfo info = await _pendingPreview;
            cancellation.Token.ThrowIfCancellationRequested();
            var model = new MediaSelectionViewModel(info, task, _services.DownloadQueue);
            if (ShowMediaSelection?.Invoke(model) == true && !cancellation.IsCancellationRequested)
            {
                return true;
            }

            SetStatus("Dismissed");
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            SetStatus("Stopped");
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException
            or InvalidDataException or UnauthorizedAccessException or TimeoutException)
        {
            if (cancellation.IsCancellationRequested)
            {
                SetStatus("Stopped");
            }
            else
            {
                _previewError = SensitiveDataRedactor.Redact(exception.Message);
                _previewErrorKey = exception switch
                {
                    MediaPreflightException media => media.MessageKey,
                    FileNotFoundException => "CheckFailed",
                    _ => null
                };
                NotifyPreviewError();
                _message = () => UiText.Format("PreviewFailed", PreviewError);
                OnPropertyChanged(nameof(StatusMessage));
            }
        }
        finally
        {
            _pendingPreview = null;
            _preview = null;
            RefreshAddCommands();
        }

        return false;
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

            if (UrlValidator.TryValidateHttpsKey(
                    value,
                    out _,
                    out string error))
            {
                UrlInput = value;
                SetStatus("Pasted");
            }
            else
            {
                SetStatus(error);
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

        SetStatus("QueuePaused");
    }

    private void ResumeQueue()
    {
        _services.DownloadQueue.ResumeQueue();
        SetStatus("QueueResumed");
    }

    private async Task ClearCompletedAsync()
    {
        int removed =
            await _services.DownloadQueue.ClearCompletedAsync();

        SetStatus("Cleared", removed);
    }

    private async Task PauseTaskAsync(object? parameter)
    {
        if (parameter is not DownloadTask task)
        {
            return;
        }

        TaskOperationResult result =
            await _services.DownloadQueue.PauseAsync(task);

        SetOperationStatus(task, result);
    }

    private async Task ResumeTaskAsync(object? parameter)
    {
        if (parameter is not DownloadTask task)
        {
            return;
        }

        TaskOperationResult result =
            await _services.DownloadQueue.ResumeAsync(task);

        SetOperationStatus(task, result);
    }

    private async Task CancelTaskAsync(object? parameter)
    {
        if (parameter is not DownloadTask task)
        {
            return;
        }

        TaskOperationResult result =
            await _services.DownloadQueue.CancelAsync(task);

        SetOperationStatus(task, result);
    }

    private async Task RetryTaskAsync(object? parameter)
    {
        if (parameter is not DownloadTask task)
        {
            return;
        }

        TaskOperationResult result =
            await _services.DownloadQueue.RetryAsync(task);

        SetOperationStatus(task, result);
    }

    private async Task RemoveTaskAsync(object? parameter)
    {
        if (parameter is not DownloadTask task)
        {
            return;
        }

        bool removed =
            await _services.DownloadQueue.RemoveAsync(task);

        SetStatus(removed ? "Removed" : "NotDone");
    }

    private static void OpenFile(object? parameter)
    {
        if (parameter is DownloadTask task)
        {
            OutputLauncher.Open(task.OutputFilePath, folder: false);
        }
    }

    private static void OpenFolder(object? parameter)
    {
        if (parameter is DownloadTask task)
        {
            OutputLauncher.Open(string.IsNullOrWhiteSpace(task.OutputFilePath)
                ? task.SaveFolder : Path.GetDirectoryName(task.OutputFilePath), folder: true);
        }
    }

    private async Task AcceptClipboardAsync()
    {
        UrlInput = PendingClipboardUrl;

        DismissClipboardNotice();

        await AddUrlAsync(false);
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

        TaskList.RefreshCounts();
        RefreshTaskCommandStates();
    }

    private void OnTaskPropertyChanged(
        object? sender,
        PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DownloadTask.Status) or nameof(DownloadTask.Title)
            or nameof(DownloadTask.Uploader) or nameof(DownloadTask.OutputFilePath))
        {
            void RefreshList()
            {
                TaskList.TaskChanged(e.PropertyName);
                if (e.PropertyName == nameof(DownloadTask.Status) && sender is DownloadTask task)
                {
                    RefreshQueueNotice(task);
                }
            }

            if (TaskList.VisibleTasks.Dispatcher.CheckAccess())
            {
                RefreshList();
            }
            else
            {
                _uiContext.Post(_ => RefreshList(), null);
            }
        }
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
        _uiContext.Post(_ => OnPropertyChanged(nameof(IsQueuePaused)), null);
        RefreshTaskCommandStates();
    }

    private void OnSettingsChanged(
        object? sender,
        AppSettings settings)
    {
        _uiContext.Post(_ =>
        {
            // A language/theme change must not discard the current download choices.
            if (_defaults.DefaultDownloadMode != settings.DefaultDownloadMode)
            {
                SelectedMode = settings.DefaultDownloadMode;
            }
            if (_defaults.PreferredResolution != settings.PreferredResolution)
            {
                SelectedResolution = settings.PreferredResolution;
            }
            if (_defaults.PreferredVideoContainer != settings.PreferredVideoContainer)
            {
                SelectedContainer = settings.PreferredVideoContainer;
            }
            if (_defaults.PreferredAudioFormat != settings.PreferredAudioFormat)
            {
                SelectedAudioFormat = settings.PreferredAudioFormat;
            }
            if (_defaults.DownloadPath != settings.DownloadPath)
            {
                DownloadFolder = settings.DownloadPath;
            }
            _defaults = settings;
        }, null);
    }

    private void ReportError(Exception exception)
    {
        _services.Logging.Error(
            "MainViewModel",
            "UI command failed.",
            exception);

        SetStatus("Error", SensitiveDataRedactor.Redact(exception.Message));
    }
}

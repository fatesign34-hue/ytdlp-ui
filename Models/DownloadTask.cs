using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text;
using IDM_UltraV3Pro.Downloads;
using IDM_UltraV3Pro.Infrastructure;
using IDM_UltraV3Pro.Logging;

namespace IDM_UltraV3Pro.Models;

public sealed class DownloadTask : INotifyPropertyChanged, IDisposable
{
    private const int MaximumLogCharacters = 100_000;

    private readonly object _stateSync = new();
    private readonly object _logSync = new();
    private readonly StringBuilder _logBuilder = new();
    private readonly SynchronizationContext? _synchronizationContext;
    private CancellationTokenSource _cancellation = new();
    private string _url = string.Empty;
    private string _title = string.Empty;
    private string _uploader = string.Empty;
    private string _thumbnailUrl = string.Empty;
    private string _thumbnailPath = string.Empty;
    private TimeSpan? _duration;
    private double _progress;
    private long _downloadedBytes;
    private long? _totalBytes;
    private double _averageSpeedBytesPerSecond;
    private TimeSpan? _eta;
    private int? _currentFragment;
    private int? _totalFragments;
    private string _saveFolder = string.Empty;
    private string _stableOutputStem = string.Empty;
    private string _outputFilePath = string.Empty;
    private IReadOnlyList<string> _outputFiles = Array.Empty<string>();
    private string _errorCode = string.Empty;
    private string _errorMessage = string.Empty;
    private string _selectedFormat = string.Empty;
    private string _log = string.Empty;
    private DownloadStatus _status = DownloadStatus.Created;
    private bool _supportsPause;
    private bool _skipMetadataPreflightOnNextRun;
    private Guid _lastReportedAttempt;
    private bool _disposed;

    public DownloadTask()
    {
        _synchronizationContext = SynchronizationContext.Current;
        AttemptId = Id;
    }

    public Guid Id { get; } = Guid.NewGuid();

    // Keep first attempts compatible with existing statistics. A resume is not a retry.
    internal Guid AttemptId { get; private set; }

    internal bool TryMarkTerminalReported()
    {
        lock (_stateSync)
        {
            if (Status is not (DownloadStatus.Completed or DownloadStatus.Failed or DownloadStatus.Cancelled)
                || _lastReportedAttempt == AttemptId)
            {
                return false;
            }

            _lastReportedAttempt = AttemptId;
            return true;
        }
    }

    internal DownloadAttempt CaptureAttempt()
    {
        lock (_stateSync)
        {
            return new DownloadAttempt(this);
        }
    }

    public string Url
    {
        get => _url;
        set => SetField(ref _url, value?.Trim() ?? string.Empty);
    }

    public string Title
    {
        get => _title;
        set => SetField(ref _title, value ?? string.Empty);
    }

    public string Uploader
    {
        get => _uploader;
        private set => SetField(ref _uploader, value);
    }

    public string ThumbnailUrl
    {
        get => _thumbnailUrl;
        private set => SetField(ref _thumbnailUrl, value);
    }

    public string ThumbnailPath
    {
        get => _thumbnailPath;
        private set => SetField(ref _thumbnailPath, value);
    }

    public TimeSpan? Duration
    {
        get => _duration;
        private set => SetField(ref _duration, value);
    }

    public double Progress
    {
        get => _progress;
        private set => SetField(ref _progress, Math.Clamp(value, 0, 100));
    }

    public long DownloadedBytes
    {
        get => _downloadedBytes;
        private set => SetField(ref _downloadedBytes, Math.Max(0, value));
    }

    public long? TotalBytes
    {
        get => _totalBytes;
        private set => SetField(ref _totalBytes, value is > 0 ? value : null);
    }

    public double AverageSpeedBytesPerSecond
    {
        get => _averageSpeedBytesPerSecond;
        private set
        {
            if (SetField(ref _averageSpeedBytesPerSecond, Math.Max(0, value)))
            {
                OnPropertyChanged(nameof(Speed));
            }
        }
    }

    public TimeSpan? EstimatedTimeRemaining
    {
        get => _eta;
        private set
        {
            if (SetField(ref _eta, value))
            {
                OnPropertyChanged(nameof(ETA));
            }
        }
    }

    public int? CurrentFragment
    {
        get => _currentFragment;
        private set => SetField(ref _currentFragment, value);
    }

    public int? TotalFragments
    {
        get => _totalFragments;
        private set => SetField(ref _totalFragments, value);
    }

    public string SaveFolder
    {
        get => _saveFolder;
        set => SetField(ref _saveFolder, value ?? string.Empty);
    }

    public string StableOutputStem
    {
        get => _stableOutputStem;
        private set => SetField(ref _stableOutputStem, value ?? string.Empty);
    }

    public string OutputFilePath
    {
        get => _outputFilePath;
        private set => SetField(ref _outputFilePath, value);
    }

    public IReadOnlyList<string> OutputFiles
    {
        get => _outputFiles;
        private set => SetField(ref _outputFiles, value);
    }

    public string ErrorCode
    {
        get => _errorCode;
        private set => SetField(ref _errorCode, value);
    }

    public string ErrorMessage
    {
        get => _errorMessage;
        private set => SetField(ref _errorMessage, value);
    }

    public int RetryCount { get; private set; }

    public string SelectedFormat
    {
        get => _selectedFormat;
        set => SetField(ref _selectedFormat, value ?? string.Empty);
    }

    public DownloadMode DownloadMode { get; set; } = DownloadMode.Video;

    public DownloadEngineType EngineType { get; set; } = DownloadEngineType.YtDlp;

    public bool DownloadPlaylist { get; set; }

    public string PreferredResolution { get; set; } = "best";

    public string PreferredContainer { get; set; } = "mp4";

    public string PreferredAudioFormat { get; set; } = "mp3";

    public bool DownloadSubtitles { get; set; }

    public string SubtitleLanguages { get; set; } = string.Empty;

    public bool DownloadThumbnail { get; set; }

    // Preview choices override global defaults only for this task, including retries.
    internal bool UsePreviewOptions { get; set; }

    internal bool AutomaticSubtitles { get; set; }

    internal bool IsSingleMediaPreview { get; set; }

    internal MediaPreset Preset { get; set; }

    // The title is metadata, not the user's optional file name. Commit only when the queue starts.
    internal string? RequestedOutputStem { get; set; }

    public DateTimeOffset CreatedAt { get; } = DateTimeOffset.Now;

    public DateTimeOffset? StartedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public DownloadStatus Status
    {
        get => _status;
        private set
        {
            if (SetField(ref _status, value))
            {
                NotifyStateProperties();
            }
        }
    }

    public string Log
    {
        get => _log;
        private set => SetField(ref _log, value);
    }

    public string Speed => FormatSpeed(AverageSpeedBytesPerSecond);

    public string ETA => EstimatedTimeRemaining.HasValue ? FormatDuration(EstimatedTimeRemaining.Value) : "-";

    public bool IsRunning => Status is DownloadStatus.Resolving or DownloadStatus.Downloading or DownloadStatus.PostProcessing;

    public bool IsCompleted => Status == DownloadStatus.Completed;

    public bool IsCancelled => Status == DownloadStatus.Cancelled;

    public bool IsFailed => Status == DownloadStatus.Failed;

    public bool CanPause => _supportsPause && Status == DownloadStatus.Downloading;

    public bool CanResume => _supportsPause && Status == DownloadStatus.Paused;

    public bool CanCancel => Status is DownloadStatus.Created
        or DownloadStatus.Queued
        or DownloadStatus.Resolving
        or DownloadStatus.WaitingForDependency
        or DownloadStatus.Downloading
        or DownloadStatus.Paused
        or DownloadStatus.PostProcessing;

    public bool CanRetry => Status is DownloadStatus.Failed or DownloadStatus.Cancelled;

    internal CancellationToken CancellationToken => _cancellation.Token;

    public event PropertyChangedEventHandler? PropertyChanged;

    internal void PrepareForQueue(bool isRetry)
    {
        lock (_stateSync)
        {
            if (isRetry)
            {
                if (!CanRetry)
                {
                    throw new InvalidOperationException("Only failed or cancelled tasks can be retried.");
                }

                RetryCount++;
                AttemptId = Guid.NewGuid();
                OnPropertyChanged(nameof(RetryCount));
                _cancellation.Dispose();
                _cancellation = new CancellationTokenSource();
            }
            else if (Status is not DownloadStatus.Created and not DownloadStatus.WaitingForDependency)
            {
                throw new InvalidOperationException("Only new or dependency-waiting tasks can be queued.");
            }

            Progress = 0;
            DownloadedBytes = 0;
            TotalBytes = null;
            AverageSpeedBytesPerSecond = 0;
            EstimatedTimeRemaining = null;
            CurrentFragment = null;
            TotalFragments = null;
            OutputFilePath = string.Empty;
            OutputFiles = Array.Empty<string>();
            ErrorCode = string.Empty;
            ErrorMessage = string.Empty;
            StartedAt = null;
            CompletedAt = null;
            _supportsPause = false;
            _skipMetadataPreflightOnNextRun = false;
            TransitionTo(DownloadStatus.Queued);
        }
    }

    internal void TransitionTo(DownloadStatus next)
    {
        lock (_stateSync)
        {
            DownloadTaskStateMachine.EnsureTransition(Status, next);
            if (next is DownloadStatus.Completed or DownloadStatus.Failed or DownloadStatus.Cancelled)
            {
                EstimatedTimeRemaining = null;
            }

            if (next == DownloadStatus.Downloading && StartedAt is null)
            {
                StartedAt = DateTimeOffset.Now;
                OnPropertyChanged(nameof(StartedAt));
            }

            Status = next;
        }
    }

    internal void SetSupportsPause(bool supportsPause)
    {
        _supportsPause = supportsPause;
        OnPropertyChanged(nameof(CanPause));
        OnPropertyChanged(nameof(CanResume));
    }


    internal bool TryGetCommittedOutputStem(out string stem)
    {
        lock (_stateSync)
        {
            stem = StableOutputStem;
            return !string.IsNullOrWhiteSpace(stem);
        }
    }

    internal string CommitOutputStem(string stem)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stem);

        lock (_stateSync)
        {
            if (string.IsNullOrWhiteSpace(StableOutputStem))
            {
                StableOutputStem = stem;
            }

            return StableOutputStem;
        }
    }

    internal string GetCommittedOutputStem()
    {
        lock (_stateSync)
        {
            if (string.IsNullOrWhiteSpace(StableOutputStem))
            {
                throw new InvalidOperationException("输出文件名尚未由下载队列提交。");
            }

            return StableOutputStem;
        }
    }

    internal void MarkPaused()
    {
        lock (_stateSync)
        {
            if (Status != DownloadStatus.Downloading)
            {
                return;
            }

            AverageSpeedBytesPerSecond = 0;
            EstimatedTimeRemaining = null;
            TransitionTo(DownloadStatus.Paused);
            AppendInfo(UiText.Get("SoftPaused"));
        }
    }

    internal void PrepareForResume()
    {
        lock (_stateSync)
        {
            if (Status != DownloadStatus.Paused)
            {
                throw new InvalidOperationException("Only paused tasks can be resumed.");
            }

            if (_cancellation.IsCancellationRequested)
            {
                throw new InvalidOperationException("A cancelled task cannot be resumed without retrying.");
            }

            ErrorCode = string.Empty;
            ErrorMessage = string.Empty;
            CompletedAt = null;
            AverageSpeedBytesPerSecond = 0;
            EstimatedTimeRemaining = null;
            _skipMetadataPreflightOnNextRun = true;
            OnPropertyChanged(nameof(CompletedAt));

            TransitionTo(DownloadStatus.Queued);
            AppendInfo(UiText.Get("Resuming"));
        }
    }

    internal bool ConsumeMetadataPreflightBypass()
    {
        lock (_stateSync)
        {
            bool shouldSkip = _skipMetadataPreflightOnNextRun;
            _skipMetadataPreflightOnNextRun = false;
            return shouldSkip;
        }
    }

    internal void ApplyMetadata(MediaInfo metadata)
    {
        if (!string.IsNullOrWhiteSpace(metadata.Title))
        {
            Title = metadata.Title;
        }

        Uploader = metadata.Uploader ?? string.Empty;
        ThumbnailUrl = metadata.ThumbnailUrl ?? string.Empty;
        Duration = metadata.Duration;
    }

    internal void ApplyProgress(DownloadProgress progress)
    {
        Progress = progress.Percentage ?? Progress;
        DownloadedBytes = progress.DownloadedBytes ?? DownloadedBytes;
        TotalBytes = progress.TotalBytes ?? TotalBytes;
        AverageSpeedBytesPerSecond = progress.SpeedBytesPerSecond ?? AverageSpeedBytesPerSecond;
        EstimatedTimeRemaining = progress.EstimatedTimeRemaining;
        CurrentFragment = progress.CurrentFragment;
        TotalFragments = progress.TotalFragments;

        if (!string.IsNullOrWhiteSpace(progress.Message))
        {
            AppendInfo(progress.Message);
        }
    }

    internal void MarkCompleted(DownloadEngineResult result)
    {
        OutputFiles = result.OutputFiles.ToArray();
        OutputFilePath = result.OutputFiles.FirstOrDefault() ?? string.Empty;
        DownloadedBytes = result.DownloadedBytes > 0 ? result.DownloadedBytes : DownloadedBytes;
        TotalBytes = result.TotalBytes ?? TotalBytes;
        AverageSpeedBytesPerSecond = result.AverageSpeedBytesPerSecond > 0
            ? result.AverageSpeedBytesPerSecond
            : AverageSpeedBytesPerSecond;
        ErrorCode = result.ErrorCode ?? string.Empty;
        ErrorMessage = result.ErrorMessage is null
            ? string.Empty
            : SensitiveDataRedactor.Redact(result.ErrorMessage);
        Progress = 100;
        CompletedAt = DateTimeOffset.Now;
        OnPropertyChanged(nameof(CompletedAt));
        TransitionTo(DownloadStatus.Completed);
    }

    internal void MarkFailed(string errorCode, string errorMessage)
    {
        ErrorCode = errorCode;
        ErrorMessage = SensitiveDataRedactor.Redact(errorMessage);
        CompletedAt = DateTimeOffset.Now;
        OnPropertyChanged(nameof(CompletedAt));
        TransitionTo(DownloadStatus.Failed);
        AppendError(ErrorMessage);
    }

    internal void MarkCancelled()
    {
        CompletedAt = DateTimeOffset.Now;
        OnPropertyChanged(nameof(CompletedAt));
        TransitionTo(DownloadStatus.Cancelled);
    }

    internal void RequestCancellation()
    {
        if (!_cancellation.IsCancellationRequested)
        {
            _cancellation.Cancel();
        }
    }

    public void AppendLog(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        string sanitized = SensitiveDataRedactor.Redact(text);
        string snapshot;
        lock (_logSync)
        {
            _logBuilder.AppendLine(sanitized);
            if (_logBuilder.Length > MaximumLogCharacters)
            {
                _logBuilder.Remove(0, _logBuilder.Length - MaximumLogCharacters);
            }

            snapshot = _logBuilder.ToString();
        }

        Log = snapshot;
    }

    public void AppendError(string text) => AppendLog("[ERROR] " + text);

    public void AppendInfo(string text) => AppendLog("[INFO] " + text);

    public void AppendDebug(string text) => AppendLog("[DEBUG] " + text);

    public void ClearLog()
    {
        lock (_logSync)
        {
            _logBuilder.Clear();
        }

        Log = string.Empty;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        RequestCancellation();
        _cancellation.Dispose();
        GC.SuppressFinalize(this);
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChangedEventHandler? handler = PropertyChanged;
        if (handler is null)
        {
            return;
        }

        PropertyChangedEventArgs arguments = new(propertyName);
        if (_synchronizationContext is not null && SynchronizationContext.Current != _synchronizationContext)
        {
            _synchronizationContext.Post(_ => handler(this, arguments), null);
        }
        else
        {
            handler(this, arguments);
        }
    }

    private void NotifyStateProperties()
    {
        OnPropertyChanged(nameof(IsRunning));
        OnPropertyChanged(nameof(IsCompleted));
        OnPropertyChanged(nameof(IsCancelled));
        OnPropertyChanged(nameof(IsFailed));
        OnPropertyChanged(nameof(CanPause));
        OnPropertyChanged(nameof(CanResume));
        OnPropertyChanged(nameof(CanCancel));
        OnPropertyChanged(nameof(CanRetry));
    }

    private static string FormatSpeed(double bytesPerSecond)
    {
        if (bytesPerSecond <= 0)
        {
            return "-";
        }

        string[] units = { "B/s", "KB/s", "MB/s", "GB/s" };
        double value = bytesPerSecond;
        int unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return $"{value:0.##} {units[unit]}";
    }

    private static string FormatDuration(TimeSpan duration)
    {
        return duration.TotalHours >= 1
            ? $"{(int)duration.TotalHours}:{duration.Minutes:00}:{duration.Seconds:00}"
            : $"{duration.Minutes}:{duration.Seconds:00}";
    }
}

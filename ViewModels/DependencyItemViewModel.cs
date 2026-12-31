using IDM_UltraV3Pro.Infrastructure;
using IDM_UltraV3Pro.Models.Dependencies;

namespace IDM_UltraV3Pro.ViewModels;

public sealed class DependencyItemViewModel : ObservableObject
{
    private DependencyStatusKind _status;
    private string _currentVersion = "-";
    private double _progress;
    private string _message = string.Empty;
    private bool _busy;

    public DependencyItemViewModel(DependencyDescriptor descriptor)
    {
        Descriptor = descriptor;
    }

    public DependencyDescriptor Descriptor { get; }

    public string Id => Descriptor.Id;

    public string DisplayName => Descriptor.DisplayName;

    public string TargetVersion => Descriptor.Version;

    public bool Required => Descriptor.Required;

    public string RequirementText => Required ? UiText.Get("Required") : UiText.Get("Optional");

    public string SourceUri => Descriptor.SourceUri.ToString();

    public string LicenseText => $"{Descriptor.LicenseName} · {Descriptor.LicenseUri}";

    public DependencyStatusKind Status
    {
        get => _status;
        private set
        {
            if (SetProperty(ref _status, value))
            {
                OnPropertyChanged(nameof(StatusText));
            }
        }
    }

    public string StatusText => Status switch
    {
        DependencyStatusKind.Ready => UiText.Get("Verified"),
        DependencyStatusKind.Missing => UiText.Get("Missing"),
        DependencyStatusKind.Outdated => UiText.Get("Outdated"),
        DependencyStatusKind.Invalid => UiText.Get("Invalid"),
        DependencyStatusKind.Installing => UiText.Get("Installing"),
        DependencyStatusKind.Failed => UiText.Get("Failed"),
        _ => UiText.Get("Unchecked")
    };

    public string CurrentVersion
    {
        get => _currentVersion;
        private set => SetProperty(ref _currentVersion, value);
    }

    public double Progress
    {
        get => _progress;
        private set => SetProperty(ref _progress, Math.Clamp(value, 0, 100));
    }

    public string Message
    {
        get => _message;
        private set => SetProperty(ref _message, value);
    }

    public bool IsBusy
    {
        get => _busy;
        private set => SetProperty(ref _busy, value);
    }

    public void ApplyStatus(DependencyStatus status)
    {
        Status = status.Status;
        CurrentVersion = status.CurrentVersion?.ToString() ?? "-";
        Message = status.Status switch
        {
            DependencyStatusKind.Missing => UiText.Format("ToolFileMissing", DisplayName),
            DependencyStatusKind.Outdated when status.Validation?.ErrorCode == "VERSION_TOO_OLD"
                => UiText.Format("ToolMinimumVersion", CurrentVersion, Descriptor.MinimumVersion),
            _ => status.Message ?? status.Validation?.ErrorMessage ?? string.Empty
        };
        Progress = status.Status == DependencyStatusKind.Ready ? 100 : 0;
        IsBusy = false;
    }

    public void ApplyProgress(DependencyInstallProgress progress)
    {
        IsBusy = progress.Stage is not (DependencyInstallStage.Completed or DependencyInstallStage.Failed or DependencyInstallStage.Cancelled);
        if (progress.Stage == DependencyInstallStage.Completed)
        {
            Status = DependencyStatusKind.Ready;
            CurrentVersion = TargetVersion;
            Progress = 100;
            Message = UiText.Get("Verified");
            return;
        }

        Status = IsBusy ? DependencyStatusKind.Installing : DependencyStatusKind.Failed;
        Progress = progress.Percentage ?? (progress.Stage == DependencyInstallStage.Checking ? 0 : Progress);
        Message = progress.BytesReceived > 0 && progress.TotalBytes > 0
            ? $"{progress.Message} {progress.BytesReceived / 1048576d:0.0} / {progress.TotalBytes / 1048576d:0.0} MiB".Trim()
            : progress.Message;
    }

    public void ApplyResult(DependencyInstallResult result)
    {
        IsBusy = false;
        // Keep the verified disk status even if an attempted update failed.
        if (result.Success)
        {
            Message = UiText.Format("Signature", result.AuthenticodeStatus);
            return;
        }

        string detail = result.Cancelled ? UiText.Get("Cancelled") : result.ErrorMessage ?? UiText.Get("FailedInstall");
        Message = $"{result.ErrorCode} · {detail}";
        if (result.RolledBack)
        {
            Message += $" · {UiText.Get("ToolRestored")}";
        }
    }
}

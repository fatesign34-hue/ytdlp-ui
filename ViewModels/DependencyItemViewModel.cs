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

    public string RequirementText => Required ? "必需" : "可选";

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
        DependencyStatusKind.Ready => "已验证",
        DependencyStatusKind.Missing => "未安装",
        DependencyStatusKind.Outdated => "需要更新",
        DependencyStatusKind.Invalid => "校验失败",
        DependencyStatusKind.Installing => "安装中",
        DependencyStatusKind.Failed => "失败",
        _ => "待检查"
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
        Message = status.Message ?? status.Validation?.ErrorMessage ?? string.Empty;
        Progress = status.Status == DependencyStatusKind.Ready ? 100 : 0;
        IsBusy = false;
    }

    public void ApplyProgress(DependencyInstallProgress progress)
    {
        Status = DependencyStatusKind.Installing;
        IsBusy = true;
        Progress = progress.Percentage ?? Progress;
        Message = progress.Message;
    }

    public void ApplyResult(DependencyInstallResult result)
    {
        IsBusy = false;
        Progress = result.Success ? 100 : Progress;
        Status = result.Success
            ? DependencyStatusKind.Ready
            : result.Cancelled ? DependencyStatusKind.Unknown : DependencyStatusKind.Failed;
        CurrentVersion = result.InstalledVersion?.ToString() ?? CurrentVersion;
        Message = result.Success
            ? $"安装与版本验证通过；签名状态：{result.AuthenticodeStatus}。"
            : result.ErrorMessage ?? (result.Cancelled ? "操作已取消。" : "安装失败。");
    }
}

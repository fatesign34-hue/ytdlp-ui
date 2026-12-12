using System.Collections.ObjectModel;
using IDM_UltraV3Pro.AppServices;
using IDM_UltraV3Pro.Models.Dependencies;

namespace IDM_UltraV3Pro.ViewModels;

public sealed class DependencyWindowViewModel : ObservableObject
{
    private readonly ApplicationServices _services;
    private bool _isBusy;
    private string _summary = "正在检查组件…";

    public DependencyWindowViewModel(ApplicationServices services)
    {
        _services = services;
    }

    public ObservableCollection<DependencyItemViewModel> Items { get; } = new();

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    public string Summary
    {
        get => _summary;
        private set => SetProperty(ref _summary, value);
    }

    public async Task RefreshAsync()
    {
        IReadOnlyList<DependencyStatus> statuses = await _services.DependencyInstaller.CheckAllAsync();
        foreach (DependencyStatus status in statuses)
        {
            DependencyItemViewModel? item = Items.FirstOrDefault(existing => existing.Id == status.Descriptor.Id);
            if (item is null)
            {
                item = new DependencyItemViewModel(status.Descriptor);
                Items.Add(item);
            }

            item.ApplyStatus(status);
        }

        int ready = statuses.Count(status => status.Status == DependencyStatusKind.Ready);
        Summary = $"{ready}/{statuses.Count} 个组件已通过路径、架构和版本验证。";
    }

    public async Task InstallMissingAsync(bool includeOptional)
    {
        IsBusy = true;
        try
        {
            Progress<DependencyInstallProgress> progress = new(ApplyProgress);
            IReadOnlyList<DependencyInstallResult> results = await _services.DependencyInstaller.InstallMissingAsync(
                includeOptional,
                progress);
            ApplyResults(results);
            await RefreshAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    public Task InstallOrUpdateAsync(DependencyItemViewModel item) => RunSingleAsync(
        item,
        (progress, token) => _services.DependencyInstaller.InstallOrUpdateAsync(item.Id, progress, token));

    public Task RepairAsync(DependencyItemViewModel item) => RunSingleAsync(
        item,
        (progress, token) => _services.DependencyInstaller.RepairAsync(item.Id, progress, token));

    public Task ImportOfflineAsync(DependencyItemViewModel item, string packagePath) => RunSingleAsync(
        item,
        (progress, token) => _services.DependencyInstaller.ImportOfflineAsync(item.Id, packagePath, progress, token));

    public Task CancelAsync() => _services.DependencyInstaller.CancelAsync();

    private async Task RunSingleAsync(
        DependencyItemViewModel item,
        Func<IProgress<DependencyInstallProgress>, CancellationToken, Task<DependencyInstallResult>> operation)
    {
        IsBusy = true;
        try
        {
            Progress<DependencyInstallProgress> progress = new(ApplyProgress);
            DependencyInstallResult result = await operation(progress, CancellationToken.None);
            item.ApplyResult(result);
            await RefreshAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ApplyProgress(DependencyInstallProgress progress)
    {
        Items.FirstOrDefault(item => item.Id == progress.DependencyId)?.ApplyProgress(progress);
        Summary = progress.Message;
    }

    private void ApplyResults(IEnumerable<DependencyInstallResult> results)
    {
        foreach (DependencyInstallResult result in results)
        {
            Items.FirstOrDefault(item => item.Id == result.DependencyId)?.ApplyResult(result);
        }
    }
}

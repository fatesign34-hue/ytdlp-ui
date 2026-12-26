using System.Collections.ObjectModel;
using IDM_UltraV3Pro.AppServices;
using IDM_UltraV3Pro.Infrastructure;
using IDM_UltraV3Pro.Models.Dependencies;
using IDM_UltraV3Pro.Services.Dependencies;

namespace IDM_UltraV3Pro.ViewModels;

public sealed class DependencyWindowViewModel : ObservableObject
{
    private readonly IDependencyInstaller _installer;
    private CancellationTokenSource? _active;
    private readonly Dictionary<string, DependencyInstallResult> _failed = new();
    private bool _isBusy;
    private string _summary = UiText.Get("Checking");

    public DependencyWindowViewModel(ApplicationServices services) : this(services.DependencyInstaller)
    {
    }

    internal DependencyWindowViewModel(IDependencyInstaller installer)
    {
        _installer = installer;
    }

    public ObservableCollection<DependencyItemViewModel> Items { get; } = new();

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(CanStart));
                OnPropertyChanged(nameof(CanRetryFailed));
            }
        }
    }

    public string Summary
    {
        get => _summary;
        private set => SetProperty(ref _summary, value);
    }

    public bool CanStart => !IsBusy;

    public bool CanRetryFailed => !IsBusy && _failed.Count > 0;

    public IEnumerable<DependencyItemViewModel> FailedItems => Items.Where(item => _failed.ContainsKey(item.Id));

    public Task RetryFailedAsync()
    {
        var ids = FailedItems.Select(item => item.Id).ToArray();
        if (ids.Length == 0)
        {
            return Task.CompletedTask;
        }

        return RunAsync(async (progress, token) =>
        {
            List<DependencyInstallResult> results = new();
            foreach (string id in ids)
            {
                token.ThrowIfCancellationRequested();
                var result = await _installer.InstallOrUpdateAsync(id, progress, token);
                results.Add(result);
                if (result.Cancelled)
                {
                    break;
                }
            }

            return results;
        });
    }

    public Task RefreshAsync() => RunAsync(null);

    private async Task RefreshCoreAsync(CancellationToken token)
    {
        var statuses = await _installer.CheckAllAsync(token);
        token.ThrowIfCancellationRequested();
        foreach (DependencyStatus status in statuses)
        {
            DependencyItemViewModel? item = Items.FirstOrDefault(existing => existing.Id == status.Descriptor.Id);
            if (item is null)
            {
                item = new DependencyItemViewModel(status.Descriptor);
                Items.Add(item);
            }

            item.ApplyStatus(status);
            if (status.Status == DependencyStatusKind.Ready)
            {
                _failed.Remove(item.Id);
            }
            else if (_failed.TryGetValue(item.Id, out var previous))
            {
                item.ApplyResult(previous);
            }
        }

        int ready = statuses.Count(status => status.Status == DependencyStatusKind.Ready);
        bool needsTools = statuses.Any(status => status.Descriptor.Required && status.Status != DependencyStatusKind.Ready);
        Summary = UiText.Format(needsTools ? "ToolsNeeded" : "ToolsReady", ready, statuses.Count);
    }

    public Task InstallMissingAsync(bool includeOptional) =>
        RunAsync((progress, token) => _installer.InstallMissingAsync(includeOptional, progress, token));

    public Task InstallOrUpdateAsync(DependencyItemViewModel item) =>
        RunAsync(async (progress, token) => [await _installer.InstallOrUpdateAsync(item.Id, progress, token)]);

    public Task RepairAsync(DependencyItemViewModel item) =>
        RunAsync(async (progress, token) => [await _installer.RepairAsync(item.Id, progress, token)]);

    public Task ImportOfflineAsync(DependencyItemViewModel item, string packagePath) =>
        RunAsync(async (progress, token) => [await _installer.ImportOfflineAsync(item.Id, packagePath, progress, token)], offline: true);

    public Task CancelAsync() => _active?.CancelAsync() ?? Task.CompletedTask;

    private async Task RunAsync(
        Func<IProgress<DependencyInstallProgress>, CancellationToken, Task<IReadOnlyList<DependencyInstallResult>>>? operation,
        bool offline = false)
    {
        if (IsBusy)
        {
            return;
        }

        using var active = new CancellationTokenSource();
        _active = active;
        IsBusy = true;
        Summary = UiText.Get("Checking");
        try
        {
            if (operation is null)
            {
                await RefreshCoreAsync(active.Token);
                return;
            }

            Progress<DependencyInstallProgress> progress = new(update =>
            {
                // A queued callback from a finished operation must not replace the final result.
                if (_active == active && !active.IsCancellationRequested)
                {
                    var item = Items.FirstOrDefault(row => row.Id == update.DependencyId);
                    item?.ApplyProgress(update);
                    Summary = item?.DisplayName + " · " + UiText.Get("Installing");
                }
            });

            var results = await operation(progress, active.Token);
            _active = null;
            await RefreshCoreAsync(CancellationToken.None);
            ApplyResults(results, offline);
            var failure = results.FirstOrDefault(result => !result.Success);
            if (failure != null)
            {
                Summary += failure.Cancelled ? $" · {UiText.Get("Cancelled")}" : $" · {UiText.Get("FailedInstall")} {failure.ErrorCode}";
            }
        }
        catch (OperationCanceledException) when (active.IsCancellationRequested)
        {
            _active = null;
            if (operation != null)
            {
                await RefreshCoreAsync(CancellationToken.None);
            }

            Summary = UiText.Get("Cancelled");
        }
        catch
        {
            Summary = UiText.Get("ToolError");
            throw;
        }
        finally
        {
            _active = null;
            IsBusy = false;
        }
    }

    private void ApplyResults(IEnumerable<DependencyInstallResult> results, bool offline)
    {
        foreach (DependencyInstallResult result in results)
        {
            var item = Items.FirstOrDefault(row => row.Id == result.DependencyId);
            if (item == null)
            {
                continue;
            }

            if (result.Success || offline || item.Status == DependencyStatusKind.Ready)
            {
                _failed.Remove(item.Id);
            }
            else if (!result.Cancelled)
            {
                _failed[item.Id] = result;
            }

            item.ApplyResult(result);
        }
    }
}

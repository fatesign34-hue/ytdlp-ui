using System.Windows;
using System.Windows.Controls;
using IDM_UltraV3Pro.Infrastructure;
using IDM_UltraV3Pro.Logging;
using IDM_UltraV3Pro.Models.Dependencies;
using IDM_UltraV3Pro.ViewModels;
using Microsoft.Win32;

namespace IDM_UltraV3Pro.Views;

public partial class DependencyWindow : Window
{
    private readonly DependencyWindowViewModel _viewModel;

    public DependencyWindow()
    {
        InitializeComponent();
        _viewModel = new DependencyWindowViewModel(
            App.Services ?? throw new InvalidOperationException("Application services are unavailable."));
        DataContext = _viewModel;
        Loaded += OnLoaded;
        Closing += (_, args) =>
        {
            if (_viewModel.IsBusy)
            {
                args.Cancel = true;
            }
        };
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            await _viewModel.RefreshAsync();
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

    private async void InstallMissing_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmNetworkInstall())
        {
            return;
        }

        await RunUiOperationAsync(() => _viewModel.InstallMissingAsync(IncludeOptionalBox.IsChecked == true));
    }

    private async void RetryFailed_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.CanRetryFailed && ConfirmNetworkInstall(failedOnly: true))
        {
            await RunUiOperationAsync(_viewModel.RetryFailedAsync);
        }
    }

    private async void InstallOne_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: DependencyItemViewModel item } && ConfirmNetworkInstall(item))
        {
            await RunUiOperationAsync(() => _viewModel.InstallOrUpdateAsync(item));
        }
    }

    private async void Repair_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: DependencyItemViewModel item } && ConfirmNetworkInstall(item))
        {
            await RunUiOperationAsync(() => _viewModel.RepairAsync(item));
        }
    }

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: DependencyItemViewModel item })
        {
            return;
        }

        OpenFileDialog dialog = new()
        {
            Title = UiText.Get("Offline") + " · " + item.DisplayName,
            Filter = "EXE / ZIP (*.exe;*.zip)|*.exe;*.zip|*.*|*.*",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) == true)
        {
            await RunUiOperationAsync(() => _viewModel.ImportOfflineAsync(item, dialog.FileName));
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) =>
        await RunUiOperationAsync(_viewModel.RefreshAsync);

    private async void Cancel_Click(object sender, RoutedEventArgs e) => await _viewModel.CancelAsync();

    private void OpenLogs_Click(object sender, RoutedEventArgs e) => new LogWindow { Owner = this }.Show();

    private bool ConfirmNetworkInstall(DependencyItemViewModel? item = null, bool failedOnly = false)
    {
        IEnumerable<DependencyItemViewModel> candidates = item is not null
            ? [item]
            : failedOnly ? _viewModel.FailedItems : _viewModel.Items.Where(row => row.Status != DependencyStatusKind.Ready
                                            && (row.Required || IncludeOptionalBox.IsChecked == true));
        string detail = string.Join("\n\n", candidates.Select(row =>
            $"{row.DisplayName} · {row.TargetVersion} · {row.Descriptor.LicenseName}\n{row.Descriptor.DownloadUri.Host} · {row.SourceUri}"));
        if (detail.Length == 0)
        {
            MessageBox.Show(this, _viewModel.Summary, Title, MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }

        detail = UiText.Get("ToolCheck") + "\n\n" + detail;
        return MessageBox.Show(
                   detail + "\n\n" + UiText.Get("Continue"),
                   UiText.Get("ConfirmTools"),
                   MessageBoxButton.YesNo,
                   MessageBoxImage.Information) == MessageBoxResult.Yes;
    }

    private async Task RunUiOperationAsync(Func<Task> operation)
    {
        try
        {
            await operation();
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

    private void ShowError(Exception exception)
    {
        App.Services?.Logging.Error("DependencyWindow", "Dependency UI operation failed.", exception);
        MessageBox.Show(SensitiveDataRedactor.Redact(exception.Message), UiText.Get("ToolError"), MessageBoxButton.OK, MessageBoxImage.Error);
    }
}

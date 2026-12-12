using System.Windows;
using System.Windows.Controls;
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
            Title = $"选择 {item.DisplayName} 的官方离线包",
            Filter = "支持的包 (*.exe;*.zip)|*.exe;*.zip|所有文件 (*.*)|*.*",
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

    private bool ConfirmNetworkInstall(DependencyItemViewModel? item = null)
    {
        string detail = item is null
            ? "将从清单中固定的 HTTPS 来源下载缺失组件，并验证文件长度、SHA-256、架构和版本。"
            : $"组件：{item.DisplayName}\n版本：{item.TargetVersion}\n来源：{item.SourceUri}\n许可证：{item.LicenseText}";
        return MessageBox.Show(
                   detail + "\n\n是否继续？",
                   "确认安装下载组件",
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
        MessageBox.Show(exception.Message, "依赖操作失败", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}

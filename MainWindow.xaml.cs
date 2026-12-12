using System.Windows;
using IDM_UltraV3Pro.Core;
using IDM_UltraV3Pro.Models;
using IDM_UltraV3Pro.ViewModels;

namespace IDM_UltraV3Pro.Views;

public partial class MainWindow : Window
{
    private readonly MainWindowViewModel _viewModel;
    private readonly ClipboardMonitor _clipboardMonitor;
    private bool _dependencyPromptShown;

    public MainWindow()
    {
        InitializeComponent();
        if (App.Services is null)
        {
            throw new InvalidOperationException("Application services are not initialized.");
        }

        _viewModel = new MainWindowViewModel(App.Services);
        DataContext = _viewModel;
        _viewModel.WindowRequested += OnWindowRequested;
        _viewModel.TaskLogRequested += OnTaskLogRequested;

        _clipboardMonitor = new ClipboardMonitor(App.Services.Logging);
        ConfigureClipboard(App.Services.Settings.Current);
        _clipboardMonitor.UrlDetected += _viewModel.HandleClipboardUrl;
        _clipboardMonitor.Start(this);
        App.Services.Settings.SettingsChanged += OnSettingsChanged;

        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        await _viewModel.InitializeAsync();
        bool suppressPrompt = Environment.GetCommandLineArgs()
            .Contains("--skip-dependency-prompt", StringComparer.OrdinalIgnoreCase);
        if (_viewModel.HasDependencyIssue && !_dependencyPromptShown && !suppressPrompt)
        {
            _dependencyPromptShown = true;
            await ShowDependencyManagerAsync();
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        if (App.Services is not null)
        {
            App.Services.Settings.SettingsChanged -= OnSettingsChanged;
        }

        _clipboardMonitor.UrlDetected -= _viewModel.HandleClipboardUrl;
        _clipboardMonitor.Dispose();
        _viewModel.WindowRequested -= OnWindowRequested;
        _viewModel.TaskLogRequested -= OnTaskLogRequested;
        _viewModel.Dispose();
    }

    private async void OnWindowRequested(object? sender, MainWindowRequest request)
    {
        switch (request)
        {
            case MainWindowRequest.History:
                new DownloadHistoryWindow { Owner = this }.ShowDialog();
                break;

            case MainWindowRequest.Statistics:
                new StatisticsWindow { Owner = this }.ShowDialog();
                break;

            case MainWindowRequest.Dependencies:
                await ShowDependencyManagerAsync();
                break;

            case MainWindowRequest.Settings:
                if (new SettingsWindow { Owner = this }.ShowDialog() == true)
                {
                    await _viewModel.RefreshDependenciesAsync();
                }

                break;

            case MainWindowRequest.Logs:
                new LogWindow { Owner = this }.Show();
                break;
        }
    }

    private void OnTaskLogRequested(object? sender, DownloadTask task) =>
        new TaskLogWindow(task) { Owner = this }.Show();

    private async Task ShowDependencyManagerAsync()
    {
        new DependencyWindow { Owner = this }.ShowDialog();
        await _viewModel.RefreshDependenciesAsync();
        if (_viewModel.DependenciesReady && App.Services is not null)
        {
            foreach (DownloadTask task in App.Services.DownloadQueue.Tasks
                         .Where(task => task.Status == DownloadStatus.WaitingForDependency)
                         .ToArray())
            {
                await App.Services.DownloadQueue.RetryAsync(task);
            }
        }
    }

    private void OnSettingsChanged(object? sender, AppSettings settings) => ConfigureClipboard(settings);

    private void ConfigureClipboard(AppSettings settings) =>
        _clipboardMonitor.Configure(settings.ClipboardMonitoringEnabled, settings.ClipboardDeduplicationSeconds);
}

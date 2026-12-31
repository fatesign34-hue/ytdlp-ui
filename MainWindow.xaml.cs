using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using IDM_UltraV3Pro.Core;
using IDM_UltraV3Pro.Infrastructure;
using IDM_UltraV3Pro.Models;
using IDM_UltraV3Pro.ViewModels;
using Microsoft.Win32;

namespace IDM_UltraV3Pro.Views;

public partial class MainWindow : Window
{
    private readonly MainWindowViewModel _viewModel;
    private readonly ClipboardMonitor? _clipboardMonitor;
    private bool _dependencyPromptShown;
    private bool _waitingForPreview;

    public MainWindow()
        : this(new MainWindowViewModel(App.Services ?? throw new InvalidOperationException("Application services are not initialized.")))
    {
        _clipboardMonitor = new ClipboardMonitor(App.Services!.Logging);
        ConfigureClipboard(App.Services.Settings.Current);
        _clipboardMonitor.UrlDetected += _viewModel.HandleClipboardUrl;
        _clipboardMonitor.Start(this);
        App.Services.Settings.SettingsChanged += OnSettingsChanged;

        Loaded += OnLoaded;
    }

    internal MainWindow(MainWindowViewModel model)
    {
        InitializeComponent();
        bool isolated = App.Services?.Paths is Services.Paths.ApplicationPathService { IsIsolated: true };
        SetBinding(TitleProperty, new LocExtension(isolated ? "Acceptance" : "Downloads")
        {
            StringFormat = $"{ApplicationVersion.Name} {ApplicationVersion.Display}  ·  {{0}}"
        });
        DataContext = _viewModel = model;
        _viewModel.ShowMediaSelection = selection => new MediaSelectionWindow(selection) { Owner = this }.ShowDialog() == true;
        _viewModel.WindowRequested += OnWindowRequested;
        _viewModel.TaskLogRequested += OnTaskLogRequested;
        Closing += OnClosing;
        Closed += OnClosed;
    }

    private async void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_waitingForPreview || _viewModel.IsPreviewing)
        {
            e.Cancel = true;
            if (!_waitingForPreview)
            {
                _waitingForPreview = true;
                await _viewModel.StopPreviewAsync();
                Closing -= OnClosing;
                await Dispatcher.InvokeAsync(Close);
            }
        }
    }

    private void BrowseDownloadFolder(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog { Title = UiText.Get("ChooseFolder"), InitialDirectory = _viewModel.DownloadFolder };
        if (picker.ShowDialog(this) == true)
        {
            _viewModel.DownloadFolder = picker.FolderName;
        }
    }

    private void OpenTaskMenu(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            menu.PlacementTarget = button;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key is Key.F or Key.L)
        {
            TextBox target = e.Key == Key.F ? SearchBox : UrlBox;
            target.Focus();
            target.SelectAll();
            e.Handled = true;
        }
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

        if (_clipboardMonitor != null)
        {
            _clipboardMonitor.UrlDetected -= _viewModel.HandleClipboardUrl;
            _clipboardMonitor.Dispose();
        }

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
            case MainWindowRequest.CookieSettings:
                var settings = new SettingsWindow { Owner = this };
                if (request == MainWindowRequest.CookieSettings)
                {
                    settings.PrivacyTab.IsSelected = true;
                }

                if (settings.ShowDialog() == true)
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
        _clipboardMonitor?.Configure(settings.ClipboardMonitoringEnabled, settings.ClipboardDeduplicationSeconds);
}

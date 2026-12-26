using System.Collections.ObjectModel;
using System.Windows;
using IDM_UltraV3Pro.Downloads;
using IDM_UltraV3Pro.Infrastructure;
using IDM_UltraV3Pro.Models;
using IDM_UltraV3Pro.Services.History;

namespace IDM_UltraV3Pro.Views;

public partial class DownloadHistoryWindow : Window
{
    private readonly ObservableCollection<DownloadHistoryItem> _items = new();
    private readonly IHistoryService _history;

    public DownloadHistoryWindow()
        : this(App.Services?.History ?? throw new InvalidOperationException("History service is unavailable."))
    {
    }

    internal DownloadHistoryWindow(IHistoryService history)
    {
        InitializeComponent();
        _history = history;
        HistoryGrid.ItemsSource = _items;
        StatusFilterBox.ItemsSource = new[] { "All", "Completed", "PartialSuccess", "Failed", "Cancelled" };
        StatusFilterBox.SelectedIndex = 0;
        Loaded += (_, _) => LoadHistory();
        Closed += (_, _) => _history.Changed -= OnHistoryChanged;
        _history.Changed += OnHistoryChanged;
        SearchButton.Click += (_, _) => LoadHistory();
        RefreshButton.Click += (_, _) => LoadHistory();
        OpenFileButton.Click += OpenFile_Click;
        OpenFolderButton.Click += OpenFolder_Click;
        RedownloadButton.Click += Redownload_Click;
        CopyUrlButton.Click += CopyUrl_Click;
        DeleteButton.Click += Delete_Click;
        ClearButton.Click += Clear_Click;
    }

    private void LoadHistory()
    {
        string? status = StatusFilterBox.SelectedItem as string;
        if (status == "All")
        {
            status = null;
        }

        _items.Clear();
        foreach (DownloadHistoryItem item in _history.Search(SearchBox.Text, status))
        {
            _items.Add(item);
        }
    }

    private static string? ExistingOutput(DownloadHistoryItem item) =>
        File.Exists(item.FilePath) ? item.FilePath : item.OutputFiles.FirstOrDefault(File.Exists);

    private void OpenFile_Click(object sender, RoutedEventArgs e) =>
        OutputLauncher.Open(Selected() is { } item ? ExistingOutput(item) : null, folder: false);

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        DownloadHistoryItem? item = Selected();
        string? path = item == null ? null : ExistingOutput(item) ?? item.FilePath;
        OutputLauncher.Open(string.IsNullOrWhiteSpace(path) ? item?.SaveFolder : Path.GetDirectoryName(path), folder: true);
    }

    private async void Redownload_Click(object sender, RoutedEventArgs e)
    {
        DownloadHistoryItem? item = Selected();
        if (item is null)
        {
            MessageBox.Show(UiText.Get("SelectRecord"), UiText.Get("Again"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!UrlValidator.TryValidateHttps(item.Url, out _, out string error))
        {
            MessageBox.Show(error, UiText.Get("Again"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        AppSettings settings = App.Services!.Settings.Current;
        DownloadTask task = new()
        {
            Url = item.Url,
            Title = item.Title,
            SaveFolder = Directory.Exists(item.SaveFolder) ? item.SaveFolder : settings.DownloadPath,
            EngineType = Enum.TryParse(item.Engine, out DownloadEngineType engine) ? engine : DownloadEngineType.YtDlp,
            DownloadMode = Enum.TryParse(item.DownloadMode, out DownloadMode mode) ? mode : settings.DefaultDownloadMode,
            SelectedFormat = item.SelectedFormat,
            PreferredResolution = settings.PreferredResolution,
            PreferredContainer = settings.PreferredVideoContainer,
            PreferredAudioFormat = settings.PreferredAudioFormat
        };
        await App.Services.DownloadQueue.EnqueueAsync(task);
        MessageBox.Show(UiText.Get("Added"), UiText.Get("Again"), MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void CopyUrl_Click(object sender, RoutedEventArgs e)
    {
        if (Selected() is { } item)
        {
            Clipboard.SetText(item.Url);
        }
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (Selected() is { } item)
        {
            await _history.RemoveAsync(item.Id);
        }
    }

    private async void Clear_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(
                UiText.Get("ClearQuestion"),
                UiText.Get("ClearHistory"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning) == MessageBoxResult.Yes)
        {
            await _history.ClearAsync();
        }
    }

    private DownloadHistoryItem? Selected() => HistoryGrid.SelectedItem as DownloadHistoryItem;

    private void OnHistoryChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(LoadHistory);
}

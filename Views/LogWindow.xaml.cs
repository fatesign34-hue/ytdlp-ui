using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using IDM_UltraV3Pro.Infrastructure;
using IDM_UltraV3Pro.Logging;
using Microsoft.Win32;

namespace IDM_UltraV3Pro.Views;

public partial class LogWindow : Window
{
    private readonly ObservableCollection<LogEntry> _entries = new();

    public LogWindow()
    {
        InitializeComponent();
        LogGrid.ItemsSource = _entries;
        RefreshEntries();
        if (App.Services is not null)
        {
            App.Services.Logging.EntryWritten += OnEntryWritten;
        }

        Closed += (_, _) =>
        {
            if (App.Services is not null)
            {
                App.Services.Logging.EntryWritten -= OnEntryWritten;
            }
        };
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshEntries();

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (LogGrid.SelectedItem is LogEntry entry)
        {
            Clipboard.SetText($"{entry.Timestamp:O} [{entry.Level}] {entry.Category}: {entry.Message}");
        }
    }

    private void OpenDirectory_Click(object sender, RoutedEventArgs e)
    {
        string? directory = App.Services?.Paths.LogsDirectory;
        if (directory is not null && Directory.Exists(directory))
        {
            Process.Start(new ProcessStartInfo(directory) { UseShellExecute = true });
        }
    }

    private async void ExportDiagnostics_Click(object sender, RoutedEventArgs e)
    {
        if (App.Services is null)
        {
            return;
        }

        SaveFileDialog dialog = new()
        {
            Title = UiText.Get("ExportLog"),
            Filter = "ZIP (*.zip)|*.zip",
            FileName = $"{ApplicationVersion.Name}-Diagnostics-{DateTime.Now:yyyyMMdd-HHmmss}.zip"
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            await App.Services.Diagnostics.ExportAsync(dialog.FileName);
            MessageBox.Show(UiText.Get("Exported"), UiText.Get("Diagnostics"), MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception exception)
        {
            MessageBox.Show(exception.Message, UiText.Get("ExportFail"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnEntryWritten(object? sender, LogEntry entry) => Dispatcher.BeginInvoke(() =>
    {
        _entries.Add(entry);
        while (_entries.Count > 1000)
        {
            _entries.RemoveAt(0);
        }
    });

    private void RefreshEntries()
    {
        _entries.Clear();
        if (App.Services is null)
        {
            return;
        }

        foreach (LogEntry entry in App.Services.Logging.GetRecentEntries())
        {
            _entries.Add(entry);
        }
    }
}

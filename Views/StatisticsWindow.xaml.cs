using System.Windows;
using IDM_UltraV3Pro.Infrastructure;
using IDM_UltraV3Pro.Models;
using IDM_UltraV3Pro.Services.Statistics;

namespace IDM_UltraV3Pro.Views;

public partial class StatisticsWindow : Window
{
    private readonly IStatisticsService _statistics;

    public StatisticsWindow()
    {
        InitializeComponent();
        _statistics = App.Services?.Statistics
            ?? throw new InvalidOperationException("Statistics service is unavailable.");
        LoadStatistics();
    }

    private void LoadStatistics()
    {
        DownloadStatistics statistics = _statistics.Current;
        TotalDownloadsText.Text = statistics.TotalDownloads.ToString();
        SuccessfulDownloadsText.Text = $"{statistics.SuccessfulDownloads} / {statistics.PartialDownloads}";
        FailedDownloadsText.Text = $"{statistics.FailedDownloads} / {statistics.CancelledDownloads}";
        SuccessRateText.Text = $"{statistics.SuccessRate:0.0}%";
        TotalDownloadedSizeText.Text = FormatBytes(statistics.TotalDownloadedBytes);
        AverageSpeedText.Text = FormatBytes((long)statistics.AverageDownloadSpeedBytesPerSecond) + "/s";
        TotalDurationText.Text = FormatDuration(statistics.TotalDownloadDuration);
        LastDownloadTimeText.Text = statistics.LastDownloadAt?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") ?? "-";
        DailyGrid.ItemsSource = _statistics.GetRecentDays(7)
            .Select(item => new DailyRow(item.Key, item.Value))
            .ToArray();
    }

    private static string FormatBytes(long bytes)
    {
        double value = Math.Max(0, bytes);
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        int index = 0;
        while (value >= 1024 && index < units.Length - 1)
        {
            value /= 1024;
            index++;
        }

        return $"{value:0.##} {units[index]}";
    }

    private static string FormatDuration(TimeSpan duration) => duration.TotalHours >= 1
        ? $"{(int)duration.TotalHours}:{duration.Minutes:00}:{duration.Seconds:00}"
        : $"{duration.Minutes}:{duration.Seconds:00}";

    private void Refresh_Click(object sender, RoutedEventArgs e) => LoadStatistics();

    private async void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(UiText.Get("ResetQuestion"), UiText.Get("ResetStats"), MessageBoxButton.YesNo, MessageBoxImage.Warning)
            != MessageBoxResult.Yes)
        {
            return;
        }

        await _statistics.ResetAsync();
        LoadStatistics();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private sealed record DailyRow(
        string Date,
        long Total,
        long Successful,
        long Partial,
        long Failed,
        long Cancelled,
        long Bytes)
    {
        public DailyRow(string date, DownloadStatisticsBucket bucket)
            : this(date, bucket.Total, bucket.Successful, bucket.Partial, bucket.Failed, bucket.Cancelled, bucket.Bytes)
        {
        }
    }
}

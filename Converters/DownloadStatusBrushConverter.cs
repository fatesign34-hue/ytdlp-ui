using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using IDM_UltraV3Pro.Models;

namespace IDM_UltraV3Pro.Converters;

public sealed class DownloadStatusBrushConverter : IValueConverter
{
    private static readonly Brush Active = Freeze("#1ED4C3");
    private static readonly Brush Waiting = Freeze("#F2B84B");
    private static readonly Brush Success = Freeze("#49D17D");
    private static readonly Brush Failure = Freeze("#FF6B7A");
    private static readonly Brush Muted = Freeze("#758398");

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        DownloadStatus.Resolving or DownloadStatus.Downloading or DownloadStatus.PostProcessing => Active,
        DownloadStatus.Queued or DownloadStatus.WaitingForDependency or DownloadStatus.Paused => Waiting,
        DownloadStatus.Completed => Success,
        DownloadStatus.Failed or DownloadStatus.Cancelled => Failure,
        _ => Muted
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    private static Brush Freeze(string color)
    {
        SolidColorBrush brush = new((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }
}

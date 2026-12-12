using System.Globalization;
using System.Windows.Data;
using IDM_UltraV3Pro.Models;

namespace IDM_UltraV3Pro.Converters;

public sealed class DownloadModeConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        DownloadMode.Video => "视频",
        DownloadMode.AudioOnly => "纯音频",
        DownloadMode.BestCompatible => "最佳兼容",
        DownloadMode.DirectFile => "普通文件",
        _ => value?.ToString() ?? string.Empty
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

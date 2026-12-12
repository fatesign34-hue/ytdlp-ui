using System.Globalization;
using System.Windows.Data;
using IDM_UltraV3Pro.Models;

namespace IDM_UltraV3Pro.Converters;

public sealed class DownloadStatusConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        DownloadStatus.Created => "新建",
        DownloadStatus.Queued => "排队中",
        DownloadStatus.Resolving => "解析媒体",
        DownloadStatus.WaitingForDependency => "等待依赖",
        DownloadStatus.Downloading => "下载中",
        DownloadStatus.Paused => "已暂停",
        DownloadStatus.PostProcessing => "后处理中",
        DownloadStatus.Completed => "已完成",
        DownloadStatus.Failed => "失败",
        DownloadStatus.Cancelled => "已取消",
        _ => "未知"
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

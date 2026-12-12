using System.Globalization;
using System.Windows.Data;

namespace IDM_UltraV3Pro.Converters;

public sealed class ByteSizeConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is null)
        {
            return "-";
        }

        double bytes = value switch
        {
            long longValue => longValue,
            int intValue => intValue,
            double doubleValue => doubleValue,
            _ => 0
        };
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        int unit = 0;
        while (bytes >= 1024 && unit < units.Length - 1)
        {
            bytes /= 1024;
            unit++;
        }

        string suffix = parameter as string ?? string.Empty;
        return $"{bytes:0.##} {units[unit]}{suffix}";
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

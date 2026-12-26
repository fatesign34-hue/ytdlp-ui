using System.Globalization;
using System.Windows.Data;

namespace IDM_UltraV3Pro.Infrastructure;

/// <summary>Re-evaluate an enum or filter key when either the data or UI language changes.</summary>

public sealed class LocalValueExtension : MultiBinding, IMultiValueConverter
{
    public LocalValueExtension(string path)
    {
        Mode = BindingMode.OneWay;
        Bindings.Add(new Binding(path));
        Bindings.Add(new Binding(nameof(UiText.Code)) { Source = UiText.Current });
        Converter = this;
    }

    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
        UiText.EnumLabel(values[0]?.ToString() ?? "");

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

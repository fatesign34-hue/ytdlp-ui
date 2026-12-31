using System.Windows.Data;

namespace IDM_UltraV3Pro.Infrastructure;

/// <summary>One-way XAML binding to the selected UI catalog, including detached grid columns.</summary>
public sealed class LocExtension : Binding
{
    public LocExtension(string key, string isolatedKey)
        : this(App.Services?.Paths is Services.Paths.ApplicationPathService { IsIsolated: true } ? isolatedKey : key)
    {
    }

    public LocExtension(string key) : base($"[{key}]")
    {
        Source = UiText.Current;
        Mode = BindingMode.OneWay;
    }
}

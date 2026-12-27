using System.Windows;
using Microsoft.Win32;

namespace IDM_UltraV3Pro.Infrastructure;

internal static class ApplicationPalette
{
    internal static void Apply(Application app, string appearance)
    {
        bool light = appearance == "light" || appearance == "system" && SystemUsesLightMode();
        string name = light ? "Light.xaml" : "Dark.xaml";
        var dictionaries = app.Resources.MergedDictionaries;
        if (dictionaries[0].Source.OriginalString.EndsWith(name, StringComparison.Ordinal))
        {
            return;
        }

        dictionaries[0] = new ResourceDictionary
        {
            Source = new Uri($"/{ApplicationVersion.Name};component/Resources/{name}", UriKind.Relative)
        };
    }

    private static bool SystemUsesLightMode()
    {
        try
        {
            const string key = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
            return Registry.GetValue(key, "AppsUseLightTheme", 1) is not 0;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            System.Diagnostics.Debug.WriteLine($"System appearance unavailable: {ex.GetType().Name}");
            return false;
        }
    }
}

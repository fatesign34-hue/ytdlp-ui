using System.Reflection;

namespace IDM_UltraV3Pro.Infrastructure;

internal static class ApplicationVersion
{
    public static string Name { get; } = typeof(ApplicationVersion).Assembly.GetName().Name!;

    public static string Product { get; } = GetProductVersion();

    public static string Display { get; } = typeof(ApplicationVersion).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? Product;

    private static string GetProductVersion()
    {
        Version? version = typeof(ApplicationVersion).Assembly.GetName().Version;
        if (version is null)
        {
            return "0.0.0";
        }

        return FormattableString.Invariant(
            $"{version.Major}.{version.Minor}.{Math.Max(0, version.Build)}");
    }
}

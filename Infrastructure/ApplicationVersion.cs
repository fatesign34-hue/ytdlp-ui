namespace IDM_UltraV3Pro.Infrastructure;

internal static class ApplicationVersion
{
    public static string Product { get; } = GetProductVersion();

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

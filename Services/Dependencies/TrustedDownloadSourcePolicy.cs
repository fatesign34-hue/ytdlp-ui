namespace IDM_UltraV3Pro.Services.Dependencies;

public sealed class TrustedDownloadSourcePolicy
{
    private static readonly (string Host, string PathPrefix)[] InitialSources =
    {
        ("github.com", "/yt-dlp/yt-dlp/releases/download/"),
        ("github.com", "/denoland/deno/releases/download/"),
        ("github.com", "/aria2/aria2/releases/download/"),
        ("www.gyan.dev", "/ffmpeg/builds/packages/")
    };

    private static readonly HashSet<string> RedirectHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "release-assets.githubusercontent.com",
        "objects.githubusercontent.com",
        "github.com",
        "www.gyan.dev"
    };

    public bool IsAllowedInitialUri(Uri uri)
    {
        return IsHttps(uri)
               && InitialSources.Any(source =>
                   string.Equals(uri.IdnHost, source.Host, StringComparison.OrdinalIgnoreCase)
                   && uri.AbsolutePath.StartsWith(source.PathPrefix, StringComparison.Ordinal));
    }

    public bool IsAllowedRedirectUri(Uri uri)
    {
        return IsHttps(uri) && RedirectHosts.Contains(uri.IdnHost);
    }

    private static bool IsHttps(Uri uri)
    {
        return uri.IsAbsoluteUri
               && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
               && string.IsNullOrEmpty(uri.UserInfo);
    }
}

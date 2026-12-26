using System.Net;
using System.Net.Http;

namespace IDM_UltraV3Pro.Downloads;

/// <summary>Bridge an existing local Windows proxy to yt-dlp only for YouTube invocations.</summary>
internal sealed class YouTubeNetworkPolicy(Func<IWebProxy> getProxy, Func<string, string?> environment)
{
    internal static YouTubeNetworkPolicy SystemDefault { get; } =
        new(() => HttpClient.DefaultProxy, Environment.GetEnvironmentVariable);

    internal static bool AppliesTo(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
        uri.IdnHost is "youtube.com" or "www.youtube.com" or "music.youtube.com" or "m.youtube.com"
            or "youtu.be" or "www.youtu.be" or "youtube-nocookie.com" or "www.youtube-nocookie.com";

    internal string? Resolve(Uri uri)
    {
        // yt-dlp inherits explicit proxy variables. Do not override them with an argument.
        if (!AppliesTo(uri) || !string.IsNullOrEmpty(environment("HTTPS_PROXY"))
            || !string.IsNullOrEmpty(environment("ALL_PROXY")) || !string.IsNullOrEmpty(environment("HTTP_PROXY"))
            || IsExcluded(uri.IdnHost, environment("NO_PROXY")))
        {
            return null;
        }

        IWebProxy system = getProxy();
        if (system.IsBypassed(uri))
        {
            return null;
        }

        Uri? proxy = system.GetProxy(uri);
        if (proxy is not { IsAbsoluteUri: true, Scheme: "http", IsLoopback: true, Port: > 0 }
            || proxy.UserInfo.Length != 0 || proxy.PathAndQuery != "/" || proxy.Fragment.Length != 0
            || (proxy.HostNameType == UriHostNameType.Dns && proxy.IdnHost != "localhost"))
        {
            return null;
        }

        return proxy.GetLeftPart(UriPartial.Authority);
    }

    private static bool IsExcluded(string host, string? exclusions)
    {
        if (string.IsNullOrWhiteSpace(exclusions))
        {
            return false;
        }

        foreach (string rule in exclusions.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            string domain = rule.EndsWith(":443", StringComparison.Ordinal) ? rule[..^4] : rule;
            domain = domain.TrimStart('*', '.');
            if (domain.Length == 0 || host.Equals(domain, StringComparison.OrdinalIgnoreCase)
                || host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}

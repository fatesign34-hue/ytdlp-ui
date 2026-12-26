using IDM_UltraV3Pro.Infrastructure;

namespace IDM_UltraV3Pro.Downloads;

/// <summary>The extractor already reported a definitive failure. A separate download cannot fix it.</summary>
internal sealed class MediaPreflightException(string code, string message) : InvalidOperationException(message)
{
    internal string Code { get; } = code;
}

internal static class YouTubeFailure
{
    // An unavailable default format need not rule out a user-selected stream.
    internal static bool StopsDownload(string code) => code is
        "http_403" or "http_429" or "access_restricted" or "region_restricted" or "age_restricted"
        or "verification_required" or "authentication_required" or "cookie_error" or "video_unavailable"
        or "network_dns" or "network_tls" or "network_proxy" or "network_reset" or "network_timeout" or "timeout";

    internal static (string Code, string Message) Classify(ProcessResult result)
    {
        if (result.TimedOut)
        {
            return ("timeout", UiText.Get("YtProcessTimeout"));
        }

        // Warnings from earlier attempts (including cookie hints) must not override the final error.
        string[] lines = result.StandardError.Split(['\r', '\n'],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string error = (lines.LastOrDefault(line => line.StartsWith("ERROR:", StringComparison.OrdinalIgnoreCase))
            ?? lines.LastOrDefault() ?? "").ToLowerInvariant();
        bool Has(params string[] terms) => terms.Any(term => error.Contains(term, StringComparison.Ordinal));

        // Return fixed localized messages, never private request URLs, proxy details or cookie paths.
        return error switch
        {
            // Proxy connections can themselves fail during DNS lookup or TLS negotiation.
            _ when Has("proxyerror", "connect to proxy", "proxy authentication", "http error 407", "http 407",
                "tunnel connection failed", "could not resolve proxy", "curl: (5)") =>
                ("network_proxy", UiText.Get("YtProxy")),
            _ when Has("certificate_verify_failed", "certificate verify failed", "sslcertverificationerror",
                "certificate has expired", "self-signed certificate", "curl: (60)") =>
                ("network_tls", UiText.Get("YtTls")),
            _ when Has("sslerror", "tls error", "[ssl:", "ssl handshake", "tls handshake", "ssl_connect",
                "ssl: ", "schannel:", "curl: (35)", "ssl/tls", "tlsv1 alert") =>
                ("network_tls", UiText.Get("YtHandshake")),
            _ when Has("getaddrinfo failed", "nameresolutionerror", "failed to resolve", "name resolution",
                "winerror 11001", "could not resolve host", "curl: (6)") =>
                ("network_dns", UiText.Get("YtDns")),
            _ when Has("timed out", "timeouterror", "winerror 10060", "curl: (28)") =>
                ("network_timeout", UiText.Get("YtTimeout")),
            _ when Has("winerror 10054", "errno 10054", "connection reset", "connection aborted", "connection refused", "remotedisconnected") =>
                ("network_reset", UiText.Get("YtReset")),
            _ when Has("http error 429", "http 429", "too many requests") => ("http_429", UiText.Get("YtRate")),
            _ when Has("http error 403", "http 403", "403 forbidden") =>
                ("http_403", UiText.Get(Has("unable to download video data", "unable to download audio data")
                    ? "YtMediaForbidden" : "YtForbidden")),
            _ when Has("private video", "members-only", "members only", "join this channel", "paid content") =>
                ("access_restricted", UiText.Get("YtAccess")),
            _ when Has("not available in your country", "not available in your region", "geo-restricted", "georestricted") =>
                ("region_restricted", UiText.Get("YtRegion")),
            _ when Has("confirm your age", "age-restricted", "age restricted") => ("age_restricted", UiText.Get("YtAge")),
            _ when Has("not a bot", "not a robot", "verify you are human") => ("verification_required", UiText.Get("YtVerify")),
            _ when Has("requested format", "format is not available") => ("format_unavailable", UiText.Get("YtFormat")),
            _ when Has("cookies are no longer valid", "cookies have expired") => ("cookie_error", UiText.Get("YtCookies")),
            _ when Has("sign in", "login required", "log in", "cookies required", "login to") =>
                ("authentication_required", UiText.Get("YtLogin")),
            _ when Has("video unavailable", "video is unavailable", "video has been removed", "video has been deleted") =>
                ("video_unavailable", UiText.Get("YtUnavailable")),
            _ when Has("cookie database", "cookie file", "cookies file", "decrypt cookie", "decrypting cookie",
                "could not copy cookies", "failed to decrypt with dpapi") =>
                ("cookie_error", UiText.Get("YtCookies")),
            _ => ("yt_dlp_failed", UiText.Get("YtOther"))
        };
    }
}

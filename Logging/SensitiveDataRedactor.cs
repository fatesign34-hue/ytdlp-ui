using System.Text.RegularExpressions;

namespace IDM_UltraV3Pro.Logging;

public static partial class SensitiveDataRedactor
{
    public static string Redact(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        string redacted = CookieArgumentRegex().Replace(value, "$1<redacted>");
        redacted = AuthorizationRegex().Replace(redacted, "$1<redacted>");
        redacted = SensitiveAssignmentRegex().Replace(redacted, "$1=<redacted>");

        return UrlRegex().Replace(redacted, static match =>
        {
            if (!Uri.TryCreate(match.Value, UriKind.Absolute, out Uri? uri))
            {
                return "<redacted-url>";
            }

            UriBuilder builder = new(uri)
            {
                UserName = string.Empty,
                Password = string.Empty,
                Query = string.IsNullOrEmpty(uri.Query) ? string.Empty : "redacted",
                Fragment = string.Empty
            };

            return builder.Uri.GetComponents(UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.SafeUnescaped)
                   + (string.IsNullOrEmpty(uri.Query) ? string.Empty : "?<redacted>");
        });
    }

    [GeneratedRegex("""(?i)(--cookies(?:-from-browser)?(?:\s+|=))(?:(?:"[^"]*")|(?:'[^']*')|\S+)""")]
    private static partial Regex CookieArgumentRegex();

    [GeneratedRegex(@"(?i)(authorization\s*:\s*(?:bearer|basic)\s+)\S+")]
    private static partial Regex AuthorizationRegex();

    [GeneratedRegex(@"(?i)\b(token|access_token|auth|authorization|cookie|session|signature|sig|key|password|passwd|secret)\s*=\s*([^&\s;]+)")]
    private static partial Regex SensitiveAssignmentRegex();

    [GeneratedRegex("""https?://[^\s\]\[<>{}"']+""", RegexOptions.IgnoreCase)]
    private static partial Regex UrlRegex();
}

namespace IDM_UltraV3Pro.Downloads;

public static class UrlValidator
{
    public static bool TryValidateHttps(string? input, out Uri? uri, out string error)
    {
        bool valid = TryValidateHttpsKey(input, out uri, out string key);
        error = valid ? string.Empty : Infrastructure.UiText.Get(key);
        return valid;
    }

    internal static bool TryValidateHttpsKey(string? input, out Uri? uri, out string error)
    {
        uri = null;
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(input)
            || !Uri.TryCreate(input.Trim(), UriKind.Absolute, out Uri? parsed))
        {
            error = "InvalidUrl";
            return false;
        }

        if (!string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            error = "HttpsOnly";
            return false;
        }

        if (string.IsNullOrWhiteSpace(parsed.Host) || parsed.IsFile)
        {
            error = "InvalidUrl";
            return false;
        }

        uri = parsed;
        return true;
    }
}

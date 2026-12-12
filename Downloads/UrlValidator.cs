namespace IDM_UltraV3Pro.Downloads;

public static class UrlValidator
{
    public static bool TryValidateHttps(string? input, out Uri? uri, out string error)
    {
        uri = null;
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(input)
            || !Uri.TryCreate(input.Trim(), UriKind.Absolute, out Uri? parsed))
        {
            error = "请输入完整、有效的链接。";
            return false;
        }

        if (!string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            error = "仅允许 HTTPS 链接。";
            return false;
        }

        if (string.IsNullOrWhiteSpace(parsed.Host) || parsed.IsFile)
        {
            error = "链接必须包含有效的网络主机。";
            return false;
        }

        uri = parsed;
        return true;
    }
}

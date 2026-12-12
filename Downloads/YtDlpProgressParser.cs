using System.Globalization;

namespace IDM_UltraV3Pro.Downloads;

public static class YtDlpProgressParser
{
    public const string DownloadPrefix = "__IDM_PROGRESS__";
    public const string PostProcessPrefix = "__IDM_POST__";
    public const string OutputFilePrefix = "__IDM_FILE__";

    public static bool TryParse(
        string line,
        out DownloadProgress progress)
    {
        progress = new DownloadProgress();

        if (string.IsNullOrWhiteSpace(line))
        {
            return false;
        }

        if (line.StartsWith(
                PostProcessPrefix,
                StringComparison.Ordinal))
        {
            string message =
                line[PostProcessPrefix.Length..].Trim();

            progress = new DownloadProgress(
                Message: message,
                IsPostProcessing: true);

            return true;
        }

        if (!line.StartsWith(
                DownloadPrefix,
                StringComparison.Ordinal))
        {
            return false;
        }

        string payload =
            line[DownloadPrefix.Length..];

        string[] fields =
            payload.Split('|');

        long? downloaded =
            ParseLong(fields.ElementAtOrDefault(0));

        long? total =
            ParseLong(fields.ElementAtOrDefault(1));

        double? speed =
            ParseDouble(fields.ElementAtOrDefault(2));

        double? etaSeconds =
            ParseDouble(fields.ElementAtOrDefault(3));

        int? fragment =
            ParseInt(fields.ElementAtOrDefault(4));

        int? fragmentCount =
            ParseInt(fields.ElementAtOrDefault(5));

        /*
         * 某些 HLS、DASH 或服务器响应不提供 total_bytes，
         * 但会提供 downloaded_bytes、speed 和 eta。
         *
         * 此时使用：
         *
         * estimated total =
         * downloaded + speed × remaining seconds
         *
         * 生成一个仅供 UI 显示的估算总大小。
         */
        if (!total.HasValue &&
            downloaded.HasValue &&
            speed is > 0 &&
            etaSeconds is >= 0)
        {
            double estimatedTotal =
                downloaded.Value +
                speed.Value * etaSeconds.Value;

            if (double.IsFinite(estimatedTotal) &&
                estimatedTotal > downloaded.Value &&
                estimatedTotal <= long.MaxValue)
            {
                total =
                    (long)Math.Ceiling(estimatedTotal);
            }
        }

        double? percentage = null;

        if (downloaded.HasValue &&
            total is > 0)
        {
            percentage =
                downloaded.Value * 100d /
                total.Value;
        }
        else if (fragment is > 0 &&
                 fragmentCount is > 0)
        {
            percentage =
                fragment.Value * 100d /
                fragmentCount.Value;
        }

        if (percentage.HasValue)
        {
            percentage =
                Math.Clamp(
                    percentage.Value,
                    0d,
                    100d);
        }

        TimeSpan? estimatedTimeRemaining = null;

        if (etaSeconds is >= 0 &&
            double.IsFinite(etaSeconds.Value))
        {
            double safeSeconds =
                Math.Min(
                    etaSeconds.Value,
                    TimeSpan.MaxValue.TotalSeconds);

            estimatedTimeRemaining =
                TimeSpan.FromSeconds(safeSeconds);
        }

        progress = new DownloadProgress(
            Percentage: percentage,
            DownloadedBytes: downloaded,
            TotalBytes: total,
            SpeedBytesPerSecond: speed,
            EstimatedTimeRemaining:
                estimatedTimeRemaining,
            CurrentFragment: fragment,
            TotalFragments: fragmentCount);

        return true;
    }

    private static long? ParseLong(
        string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string normalized = value.Trim();

        if (IsUnavailableValue(normalized))
        {
            return null;
        }

        return long.TryParse(
                   normalized,
                   NumberStyles.Integer,
                   CultureInfo.InvariantCulture,
                   out long parsed) &&
               parsed >= 0
            ? parsed
            : null;
    }

    private static int? ParseInt(
        string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string normalized = value.Trim();

        if (IsUnavailableValue(normalized))
        {
            return null;
        }

        return int.TryParse(
                   normalized,
                   NumberStyles.Integer,
                   CultureInfo.InvariantCulture,
                   out int parsed) &&
               parsed >= 0
            ? parsed
            : null;
    }

    private static double? ParseDouble(
        string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string normalized = value.Trim();

        if (IsUnavailableValue(normalized))
        {
            return null;
        }

        return double.TryParse(
                   normalized,
                   NumberStyles.Float,
                   CultureInfo.InvariantCulture,
                   out double parsed) &&
               double.IsFinite(parsed) &&
               parsed >= 0
            ? parsed
            : null;
    }

    private static bool IsUnavailableValue(
        string value)
    {
        return value.Equals(
                   "NA",
                   StringComparison.OrdinalIgnoreCase) ||
               value.Equals(
                   "N/A",
                   StringComparison.OrdinalIgnoreCase) ||
               value.Equals(
                   "none",
                   StringComparison.OrdinalIgnoreCase) ||
               value.Equals(
                   "null",
                   StringComparison.OrdinalIgnoreCase) ||
               value.Equals(
                   "unknown",
                   StringComparison.OrdinalIgnoreCase) ||
               value == "-";
    }
}

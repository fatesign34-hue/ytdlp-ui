using System.Globalization;
using System.Text.RegularExpressions;

namespace IDM_UltraV3Pro.Downloads;

public static partial class Aria2ProgressParser
{
    public static bool TryParse(string line, out DownloadProgress progress)
    {
        progress = new DownloadProgress();
        Match match = ProgressRegex().Match(line);
        if (!match.Success)
        {
            return false;
        }

        long? downloaded = ParseSize(match.Groups["downloaded"].Value);
        long? total = ParseSize(match.Groups["total"].Value);
        double? speed = ParseSize(match.Groups["speed"].Value);
        double? percentage = double.TryParse(
            match.Groups["percent"].Value,
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out double percent)
            ? percent
            : null;

        progress = new DownloadProgress(percentage, downloaded, total, speed);
        return true;
    }

    private static long? ParseSize(string value)
    {
        Match match = SizeRegex().Match(value);
        if (!match.Success || !double.TryParse(
                match.Groups["value"].Value,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out double number))
        {
            return null;
        }

        double multiplier = match.Groups["unit"].Value.ToUpperInvariant() switch
        {
            "K" => 1024d,
            "M" => 1024d * 1024,
            "G" => 1024d * 1024 * 1024,
            _ => 1d
        };
        double bytes = number * multiplier;
        return bytes is >= 0 and <= long.MaxValue ? (long)bytes : null;
    }

    [GeneratedRegex(@"\[#\w+\s+(?<downloaded>[\d.]+(?:KiB|MiB|GiB|B))/(?<total>[\d.]+(?:KiB|MiB|GiB|B))\((?<percent>[\d.]+)%\).*?DL:(?<speed>[\d.]+(?:KiB|MiB|GiB|B))", RegexOptions.IgnoreCase)]
    private static partial Regex ProgressRegex();

    [GeneratedRegex(@"^(?<value>[\d.]+)(?<unit>[KMG]?)(?:i?B)$", RegexOptions.IgnoreCase)]
    private static partial Regex SizeRegex();
}

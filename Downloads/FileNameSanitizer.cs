using System.Text;

namespace IDM_UltraV3Pro.Downloads;

public static class FileNameSanitizer
{
    private static readonly HashSet<string> ReservedNames = new(
        new[]
        {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        },
        StringComparer.OrdinalIgnoreCase);

    public static string Sanitize(string? fileName, string fallback = "download", int maximumLength = 180)
    {
        string value = Path.GetFileName(fileName ?? string.Empty).Normalize(NormalizationForm.FormC);
        char[] invalid = Path.GetInvalidFileNameChars();
        StringBuilder builder = new(value.Length);
        foreach (char character in value)
        {
            builder.Append(invalid.Contains(character) || char.IsControl(character) ? '_' : character);
        }

        value = builder.ToString().Trim().TrimEnd('.', ' ');
        if (string.IsNullOrWhiteSpace(value))
        {
            value = fallback;
        }

        string extension = Path.GetExtension(value);
        // Windows treats even e.g. CON.demo.mp4 as a device name.
        if (ReservedNames.Contains(value.Split('.', 2)[0].TrimEnd()))
        {
            value = "_" + value;
        }

        if (value.Length > maximumLength)
        {
            int extensionLength = Math.Min(extension.Length, 16);
            string safeExtension = extensionLength > 0 ? extension[^extensionLength..] : string.Empty;
            if (safeExtension.Length > 0 && char.IsLowSurrogate(safeExtension[0]))
            {
                safeExtension = safeExtension[1..];
            }

            value = Truncate(value, Math.Max(1, maximumLength - safeExtension.Length)) + safeExtension;
        }

        return value;
    }

    internal static string Truncate(string value, int length)
    {
        int end = Math.Min(length, value.Length);
        if (end > 0 && char.IsHighSurrogate(value[end - 1]))
        {
            end--;
        }

        return value[..end].TrimEnd('.', ' ');
    }

    public static string GetNonConflictingPath(string directory, string fileName)
    {
        static bool Available(string path) =>
            !Path.Exists(path) && !Path.Exists(path + ".part") && !Path.Exists(path + ".aria2");

        string safeName = Sanitize(fileName);
        string candidate = Path.Combine(directory, safeName);
        if (Available(candidate))
        {
            return candidate;
        }

        string stem = Path.GetFileNameWithoutExtension(safeName);
        string extension = Path.GetExtension(safeName);
        for (int index = 1; index <= 9999; index++)
        {
            candidate = Path.Combine(directory, $"{stem} ({index}){extension}");
            if (Available(candidate))
            {
                return candidate;
            }
        }

        return Path.Combine(directory, $"{stem}-{Guid.NewGuid():N}{extension}");
    }
}

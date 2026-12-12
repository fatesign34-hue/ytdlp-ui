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

        string stem = Path.GetFileNameWithoutExtension(value);
        string extension = Path.GetExtension(value);
        if (ReservedNames.Contains(stem))
        {
            value = "_" + value;
        }

        if (value.Length > maximumLength)
        {
            int extensionLength = Math.Min(extension.Length, 16);
            string safeExtension = extensionLength > 0 ? extension[^extensionLength..] : string.Empty;
            value = value[..Math.Max(1, maximumLength - safeExtension.Length)].TrimEnd('.', ' ') + safeExtension;
        }

        return value;
    }

    public static string GetNonConflictingPath(string directory, string fileName)
    {
        string safeName = Sanitize(fileName);
        string candidate = Path.Combine(directory, safeName);
        if (!File.Exists(candidate) && !Directory.Exists(candidate))
        {
            return candidate;
        }

        string stem = Path.GetFileNameWithoutExtension(safeName);
        string extension = Path.GetExtension(safeName);
        for (int index = 1; index <= 9999; index++)
        {
            candidate = Path.Combine(directory, $"{stem} ({index}){extension}");
            if (!File.Exists(candidate) && !Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        return Path.Combine(directory, $"{stem}-{Guid.NewGuid():N}{extension}");
    }
}

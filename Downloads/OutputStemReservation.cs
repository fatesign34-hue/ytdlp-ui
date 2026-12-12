using IDM_UltraV3Pro.Models;

namespace IDM_UltraV3Pro.Downloads;

internal sealed class OutputStemReservation
{
    private const int MaximumStemLength = 96;
    private const int MaximumCollisionIndex = 9999;

    private readonly object _syncRoot = new();
    private readonly Dictionary<string, Dictionary<string, Guid>> _reservedByDirectory =
        new(StringComparer.OrdinalIgnoreCase);

    public string Commit(DownloadTask task)
    {
        ArgumentNullException.ThrowIfNull(task);

        if (task.TryGetCommittedOutputStem(out string committed))
        {
            return committed;
        }

        string directory = NormalizeDirectory(task.SaveFolder);
        string requestedStem = FileNameSanitizer.Sanitize(
            task.Title,
            fallback: "download",
            maximumLength: MaximumStemLength);

        lock (_syncRoot)
        {
            if (task.TryGetCommittedOutputStem(out committed))
            {
                return committed;
            }

            if (!_reservedByDirectory.TryGetValue(directory, out Dictionary<string, Guid>? reservations))
            {
                reservations = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
                _reservedByDirectory.Add(directory, reservations);
            }

            for (int index = 1; index <= MaximumCollisionIndex; index++)
            {
                string candidate = AddCollisionSuffix(requestedStem, index);
                if (reservations.ContainsKey(candidate) || HasExistingOutput(directory, candidate))
                {
                    continue;
                }

                reservations.Add(candidate, task.Id);
                return task.CommitOutputStem(candidate);
            }
        }

        throw new IOException("无法为下载任务保留不冲突的输出文件名。");
    }

    private static string NormalizeDirectory(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        return Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    private static string AddCollisionSuffix(string stem, int index)
    {
        if (index == 1)
        {
            return stem;
        }

        string suffix = $" ({index})";
        int maximumBaseLength = MaximumStemLength - suffix.Length;
        string shortened = stem.Length <= maximumBaseLength
            ? stem
            : stem[..maximumBaseLength].TrimEnd('.', ' ');
        return shortened + suffix;
    }

    private static bool HasExistingOutput(string directory, string stem)
    {
        if (!Directory.Exists(directory))
        {
            return false;
        }

        foreach (string path in Directory.EnumerateFileSystemEntries(directory))
        {
            string name = Path.GetFileName(path);
            if (name.Equals(stem, StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith(stem + ".", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}

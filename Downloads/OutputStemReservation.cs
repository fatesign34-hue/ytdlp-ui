using IDM_UltraV3Pro.Models;

namespace IDM_UltraV3Pro.Downloads;

internal sealed class OutputStemReservation
{
    private const int MaximumStemLength = 96;
    private const int MaximumCollisionIndex = 9999;

    private readonly object _syncRoot = new();
    private readonly Dictionary<string, Dictionary<string, Guid>> _reservedByDirectory =
        new(StringComparer.OrdinalIgnoreCase);

    public string Preview(string folder, string title, CancellationToken cancellationToken)
    {
        string directory = NormalizeDirectory(folder);
        string stem = SanitizeStem(title);
        HashSet<string> taken;
        lock (_syncRoot)
        {
            taken = _reservedByDirectory.TryGetValue(directory, out var reservations)
                ? new(reservations.Keys, StringComparer.OrdinalIgnoreCase)
                : new(StringComparer.OrdinalIgnoreCase);
        }

        return FindAvailable(directory, stem, taken.Contains, cancellationToken);
    }

    public string Commit(DownloadTask task)
    {
        ArgumentNullException.ThrowIfNull(task);

        if (task.TryGetCommittedOutputStem(out string committed))
        {
            return committed;
        }

        string directory = NormalizeDirectory(task.SaveFolder);
        string requestedStem = SanitizeStem(task.RequestedOutputStem ?? task.Title);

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

            string candidate = FindAvailable(directory, requestedStem, reservations.ContainsKey, CancellationToken.None);
            reservations.Add(candidate, task.Id);
            return task.CommitOutputStem(candidate);
        }
    }

    public void Release(DownloadTask task)
    {
        if (!task.TryGetCommittedOutputStem(out string stem))
        {
            return;
        }

        string directory = NormalizeDirectory(task.SaveFolder);
        lock (_syncRoot)
        {
            if (_reservedByDirectory.TryGetValue(directory, out var reservations)
                && reservations.TryGetValue(stem, out Guid owner) && owner == task.Id)
            {
                // Only release the in-memory claim. Existing files (including .part) still win.
                reservations.Remove(stem);
                if (reservations.Count == 0)
                {
                    _reservedByDirectory.Remove(directory);
                }
            }
        }
    }

    internal static string SanitizeStem(string name) =>
        FileNameSanitizer.Sanitize(name, fallback: "download", maximumLength: MaximumStemLength);

    private static string FindAvailable(
        string directory, string stem, Func<string, bool> reserved, CancellationToken cancellationToken)
    {
        for (int index = 1; index <= MaximumCollisionIndex; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string candidate = AddCollisionSuffix(stem, index);
            if (!reserved(candidate) && !HasExistingOutput(directory, candidate, cancellationToken))
            {
                return candidate;
            }
        }

        throw new IOException("无法为下载任务保留不冲突的输出文件名。");
    }

    private static string NormalizeDirectory(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
    }

    private static string AddCollisionSuffix(string stem, int index)
    {
        if (index == 1)
        {
            return stem;
        }

        string suffix = $" ({index})";
        int maximumBaseLength = MaximumStemLength - suffix.Length;
        string shortened = FileNameSanitizer.Truncate(stem, maximumBaseLength);
        return shortened + suffix;
    }

    private static bool HasExistingOutput(string directory, string stem, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(directory))
        {
            return false;
        }

        foreach (string path in Directory.EnumerateFileSystemEntries(directory))
        {
            cancellationToken.ThrowIfCancellationRequested();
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

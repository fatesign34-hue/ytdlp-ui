using System.IO.Compression;

namespace IDM_UltraV3Pro.Services.Dependencies;

public sealed class SafeArchiveExtractor : IArchiveExtractor
{
    private const int MaximumEntries = 10_000;
    private const long MaximumExpandedBytes = 2L * 1024 * 1024 * 1024;
    private const int MaximumCompressionRatio = 200;

    public async Task ExtractZipAsync(
        string archivePath,
        string destinationDirectory,
        bool stripSingleRootDirectory,
        CancellationToken cancellationToken = default)
    {
        string archive = Path.GetFullPath(archivePath);
        string destination = Path.GetFullPath(destinationDirectory);
        Directory.CreateDirectory(destination);
        EnsureDirectoryIsNotReparsePoint(destination);

        await using FileStream stream = new(
            archive,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            81920,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        using ZipArchive zip = new(stream, ZipArchiveMode.Read, leaveOpen: false);

        if (zip.Entries.Count > MaximumEntries)
        {
            throw new InvalidDataException($"Archive contains more than {MaximumEntries} entries.");
        }

        string? rootPrefix = stripSingleRootDirectory ? FindSingleRootPrefix(zip.Entries) : null;
        if (stripSingleRootDirectory && rootPrefix is null)
        {
            throw new InvalidDataException("Archive did not contain the expected single root directory.");
        }

        long totalExpandedBytes = 0;
        HashSet<string> destinations = new(StringComparer.OrdinalIgnoreCase);

        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RejectSymbolicLink(entry);

            string normalizedEntryName = entry.FullName.Replace('\\', '/');
            string relativeName = rootPrefix is null
                ? normalizedEntryName
                : normalizedEntryName[rootPrefix.Length..];

            if (string.IsNullOrEmpty(relativeName))
            {
                continue;
            }

            string targetPath = GetSafeDestinationPath(destination, relativeName);
            if (!destinations.Add(targetPath))
            {
                throw new InvalidDataException($"Archive contains duplicate destination path '{relativeName}'.");
            }

            bool isDirectory = normalizedEntryName.EndsWith("/", StringComparison.Ordinal);
            if (isDirectory)
            {
                Directory.CreateDirectory(targetPath);
                EnsureDirectoryIsNotReparsePoint(targetPath);
                continue;
            }

            if (entry.Length < 0 || entry.CompressedLength < 0)
            {
                throw new InvalidDataException($"Archive entry '{relativeName}' has an invalid length.");
            }

            totalExpandedBytes = checked(totalExpandedBytes + entry.Length);
            if (totalExpandedBytes > MaximumExpandedBytes)
            {
                throw new InvalidDataException("Archive exceeds the 2 GiB expanded-size limit.");
            }

            if (entry.CompressedLength > 0 && entry.Length / entry.CompressedLength > MaximumCompressionRatio)
            {
                throw new InvalidDataException($"Archive entry '{relativeName}' exceeds the compression-ratio limit.");
            }

            string? parent = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrWhiteSpace(parent))
            {
                Directory.CreateDirectory(parent);
                EnsureDirectoryTreeContainsNoReparsePoint(destination, parent);
            }

            await using Stream input = entry.Open();
            await using FileStream output = new(
                targetPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                81920,
                FileOptions.Asynchronous | FileOptions.WriteThrough);
            await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
            await output.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private static string? FindSingleRootPrefix(IReadOnlyCollection<ZipArchiveEntry> entries)
    {
        string? root = null;

        foreach (ZipArchiveEntry entry in entries)
        {
            string normalized = entry.FullName.Replace('\\', '/').TrimStart('/');
            if (normalized.Length == 0)
            {
                continue;
            }

            int separator = normalized.IndexOf('/');
            if (separator <= 0)
            {
                return null;
            }

            string candidate = normalized[..separator];
            if (root is null)
            {
                root = candidate;
            }
            else if (!string.Equals(root, candidate, StringComparison.Ordinal))
            {
                return null;
            }
        }

        return root is null ? null : root + "/";
    }

    private static string GetSafeDestinationPath(string destinationRoot, string relativeName)
    {
        if (relativeName.StartsWith("/", StringComparison.Ordinal)
            || relativeName.StartsWith('\\')
            || Path.IsPathFullyQualified(relativeName)
            || relativeName.Contains(':'))
        {
            throw new InvalidDataException($"Archive entry '{relativeName}' uses an absolute or device path.");
        }

        string normalizedRelative = relativeName.Replace('/', Path.DirectorySeparatorChar);
        if (normalizedRelative.Split(Path.DirectorySeparatorChar).Any(segment => segment is ".." or "."))
        {
            throw new InvalidDataException($"Archive entry '{relativeName}' contains path traversal.");
        }

        string target = Path.GetFullPath(Path.Combine(destinationRoot, normalizedRelative));
        string prefix = destinationRoot.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!target.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Archive entry '{relativeName}' escapes the destination directory.");
        }

        return target;
    }

    private static void RejectSymbolicLink(ZipArchiveEntry entry)
    {
        int unixMode = (entry.ExternalAttributes >> 16) & 0xF000;
        if (unixMode == 0xA000)
        {
            throw new InvalidDataException($"Archive entry '{entry.FullName}' is a symbolic link.");
        }
    }

    private static void EnsureDirectoryTreeContainsNoReparsePoint(string root, string directory)
    {
        string current = Path.GetFullPath(directory);
        string rootPath = Path.GetFullPath(root);

        while (current.StartsWith(rootPath, StringComparison.OrdinalIgnoreCase))
        {
            EnsureDirectoryIsNotReparsePoint(current);
            if (string.Equals(current, rootPath, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            current = Path.GetDirectoryName(current)
                      ?? throw new InvalidDataException("Unable to inspect archive destination parents.");
        }

        throw new InvalidDataException("Archive destination parent escaped the extraction root.");
    }

    private static void EnsureDirectoryIsNotReparsePoint(string directory)
    {
        if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidDataException($"Archive destination '{directory}' is a reparse point.");
        }
    }
}

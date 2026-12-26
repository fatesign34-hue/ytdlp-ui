using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IDM_UltraV3Pro.Models.Dependencies;

namespace IDM_UltraV3Pro.Services.Dependencies;

/// <summary>One untrusted, non-executable prefix per pinned package. Used only under the installer lock.</summary>
internal sealed class DependencyCheckpoint
{
    private const long MaxSize = 512L * 1024 * 1024;
    private readonly string _file;
    private readonly string _identity;
    private readonly long _expected;

    private sealed record Header(string Identity, long Length, string Digest, string? Validator);

    internal DependencyCheckpoint(DependencyDescriptor descriptor, string cache)
    {
        _expected = descriptor.ExpectedSizeBytes.GetValueOrDefault();
        string key = $"{descriptor.Id}\n{descriptor.Version}\n{descriptor.DownloadUri.AbsoluteUri}\n{descriptor.Sha256}\n{_expected}";
        _identity = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        _file = Path.Combine(cache, _identity + ".resume");
    }

    internal static void CheckPath(string directory)
    {
        for (var node = new DirectoryInfo(directory); node != null; node = node.Parent)
        {
            if ((node.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new TransferRejectedException("UNSAFE_CACHE", "ToolStorage");
            }
        }
    }

    internal async Task<EntityTagHeaderValue?> RestoreAsync(FileStream destination, CancellationToken token)
    {
        if (!File.Exists(_file))
        {
            return null;
        }

        if ((File.GetAttributes(_file) & FileAttributes.ReparsePoint) != 0)
        {
            throw new TransferRejectedException("UNSAFE_CACHE", "ToolStorage");
        }

        await using var input = new FileStream(_file, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
        if (input.Length is < 6 or > MaxSize + 4096)
        {
            return null;
        }

        byte[] size = new byte[4];
        await input.ReadExactlyAsync(size, token).ConfigureAwait(false);
        int count = BitConverter.ToInt32(size);
        if (count is < 1 or > 4092 || count + 4 >= input.Length)
        {
            return null;
        }

        byte[] json = new byte[count];
        await input.ReadExactlyAsync(json, token).ConfigureAwait(false);
        Header? header;
        try
        {
            header = JsonSerializer.Deserialize<Header>(json);
        }
        catch (JsonException)
        {
            return null; // Not a recognized checkpoint: neither trust nor overwrite this file.
        }

        if (header == null || header.Identity != _identity)
        {
            return null;
        }

        // Only consume this recognized record. Never replace a file that appears later.
        await input.DisposeAsync().ConfigureAwait(false);
        string claimed = Path.Combine(Path.GetDirectoryName(destination.Name)!, "checkpoint.claim");
        File.Move(_file, claimed, false);
        if ((File.GetAttributes(claimed) & FileAttributes.ReparsePoint) != 0)
        {
            throw new TransferRejectedException("UNSAFE_CACHE", "ToolStorage");
        }

        await using var prefix = new FileStream(claimed, FileMode.Open, FileAccess.Read, FileShare.None, 81920,
            FileOptions.Asynchronous | FileOptions.DeleteOnClose);
        prefix.Position = count + 4;
        if (header.Length != prefix.Length - prefix.Position || header.Length >= _expected ||
            File.GetLastWriteTimeUtc(prefix.SafeFileHandle) < DateTime.UtcNow.AddDays(-7))
        {
            return null;
        }

        EntityTagHeaderValue? tag = null;
        if (header.Validator != null && (!EntityTagHeaderValue.TryParse(header.Validator, out tag)
            || tag.IsWeak || tag.Tag == "*" || header.Validator.Length > 256))
        {
            return null;
        }

        long beginning = prefix.Position;
        byte[] digest = await SHA256.HashDataAsync(prefix, token).ConfigureAwait(false);
        if (Convert.ToHexString(digest) != header.Digest)
        {
            return null;
        }

        prefix.Position = beginning;
        await prefix.CopyToAsync(destination, token).ConfigureAwait(false);
        return tag;
    }

    internal async Task SaveAsync(FileStream prefix, EntityTagHeaderValue? tag, CancellationToken token)
    {
        if (prefix.Length == 0 || prefix.Length >= _expected || _expected > MaxSize ||
            tag?.Tag.Length > 256 || File.Exists(_file))
        {
            return;
        }

        prefix.Position = 0;
        byte[] digest = await SHA256.HashDataAsync(prefix, token).ConfigureAwait(false);
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(
            new Header(_identity, prefix.Length, Convert.ToHexString(digest), tag?.Tag));
        if (json.Length > 4092)
        {
            return;
        }

        string temp = Path.Combine(Path.GetDirectoryName(prefix.Name)!, "checkpoint.tmp");
        await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
        {
            await output.WriteAsync(BitConverter.GetBytes(json.Length), token).ConfigureAwait(false);
            await output.WriteAsync(json, token).ConfigureAwait(false);
            prefix.Position = 0;
            await prefix.CopyToAsync(output, token).ConfigureAwait(false);
            await output.FlushAsync(token).ConfigureAwait(false);
        }

        token.ThrowIfCancellationRequested();
        File.Move(temp, _file, false);
    }
}

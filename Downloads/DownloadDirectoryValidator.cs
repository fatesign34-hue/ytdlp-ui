namespace IDM_UltraV3Pro.Downloads;

public static class DownloadDirectoryValidator
{
    public static string EnsureWritable(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(fullPath);

        string probe = Path.Combine(fullPath, $".idm-write-test-{Guid.NewGuid():N}.tmp");
        try
        {
            using FileStream stream = new(
                probe,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 1,
                FileOptions.DeleteOnClose);
            stream.WriteByte(0);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new IOException($"下载目录不可写：{fullPath}", exception);
        }
        finally
        {
            try
            {
                File.Delete(probe);
            }
            catch (IOException)
            {
            }
        }

        return fullPath;
    }
}

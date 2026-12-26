namespace IDM_UltraV3Pro.Downloads;

/// <summary>Direct HTTP and aria2 write privately, then compete for a name only at publication.</summary>
internal static class DirectFileOutput
{
    public static string NewPartialPath(string folder) =>
        Path.Combine(folder, $".idm-{Guid.NewGuid():N}.part");

    public static string Publish(string partialPath, string fileName)
    {
        string folder = Path.GetDirectoryName(partialPath)!;
        for (int attempt = 0; ; attempt++)
        {
            string destination = FileNameSanitizer.GetNonConflictingPath(folder, fileName);
            try
            {
                File.Move(partialPath, destination, overwrite: false);
                return destination;
            }
            catch (IOException) when (attempt < 32 && Path.Exists(destination) && File.Exists(partialPath))
            {
                // Another transfer won the rename. Retry just the move, not the download.
            }
        }
    }
}

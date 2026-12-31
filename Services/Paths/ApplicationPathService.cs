using IDM_UltraV3Pro.Infrastructure;

namespace IDM_UltraV3Pro.Services.Paths;

public sealed class ApplicationPathService : IApplicationPathService
{
    private const string ProductDirectoryName = "IDM_UltraV3Pro";

    private static readonly string[] LegacyFileNames =
    {
        "settings.json",
        "download_history.json",
        "statistics.json"
    };

    public ApplicationPathService(string? localApplicationData = null, string? roamingApplicationData = null)
        : this(localApplicationData, roamingApplicationData, false)
    {
    }

    internal bool IsIsolated { get; }

    internal static ApplicationPathService CreateIsolated()
    {
        // Never accept a user-supplied data path or migrate a real profile into a test run.
        string root = Directory.CreateTempSubdirectory("ytdlp-ui-acceptance-").FullName;
        return new ApplicationPathService(root, root, true);
    }

    private ApplicationPathService(string? localApplicationData, string? roamingApplicationData, bool isolated)
    {
        IsIsolated = isolated;
        ApplicationDirectory = Path.GetFullPath(AppContext.BaseDirectory);

        string localRoot = localApplicationData
            ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string roamingRoot = roamingApplicationData
            ?? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        UserRootDirectory = Path.GetFullPath(Path.Combine(localRoot, ProductDirectoryName));
        LegacyRootDirectory = Path.GetFullPath(Path.Combine(roamingRoot, ProductDirectoryName));
        ConfigDirectory = Path.Combine(UserRootDirectory, "Config");
        DataDirectory = Path.Combine(UserRootDirectory, "Data");
        LogsDirectory = Path.Combine(UserRootDirectory, "Logs");
        CacheDirectory = Path.Combine(UserRootDirectory, "Cache");
        ToolsDirectory = Path.Combine(UserRootDirectory, "Tools");
        TempDirectory = Path.Combine(UserRootDirectory, "Temp");
        ArchivesDirectory = Path.Combine(DataDirectory, "Archives");
        LocksDirectory = Path.Combine(UserRootDirectory, "Locks");
        DefaultDownloadDirectory = isolated
            ? Path.Combine(UserRootDirectory, "Downloads")
            : WindowsKnownFolders.GetDownloadsPath();
        SettingsFilePath = Path.Combine(ConfigDirectory, "settings.json");
        HistoryFilePath = Path.Combine(DataDirectory, "download-history.json");
        StatisticsFilePath = Path.Combine(DataDirectory, "statistics.json");
    }

    public string ApplicationDirectory { get; }

    public string UserRootDirectory { get; }

    public string ConfigDirectory { get; }

    public string DataDirectory { get; }

    public string LogsDirectory { get; }

    public string CacheDirectory { get; }

    public string ToolsDirectory { get; }

    public string TempDirectory { get; }

    public string ArchivesDirectory { get; }

    public string LocksDirectory { get; }

    public string DefaultDownloadDirectory { get; }

    public string SettingsFilePath { get; }

    public string HistoryFilePath { get; }

    public string StatisticsFilePath { get; }

    internal string LegacyRootDirectory { get; }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        string[] directories =
        {
            UserRootDirectory,
            ConfigDirectory,
            DataDirectory,
            LogsDirectory,
            CacheDirectory,
            ToolsDirectory,
            TempDirectory,
            ArchivesDirectory,
            LocksDirectory,
            DefaultDownloadDirectory
        };

        foreach (string directory in directories)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Directory.CreateDirectory(directory);
        }

        await MigrateLegacyDataAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task MigrateLegacyDataAsync(CancellationToken cancellationToken)
    {
        if (!Directory.Exists(LegacyRootDirectory)
            || string.Equals(LegacyRootDirectory, UserRootDirectory, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        foreach (string fileName in LegacyFileNames)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string source = Path.Combine(LegacyRootDirectory, fileName);
            string destination = fileName switch
            {
                "settings.json" => SettingsFilePath,
                "download_history.json" => HistoryFilePath,
                "statistics.json" => StatisticsFilePath,
                _ => throw new InvalidOperationException($"Unsupported legacy file: {fileName}")
            };

            if (!File.Exists(source))
            {
                continue;
            }

            if (File.Exists(destination)
                && File.GetLastWriteTimeUtc(destination) >= File.GetLastWriteTimeUtc(source))
            {
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            string temporaryPath = destination + ".migrating";

            await using (FileStream sourceStream = new(
                             source,
                             FileMode.Open,
                             FileAccess.Read,
                             FileShare.Read,
                             81920,
                             FileOptions.Asynchronous | FileOptions.SequentialScan))
            await using (FileStream destinationStream = new(
                             temporaryPath,
                             FileMode.Create,
                             FileAccess.Write,
                             FileShare.None,
                             81920,
                             FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await sourceStream.CopyToAsync(destinationStream, cancellationToken).ConfigureAwait(false);
                await destinationStream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            File.Move(temporaryPath, destination, true);
        }
    }
}

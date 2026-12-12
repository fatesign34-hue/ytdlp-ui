namespace IDM_UltraV3Pro.Services.Paths;

/// <summary>
/// Provides all installation, user-data, cache, log, tool, and temporary paths used by the application.
/// </summary>
public interface IApplicationPathService
{
    string ApplicationDirectory { get; }

    string UserRootDirectory { get; }

    string ConfigDirectory { get; }

    string DataDirectory { get; }

    string LogsDirectory { get; }

    string CacheDirectory { get; }

    string ToolsDirectory { get; }

    string TempDirectory { get; }

    string ArchivesDirectory { get; }

    string LocksDirectory { get; }

    string DefaultDownloadDirectory { get; }

    string SettingsFilePath { get; }

    string HistoryFilePath { get; }

    string StatisticsFilePath { get; }

    Task InitializeAsync(CancellationToken cancellationToken = default);
}

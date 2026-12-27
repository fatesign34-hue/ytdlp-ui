using IDM_UltraV3Pro.Models;
using IDM_UltraV3Pro.Persistence;
using IDM_UltraV3Pro.Services.History;
using IDM_UltraV3Pro.Services.Settings;
using IDM_UltraV3Pro.Services.Statistics;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IDM_UltraV3Pro.Tests;

[TestClass]
public sealed class StartupRecoveryTests
{
    [TestMethod]
    public async Task NullOptionalSettingsPreserveValidPreferencesAndPrivateDefaults()
    {
        using TestDirectory directory = new();
        TestApplicationPathService paths = await InitializeAsync(directory);
        const string json = """
            {"SchemaVersion":3,"UiLanguage":"fr","SubtitleLanguages":null,"MaxConcurrentDownloads":12,
             "PreferredResolution":null,"BrowserCookieSource":null,"YtDlpPath":null}
            """;
        await File.WriteAllTextAsync(paths.SettingsFilePath, json);
        SettingsService service = new(paths, new AtomicJsonStore(), new TestLoggingService());

        AppSettings loaded = await service.LoadAsync();

        Assert.AreEqual("fr", loaded.UiLanguage);
        Assert.AreEqual(12, loaded.MaxConcurrentDownloads);
        Assert.AreEqual(new AppSettings().SubtitleLanguages, loaded.SubtitleLanguages);
        Assert.AreEqual("best", loaded.PreferredResolution);
        Assert.AreEqual("auto", loaded.BrowserCookieSource);
        Assert.IsFalse(loaded.EnableCookie);
        Assert.IsFalse(loaded.ClipboardMonitoringEnabled);
        Assert.IsTrue((await service.ImportAsync(paths.SettingsFilePath)).IsValid);
        Assert.AreEqual(json, await File.ReadAllTextAsync(paths.SettingsFilePath + ".bak"));

        AppSettings changed = service.Current;
        changed.MaxConcurrentDownloads = 1;
        Assert.IsTrue((await service.SaveAsync(changed)).IsValid);
        Assert.IsTrue((await service.ImportAsync(paths.SettingsFilePath + ".bak")).IsValid);
        Assert.AreEqual(12, service.Current.MaxConcurrentDownloads);
        Assert.AreEqual("fr", service.Current.UiLanguage);
    }

    [TestMethod]
    public async Task BrokenSettingsWithoutBackupLeaveUsableFileOnFirstStart()
    {
        using TestDirectory directory = new();
        TestApplicationPathService paths = await InitializeAsync(directory);
        const string broken = "{\"DownloadPath\":";
        await File.WriteAllTextAsync(paths.SettingsFilePath, broken);
        SettingsService settings = new(paths, new AtomicJsonStore(), new TestLoggingService());

        AppSettings active = await settings.LoadAsync();

        Assert.IsFalse(active.EnableCookie);
        Assert.IsTrue(File.Exists(paths.SettingsFilePath));
        string saved = await File.ReadAllTextAsync(paths.SettingsFilePath);
        Assert.AreEqual(paths.DefaultDownloadDirectory,
            System.Text.Json.JsonSerializer.Deserialize<AppSettings>(saved)!.DownloadPath);
        string original = Directory.GetFiles(paths.ConfigDirectory, "*.corrupt-*").Single();
        Assert.AreEqual(broken, await File.ReadAllTextAsync(original));
    }

    [TestMethod]
    public async Task CurrentHistorySkipsNullRowsWithoutDiscardingValidOutputPaths()
    {
        using TestDirectory directory = new();
        TestApplicationPathService paths = await InitializeAsync(directory);
        const string json = """
            {"SchemaVersion":2,"Items":[null,{"Title":"kept","Status":"Completed","FilePath":"kept.mp4",
              "OutputFiles":[null,"","kept.mp4"]},null]}
            """;
        await File.WriteAllTextAsync(paths.HistoryFilePath, json);
        HistoryService history = new(paths, new AtomicJsonStore(), new TestLoggingService());
        await history.InitializeAsync();

        DownloadHistoryItem row = history.Search("kept", "Completed").Single();
        Assert.AreEqual(1, history.GetSnapshot().Count);
        Assert.AreEqual("kept.mp4", row.OutputFiles.Single());
        Assert.AreEqual("kept.mp4", row.FilePath);
        Assert.AreEqual(json, await File.ReadAllTextAsync(paths.HistoryFilePath));
    }

    [TestMethod]
    public async Task LegacyHistoryMigrationPreservesOriginalArrayIncludingNulls()
    {
        using TestDirectory directory = new();
        TestApplicationPathService paths = await InitializeAsync(directory);
        const string json = """[null,{"Title":"legacy","FilePath":"legacy.mkv","FileSize":71},null]""";
        await File.WriteAllTextAsync(paths.HistoryFilePath, json);
        HistoryService history = new(paths, new AtomicJsonStore(), new TestLoggingService());
        await history.InitializeAsync();

        DownloadHistoryItem row = history.GetSnapshot().Single();
        Assert.AreEqual("legacy", row.Title);
        Assert.AreEqual(71L, row.FileSize);
        Assert.AreEqual("legacy.mkv", row.OutputFiles.Single());
        Assert.AreEqual(json, await File.ReadAllTextAsync(paths.HistoryFilePath + ".bak"));
    }

    [TestMethod]
    public async Task NullDayDoesNotPreventReadingOtherStatistics()
    {
        const string json = """
            {"Daily":{"2025-04-01":null,"2025-04-02":{"Total":3}},"TotalDownloads":3}
            """;
        DownloadStatistics loaded = await LoadStatisticsAsync(json);

        Assert.AreEqual(3L, loaded.TotalDownloads);
        Assert.AreEqual(3L, loaded.Daily.Single().Value.Total);
        Assert.IsTrue(loaded.Daily.ContainsKey("2025-04-02"));
    }

    [TestMethod]
    public async Task OlderCaseSensitiveBucketsMergeWhenLoadingCaseInsensitiveCounters()
    {
        const string json = """
            {"BySite":{"EXAMPLE.ORG":2,"example.org":3},"ByFormat":{"MP4":1,"mp4":4},
             "ByEngine":{"YtDlp":3,"ytdlp":2},"TotalDownloads":5}
            """;
        DownloadStatistics loaded = await LoadStatisticsAsync(json);

        Assert.AreEqual(5L, loaded.BySite["example.org"]);
        Assert.AreEqual(5L, loaded.ByEngine["YtDlp"]);
        Assert.AreEqual(5L, loaded.ByFormat["Mp4"]);
        Assert.AreEqual(5L, loaded.TotalDownloads);
    }

    [TestMethod]
    public async Task OutOfRangeDurationCannotBreakStatisticsWindow()
    {
        DownloadStatistics loaded = await LoadStatisticsAsync(
            """{"TotalSuccessfulDurationSeconds":1e35,"TotalDownloads":2,"TotalDownloadedBytes":99}""");

        Assert.AreEqual(TimeSpan.Zero, loaded.TotalDownloadDuration);
        Assert.AreEqual(0d, loaded.AverageDownloadSpeedBytesPerSecond);
        Assert.AreEqual(2L, loaded.TotalDownloads);
        Assert.AreEqual(99L, loaded.TotalDownloadedBytes);
    }

    private static async Task<DownloadStatistics> LoadStatisticsAsync(string json)
    {
        using TestDirectory directory = new();
        TestApplicationPathService paths = await InitializeAsync(directory);
        await File.WriteAllTextAsync(paths.StatisticsFilePath, json);
        StatisticsService statistics = new(paths, new AtomicJsonStore(), new TestLoggingService());
        await statistics.InitializeAsync();
        Assert.AreEqual(json, await File.ReadAllTextAsync(paths.StatisticsFilePath));
        return statistics.Current;
    }

    private static async Task<TestApplicationPathService> InitializeAsync(TestDirectory directory)
    {
        TestApplicationPathService paths = new(directory.Root);
        await paths.InitializeAsync();
        return paths;
    }
}

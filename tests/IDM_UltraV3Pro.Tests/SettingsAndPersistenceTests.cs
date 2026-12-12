using IDM_UltraV3Pro.Models;
using IDM_UltraV3Pro.Persistence;
using IDM_UltraV3Pro.Services.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IDM_UltraV3Pro.Tests;

[TestClass]
public sealed class SettingsAndPersistenceTests
{
    [TestMethod]
    public async Task MissingSettingsCreateSafePortableDefaultsAsync()
    {
        using TestDirectory directory = new();
        TestApplicationPathService paths = new(directory.Root);
        await paths.InitializeAsync();
        SettingsService service = new(paths, new AtomicJsonStore(), new TestLoggingService());

        AppSettings settings = await service.LoadAsync();

        Assert.AreEqual(AppSettings.CurrentSchemaVersion, settings.SchemaVersion);
        Assert.AreEqual(paths.DefaultDownloadDirectory, settings.DownloadPath);
        Assert.IsFalse(settings.EnableCookie);
        Assert.IsFalse(settings.UseAria2);
        Assert.IsFalse(settings.ClipboardMonitoringEnabled);
        Assert.IsTrue(File.Exists(paths.SettingsFilePath));
    }

    [TestMethod]
    public async Task LegacySettingsAreMigratedAndUnsafeDefaultsAreDisabledAsync()
    {
        using TestDirectory directory = new();
        TestApplicationPathService paths = new(directory.Root);
        await paths.InitializeAsync();
        await File.WriteAllTextAsync(
            paths.SettingsFilePath,
            """
            {
              "DownloadPath": "",
              "MaxConcurrentDownloads": 99,
              "FragmentThreads": 0,
              "UseAria2": true,
              "EnableCookie": true,
              "ClipboardMonitoringEnabled": true,
              "YtDlpPath": "yt-dlp"
            }
            """);
        SettingsService service = new(paths, new AtomicJsonStore(), new TestLoggingService());

        AppSettings settings = await service.LoadAsync();

        Assert.AreEqual(paths.DefaultDownloadDirectory, settings.DownloadPath);
        Assert.AreEqual(16, settings.MaxConcurrentDownloads);
        Assert.AreEqual(1, settings.FragmentThreads);
        Assert.IsFalse(settings.UseAria2);
        Assert.IsFalse(settings.EnableCookie);
        Assert.IsFalse(settings.ClipboardMonitoringEnabled);
        Assert.AreEqual(string.Empty, settings.YtDlpPath);
    }

    [TestMethod]
    public async Task SettingsValidationRejectsOutOfRangeAndEmptyPathsAsync()
    {
        using TestDirectory directory = new();
        TestApplicationPathService paths = new(directory.Root);
        await paths.InitializeAsync();
        SettingsService service = new(paths, new AtomicJsonStore());
        AppSettings settings = new()
        {
            DownloadPath = string.Empty,
            MaxConcurrentDownloads = 0,
            FragmentThreads = 33,
            Aria2Connections = 17,
            ClipboardDeduplicationSeconds = 5,
            PreferredResolution = "99999",
            PreferredVideoContainer = "exe",
            PreferredAudioFormat = "invalid",
            BrowserCookieSource = "unknown"
        };

        SettingsValidationResult result = service.Validate(settings, verifyFileSystem: false);

        Assert.IsFalse(result.IsValid);
        Assert.IsTrue(result.Errors.Any(error => error.PropertyName == nameof(AppSettings.DownloadPath)));
        Assert.IsTrue(result.Errors.Any(error => error.PropertyName == nameof(AppSettings.MaxConcurrentDownloads)));
        Assert.IsTrue(result.Errors.Any(error => error.PropertyName == nameof(AppSettings.PreferredResolution)));
        Assert.IsTrue(result.Errors.Count >= 8);
    }

    [TestMethod]
    public async Task NumericDownloadSettingsAreSavedAppliedAndReloadedExactlyAsync()
    {
        using TestDirectory directory = new();
        TestApplicationPathService paths = new(directory.Root);
        await paths.InitializeAsync();

        SettingsService service = new(
            paths,
            new AtomicJsonStore(),
            new TestLoggingService());

        AppSettings settings = await service.LoadAsync();
        settings.MaxConcurrentDownloads = 7;
        settings.FragmentThreads = 23;
        settings.Aria2Connections = 12;

        int changedCount = 0;
        AppSettings? changedSettings = null;

        service.SettingsChanged += (_, updated) =>
        {
            Interlocked.Increment(ref changedCount);
            changedSettings = updated;
        };

        SettingsValidationResult result = await service.SaveAsync(settings);

        Assert.IsTrue(result.IsValid, result.ToDisplayMessage());
        Assert.AreEqual(1, Volatile.Read(ref changedCount));
        Assert.IsNotNull(changedSettings);
        Assert.AreEqual(7, changedSettings.MaxConcurrentDownloads);
        Assert.AreEqual(23, changedSettings.FragmentThreads);
        Assert.AreEqual(12, changedSettings.Aria2Connections);

        AppSettings current = service.Current;
        Assert.AreEqual(7, current.MaxConcurrentDownloads);
        Assert.AreEqual(23, current.FragmentThreads);
        Assert.AreEqual(12, current.Aria2Connections);

        SettingsService reloadedService = new(
            paths,
            new AtomicJsonStore(),
            new TestLoggingService());

        AppSettings reloaded = await reloadedService.LoadAsync();

        Assert.AreEqual(7, reloaded.MaxConcurrentDownloads);
        Assert.AreEqual(23, reloaded.FragmentThreads);
        Assert.AreEqual(12, reloaded.Aria2Connections);
    }

    [TestMethod]
    public async Task AtomicStoreKeepsBackupAndRecoversCorruptJsonAsync()
    {
        using TestDirectory directory = new();
        string path = directory.Combine("state", "sample.json");
        AtomicJsonStore store = new();
        await store.WriteAsync(path, new SampleDocument { Value = 1 });
        await store.WriteAsync(path, new SampleDocument { Value = 2 });
        await File.WriteAllTextAsync(path, "{not-json");

        PersistenceReadResult<SampleDocument> result = await store.ReadAsync(
            path,
            () => new SampleDocument { Value = -1 });

        Assert.IsTrue(result.FileExisted);
        Assert.IsTrue(result.RecoveredFromBackup);
        Assert.AreEqual(1, result.Value.Value);
        Assert.IsNotNull(result.CorruptFilePath);
        Assert.IsTrue(File.Exists(result.CorruptFilePath));
        Assert.IsFalse(Directory.EnumerateFiles(Path.GetDirectoryName(path)!, "*.tmp").Any());
    }

    [TestMethod]
    public async Task AtomicStoreUsesDefaultsWhenBothCopiesAreCorruptAsync()
    {
        using TestDirectory directory = new();
        string path = directory.Combine("state.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, "invalid");
        await File.WriteAllTextAsync(path + ".bak", "also-invalid");
        AtomicJsonStore store = new();

        PersistenceReadResult<SampleDocument> result = await store.ReadAsync(
            path,
            () => new SampleDocument { Value = 42 });

        Assert.IsFalse(result.RecoveredFromBackup);
        Assert.AreEqual(42, result.Value.Value);
        Assert.IsNotNull(result.Warning);
    }

    private sealed class SampleDocument
    {
        public int Value { get; set; }
    }
}

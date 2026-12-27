using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using IDM_UltraV3Pro.Models;
using IDM_UltraV3Pro.Models.Dependencies;
using IDM_UltraV3Pro.Services.Dependencies;
using IDM_UltraV3Pro.Services.Diagnostics;
using IDM_UltraV3Pro.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IDM_UltraV3Pro.Tests;

[TestClass]
public sealed class DependencyLifecycleTests
{
    [TestMethod]
    public async Task DiagnosticsExportsAReadableZipWithoutFreeTextOrPaths()
    {
        using var f = new Fixture();
        await using var log = new TestLoggingService();
        log.Warning("FFmpeg", @"https://example.invalid/PRIVATE_TITLE C:\PRIVATE_DIR\item.mp4",
            new IOException("PRIVATE_DETAIL"));
        log.Error("PRIVATE_CATEGORY", "PRIVATE_MESSAGE");
        string target = Path.Combine(f.Paths.UserRootDirectory, "diagnostics.zip");
        await Diagnostics(f, log).ExportAsync(target);

        using var zip = ZipFile.OpenRead(target);
        CollectionAssert.AreEquivalent(new[] { "diagnostics.json", "privacy-note.txt", "recent-log.json" },
            zip.Entries.Select(e => e.FullName).ToArray());
        foreach (var entry in zip.Entries)
        {
            using var reader = new StreamReader(entry.Open());
            string content = await reader.ReadToEndAsync();
            Assert.IsFalse(content.Contains("PRIVATE_", StringComparison.Ordinal));
            Assert.IsFalse(content.Contains("example.invalid", StringComparison.Ordinal));
            Assert.IsFalse(content.Contains(Path.GetFileName(f.Paths.UserRootDirectory), StringComparison.Ordinal));
        }

        using var reportStream = zip.GetEntry("diagnostics.json")!.Open();
        using var report = JsonDocument.Parse(reportStream);
        Assert.AreEqual("ytdlp-ui", report.RootElement.GetProperty("application").GetProperty("name").GetString());
        Assert.AreEqual(typeof(ApplicationDiagnosticService).Assembly.GetName().Version?.ToString(),
            report.RootElement.GetProperty("application").GetProperty("version").GetString());
        Assert.AreEqual(7, report.RootElement.GetProperty("settings").GetProperty("maxConcurrentDownloads").GetInt32());
        Assert.AreEqual(2, report.RootElement.GetProperty("dependencies").GetArrayLength());
        Assert.IsFalse(report.RootElement.GetProperty("dependencies")[0].TryGetProperty("message", out _));
        using var logStream = zip.GetEntry("recent-log.json")!.Open();
        using var events = JsonDocument.Parse(logStream);
        Assert.AreEqual(2, events.RootElement.GetArrayLength());
        Assert.AreEqual("Warning", events.RootElement[0].GetProperty("level").GetString());
        Assert.AreEqual("FFmpeg", events.RootElement[0].GetProperty("Category").GetString());
        Assert.AreEqual("Other", events.RootElement[1].GetProperty("Category").GetString());
        Assert.IsFalse(events.RootElement[0].TryGetProperty("message", out _));
        Assert.AreEqual(0, f.Transfers);
        Assert.IsEmpty(Directory.GetFiles(f.Paths.UserRootDirectory, "*.partial"));
    }

    [TestMethod]
    public async Task DiagnosticsReplacesExistingTargetOnlyAfterTheArchiveIsClosed()
    {
        using var f = new Fixture();
        await using var log = new TestLoggingService();
        string target = Path.Combine(f.Paths.UserRootDirectory, "previous.zip");
        File.Copy(f.Package, target);
        await Diagnostics(f, log).ExportAsync(target);
        using var zip = ZipFile.OpenRead(target);
        Assert.IsNotNull(zip.GetEntry("diagnostics.json"));
        Assert.IsEmpty(Directory.GetFiles(f.Paths.UserRootDirectory, "*.partial"));
    }

    [TestMethod]
    public async Task DiagnosticsCancellationAndLockedTargetPreserveExistingFileAndRemovePartial()
    {
        using var f = new Fixture();
        await using var log = new TestLoggingService();
        var diagnostics = Diagnostics(f, log);
        string target = Path.Combine(f.Paths.UserRootDirectory, "previous.zip");
        File.Copy(f.Package, target);
        await Assert.ThrowsAsync<OperationCanceledException>(() => diagnostics.ExportAsync(target, new CancellationToken(true)));
        CollectionAssert.AreEqual(File.ReadAllBytes(f.Package), File.ReadAllBytes(target));
        using (File.OpenRead(target))
        {
            // Windows rejects replacing a target opened without FileShare.Delete (ERROR_ACCESS_DENIED).
            var locked = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => diagnostics.ExportAsync(target));
            Assert.AreEqual(unchecked((int)0x80070005), locked.HResult);
        }
        CollectionAssert.AreEqual(File.ReadAllBytes(f.Package), File.ReadAllBytes(target));
        Assert.IsEmpty(Directory.GetFiles(f.Paths.UserRootDirectory, "*.partial"));
        await diagnostics.ExportAsync(target);
        using var zip = ZipFile.OpenRead(target);
        Assert.IsNotNull(zip.GetEntry("diagnostics.json"));
    }

    private static ApplicationDiagnosticService Diagnostics(Fixture f, TestLoggingService log) =>
        new(f.Paths, new TestSettingsService(new AppSettings { DownloadPath = f.Paths.DefaultDownloadDirectory, MaxConcurrentDownloads = 7 }),
            f.Service, log);

    [TestMethod]
    public async Task ExceptionAfterActivationRestoresBothExistingSlots()
    {
        using var f = new Fixture();
        f.Seed("current", "1.0");
        f.Seed("previous", "0.9");
        f.OnActivated = () => throw new IOException("Activation check interrupted");
        var result = await f.ImportAsync();
        Assert.IsFalse(result.Success);
        Assert.IsTrue(result.RolledBack);
        Assert.AreEqual("1.0", f.Read("current"));
        Assert.AreEqual("0.9", f.Read("previous"));
        f.OnActivated = null;
        Assert.IsTrue((await f.ImportAsync()).Success);
        Assert.AreEqual("2.0", f.Read("current"));
        Assert.AreEqual("1.0", f.Read("previous"));
    }

    [TestMethod]
    public async Task CancellationDuringFinalCheckCannotStrandUnverifiedPayload()
    {
        using var f = new Fixture();
        f.Seed("current", "1.0");
        using var cancel = new CancellationTokenSource();
        f.OnActivated = cancel.Cancel;
        var result = await f.ImportAsync(cancel.Token);
        Assert.IsTrue(result.Cancelled);
        Assert.IsTrue(result.RolledBack);
        Assert.AreEqual("1.0", f.Read("current"));
        Assert.AreEqual(0, Directory.GetFileSystemEntries(f.Paths.TempDirectory).Length);
    }

    [TestMethod]
    public async Task FirstInstallFailureLeavesNoCurrentAndPreservesPrevious()
    {
        using var f = new Fixture();
        f.Seed("previous", "1.0");
        f.OnActivated = () => throw new InvalidDataException("Invalid version");
        var result = await f.ImportAsync();
        Assert.IsFalse(result.Success);
        Assert.IsFalse(result.RolledBack);
        Assert.IsFalse(Directory.Exists(f.Slot("current")));
        Assert.AreEqual("1.0", f.Read("previous"));
    }

    [TestMethod]
    public async Task OfflineImportCannotDowngradeManagedCopy()
    {
        using var f = new Fixture();
        f.Seed("current", "10.1");
        var result = await f.ImportAsync();
        Assert.IsFalse(result.Success);
        Assert.AreEqual("DOWNGRADE_BLOCKED", result.ErrorCode);
        Assert.AreEqual("10.1", f.Read("current"));
        Assert.IsFalse(Directory.Exists(f.Slot("previous")));
    }

    [TestMethod]
    public async Task RepairCannotDowngradeEvenWhenCachedPackageMatches()
    {
        using var f = new Fixture();
        f.Seed("current", "3.0");
        string cache = Path.Combine(f.Paths.CacheDirectory, "Dependencies");
        Directory.CreateDirectory(cache);
        File.Copy(f.Package, Path.Combine(cache, f.Descriptor.FileName));
        var result = await f.Service.RepairAsync(f.Descriptor.Id);
        Assert.AreEqual("DOWNGRADE_BLOCKED", result.ErrorCode);
        Assert.AreEqual("3.0", f.Read("current"));
    }

    [TestMethod]
    public async Task CancellingFirstDependencyStopsInstallMissingBatch()
    {
        using var f = new Fixture();
        f.DuringDownload = () => f.Service.CancelAsync();
        var results = await f.Service.InstallMissingAsync(true);
        Assert.AreEqual(1, f.Transfers);
        Assert.IsTrue(results.Single().Cancelled);
        Assert.IsFalse(Directory.Exists(f.Slot("current")));
    }

    [TestMethod]
    public async Task QueuedProgressCannotHideFailureOrReplaceActualReadiness()
    {
        using var f = new Fixture();
        var vm = new DependencyWindowViewModel(f.Service);
        await vm.RefreshAsync();
        Assert.AreEqual(IDM_UltraV3Pro.Infrastructure.UiText.Format("ToolsNeeded", 0, 2), vm.Summary);
        var item = vm.Items.First();
        await vm.ImportOfflineAsync(item, f.Package + ".missing");
        Assert.AreEqual(DependencyStatusKind.Missing, item.Status);
        StringAssert.Contains(item.Message, "OFFLINE_FILE_MISSING");
        Assert.IsFalse(vm.IsBusy);
    }

    [TestMethod]
    public async Task ResolverRechecksAnExecutableThatDisappearsAfterInitialValidation()
    {
        using var fixture = new Fixture();
        fixture.Seed("current", "1.0");
        var resolver = fixture.Resolver;
        var before = await resolver.ResolveAsync(fixture.Descriptor.Id);
        Assert.IsTrue(before.Found);
        File.Move(before.ExecutablePath!, fixture.Package + ".moved");
        var after = await resolver.ResolveAsync(fixture.Descriptor.Id);
        Assert.IsFalse(after.Found);
    }

    [TestMethod]
    public async Task ManifestRejectsDirectoryEscapeEvenWithOtherwiseValidTool()
    {
        using var fixture = new Fixture();
        string folder = Path.Combine(fixture.Paths.ApplicationDirectory, "Resources");
        Directory.CreateDirectory(folder);
        var descriptor = System.Text.Json.JsonSerializer.Serialize(fixture.Descriptor);
        string invalid = descriptor.Replace("\"Id\":\"phase-five\"", "\"Id\":\"../outside\"");
        Assert.AreNotEqual(descriptor, invalid);
        await File.WriteAllTextAsync(Path.Combine(folder, "dependencies.json"),
            "{\"schemaVersion\":1,\"dependencies\":[" + invalid + "]}");
        var manifest = new DependencyManifestService(fixture.Paths, new TrustedDownloadSourcePolicy());
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => manifest.LoadAsync());
        StringAssert.Contains(error.Message, "identifier");
    }

    private static readonly Uri Source = new("https://github.com/yt-dlp/yt-dlp/releases/download/2026.12.12/yt-dlp.exe");

    [TestMethod]
    public async Task ForbiddenDoesNotRetryOrDeleteExistingPartial()
    {
        using TestDirectory root = new();
        string path = root.Combine("reserved.partial");
        await File.WriteAllTextAsync(path, "existing");
        using var client = Client((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden)));
        var result = await client.DownloadAsync(Source, path, 3, null, "yt-dlp");
        Assert.IsFalse(result.Success);
        Assert.AreEqual(1, result.Attempts);
        Assert.AreEqual("existing", await File.ReadAllTextAsync(path));
    }

    [TestMethod]
    public async Task SuccessfulResponseCannotOverwriteUnownedDestination()
    {
        using TestDirectory root = new();
        string path = root.Combine("reserved.partial");
        await File.WriteAllTextAsync(path, "existing");
        using var client = Client((_, _) => Task.FromResult(PackageResponse()));
        var result = await client.DownloadAsync(Source, path, 3, null, "yt-dlp");
        Assert.IsFalse(result.Success);
        Assert.AreEqual(1, result.Attempts);
        Assert.AreEqual("existing", await File.ReadAllTextAsync(path));
    }

    [TestMethod]
    public async Task StalledHeadersAndRateLimitAreRetriedWithinBound()
    {
        using TestDirectory root = new();
        using var client = Client(async (attempt, token) =>
        {
            if (attempt == 1)
            {
                await Task.Delay(Timeout.Infinite, token);
            }

            return attempt == 2 ? new HttpResponseMessage(HttpStatusCode.TooManyRequests) : PackageResponse();
        });
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var result = await client.DownloadAsync(Source, root.Combine("test.partial"), 3, null, "yt-dlp", deadline.Token);
        Assert.IsTrue(result.Success, result.ErrorMessage);
        Assert.AreEqual(3, result.Attempts);
        Assert.AreEqual("abc", await File.ReadAllTextAsync(result.DestinationPath));
    }

    [TestMethod]
    public async Task TruncatedTransferCleansOwnedFileAndRetries()
    {
        using TestDirectory root = new();
        using var client = Client((attempt, _) =>
        {
            var response = PackageResponse();
            if (attempt == 1)
            {
                response.Content = new StringContent("a");
                response.Content.Headers.ContentLength = 3;
            }

            return Task.FromResult(response);
        });
        var result = await client.DownloadAsync(Source, root.Combine("test.partial"), 3, null, "yt-dlp");
        Assert.IsTrue(result.Success, result.ErrorMessage);
        Assert.AreEqual(2, result.Attempts);
        Assert.AreEqual("abc", await File.ReadAllTextAsync(result.DestinationPath));
    }

    [TestMethod]
    public async Task CancellationDoesNotRetryOrLeavePackage()
    {
        using TestDirectory root = new();
        using var cts = new CancellationTokenSource();
        using var client = Client((_, token) =>
        {
            cts.Cancel();
            return Task.FromCanceled<HttpResponseMessage>(token);
        });
        var result = await client.DownloadAsync(Source, root.Combine("test.partial"), 3, null, "yt-dlp", cts.Token);
        Assert.IsTrue(result.Cancelled);
        Assert.AreEqual(1, result.Attempts);
        Assert.IsFalse(File.Exists(result.DestinationPath));
    }

    private static HttpResponseMessage PackageResponse() => new(HttpStatusCode.OK) { Content = new StringContent("abc") };

    private static FileDownloadService Client(Func<int, CancellationToken, Task<HttpResponseMessage>> respond) =>
        new(new TrustedDownloadSourcePolicy(), new TestLoggingService(), new Handler(respond),
            TimeSpan.FromMilliseconds(200), TimeSpan.FromMilliseconds(1));

    private sealed class Handler(Func<int, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        private int _attempt;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            respond(++_attempt, cancellationToken);
    }

    private sealed class Fixture : IDisposable, IDependencyVersionService, IFileDownloadService
    {
        private readonly TestDirectory _dir = new();
        public TestApplicationPathService Paths { get; }
        public string Package { get; }
        public DependencyDescriptor Descriptor { get; }
        public DependencyResolver Resolver { get; }
        public DependencyInstallerService Service { get; }
        public Action? OnActivated { get; set; }
        public Func<Task>? DuringDownload { get; set; }
        public int Transfers { get; private set; }

        public Fixture()
        {
            Paths = new(_dir.Root);
            Paths.InitializeAsync().GetAwaiter().GetResult();
            Package = _dir.Combine("fixture.bin");
            File.WriteAllText(Package, "2.0");
            Descriptor = Make("phase-five");
            var manifest = new TestManifestService(Descriptor, Make("second"));
            Resolver = new DependencyResolver(manifest, new TestSettingsService(new AppSettings { DownloadPath = Paths.DefaultDownloadDirectory }), Paths);
            Service = new DependencyInstallerService(manifest, Resolver, this, this, new SafeArchiveExtractor(),
                new HashVerificationService(), Paths, new TestLoggingService());
        }

        private DependencyDescriptor Make(string id) => new()
        {
            Id = id,
            DisplayName = id,
            Version = "2.0",
            MinimumVersion = "1.0",
            Architecture = "x64",
            DownloadUri = new Uri("https://example.invalid/test"),
            FileName = id + "-test.exe",
            ArchiveType = DependencyArchiveType.None,
            ExecutableRelativePath = id + "-test.exe",
            VersionArguments = ["--version"],
            VersionPattern = @"^(?<version>\d+\.\d+)$",
            Sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Package))),
            LicenseName = "Test",
            LicenseUri = new Uri("https://example.invalid/license"),
            SourceUri = new Uri("https://example.invalid/"),
            Required = true,
            UpdateChannel = "stable"
        };

        public string Slot(string name) => Path.Combine(Paths.ToolsDirectory, Descriptor.Id, name);

        public void Seed(string slot, string version)
        {
            Directory.CreateDirectory(Slot(slot));
            File.WriteAllText(Path.Combine(Slot(slot), Descriptor.ExecutableRelativePath), version);
        }

        public string Read(string slot) => File.ReadAllText(Path.Combine(Slot(slot), Descriptor.ExecutableRelativePath));

        public Task<DependencyInstallResult> ImportAsync(CancellationToken ct = default) =>
            Service.ImportOfflineAsync(Descriptor.Id, Package, cancellationToken: ct);

        public Task<DependencyValidationResult> ValidateAsync(DependencyDescriptor descriptor, string executablePath,
            CancellationToken cancellationToken = default)
        {
            string version = File.ReadAllText(executablePath);
            if (Path.GetDirectoryName(executablePath) == Slot("current") && version == "2.0")
            {
                OnActivated?.Invoke();
            }

            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new DependencyValidationResult(true, executablePath, DependencyVersion.Parse(version),
                true, AuthenticodeStatus.Unknown, [], null, null));
        }

        public async Task<FileDownloadResult> DownloadAsync(Uri source, string partialDestinationPath,
            long? expectedLength, IProgress<DependencyInstallProgress>? progress, string dependencyId,
            CancellationToken cancellationToken = default)
        {
            Transfers++;
            if (DuringDownload != null)
            {
                await DuringDownload();
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Copy(Package, partialDestinationPath);
            return new FileDownloadResult(true, false, partialDestinationPath, 3, 3, 1, null);
        }

        public void Dispose()
        {
            Resolver.Dispose();
            _dir.Dispose();
        }
    }
}

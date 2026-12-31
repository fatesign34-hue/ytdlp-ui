using System.IO.Compression;
using System.Text;
using IDM_UltraV3Pro.Downloads;
using IDM_UltraV3Pro.Logging;
using IDM_UltraV3Pro.Models;
using IDM_UltraV3Pro.Models.Dependencies;
using IDM_UltraV3Pro.Services.Dependencies;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IDM_UltraV3Pro.Tests;

[TestClass]
public sealed class SecurityAndUtilityTests
{
    [TestMethod]
    public async Task LogFlushWaitsForEarlierWritesWithoutClosingTheWriterAsync()
    {
        using TestDirectory directory = new();
        TestApplicationPathService paths = new(directory.Root);
        await using FileLoggingService log = new(paths);
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(15));

        await log.FlushAsync(timeout.Token);
        log.Information("Test", "first entry");
        await log.FlushAsync(timeout.Token);
        string first = await File.ReadAllTextAsync(log.CurrentLogFilePath, timeout.Token);
        StringAssert.Contains(first, "first entry");

        await AssertThrowsAsync<OperationCanceledException>(() => log.FlushAsync(new CancellationToken(true)));
        log.Information("Test", "second entry");
        await Task.WhenAll(log.FlushAsync(timeout.Token), log.FlushAsync(timeout.Token));
        string[] lines = Directory.EnumerateFiles(paths.LogsDirectory, "app-*.log")
            .Order(StringComparer.Ordinal)
            .SelectMany(File.ReadLines)
            .ToArray();
        Assert.AreEqual(2, lines.Length);
        StringAssert.EndsWith(lines[1], "second entry");
        Assert.AreEqual(2, log.GetRecentEntries().Count);
    }

    [TestMethod]
    public async Task FailedLogWriterReleasesPendingAndFutureFlushCallsAsync()
    {
        using TestDirectory directory = new();
        TestApplicationPathService paths = new(directory.Root);
        await using FileLoggingService log = new(paths);
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(15));
        Directory.CreateDirectory(log.CurrentLogFilePath);

        log.Information("Test", "cannot append to a directory");
        await AssertThrowsAsync<IOException>(() => log.FlushAsync(timeout.Token));
        await AssertThrowsAsync<IOException>(() => log.FlushAsync(timeout.Token));
    }

    [TestMethod]
    public void UrlValidatorAllowsOnlyAbsoluteHttpsNetworkUrls()
    {
        Assert.IsTrue(UrlValidator.TryValidateHttps("https://example.com/media?id=1", out Uri? uri, out _));
        Assert.AreEqual("example.com", uri!.Host);
        Assert.IsFalse(UrlValidator.TryValidateHttps("http://example.com/media", out _, out _));
        Assert.IsFalse(UrlValidator.TryValidateHttps("file:///C:/secret.txt", out _, out _));
        Assert.IsFalse(UrlValidator.TryValidateHttps("not a url", out _, out _));
    }

    [TestMethod]
    public void FileNameSanitizerHandlesReservedInvalidAndLongNames()
    {
        Assert.AreEqual("_CON.txt", FileNameSanitizer.Sanitize("CON.txt"));
        string sanitized = FileNameSanitizer.Sanitize("bad<name>?\0.mp4", maximumLength: 20);
        Assert.IsFalse(sanitized.Any(Path.GetInvalidFileNameChars().Contains));
        Assert.IsTrue(sanitized.Length <= 20);
        Assert.AreEqual("download", FileNameSanitizer.Sanitize("...", "download"));
    }

    [TestMethod]
    public void DependencyVersionComparisonAndHashCodesUseTheSameSemantics()
    {
        DependencyVersion shortVersion = DependencyVersion.Parse("1");
        DependencyVersion paddedVersion = DependencyVersion.Parse("v1.0.0");
        DependencyVersion prerelease = DependencyVersion.Parse("1.0.1-rc.1");
        DependencyVersion release = DependencyVersion.Parse("1.0.1");

        Assert.AreEqual(shortVersion, paddedVersion);
        Assert.AreEqual(shortVersion.GetHashCode(), paddedVersion.GetHashCode());
        Assert.IsTrue(prerelease < release);
        Assert.IsFalse(DependencyVersion.TryParse("latest", out _));
    }

    [TestMethod]
    public void FixedVersionPatternExtractsOnlyTheNamedVersionGroup()
    {
        DependencyVersion? version = DependencyVersionService.ParseVersion(
            "untrusted prefix 999.999\r\nfake-tool 1.2.3\r\n",
            @"(?m)^fake-tool\s+(?<version>\d+(?:\.\d+)*)$");

        Assert.IsNotNull(version);
        Assert.AreEqual("1.2.3", version.ToString());
    }

    [TestMethod]
    public void DenoVersionPatternAcceptsTheOfficialArchitectureSuffix()
    {
        DependencyVersion? version = DependencyVersionService.ParseVersion(
            "deno 2.8.1 (stable, release, x86_64-pc-windows-msvc)\r\n"
            + "v8 14.9.207.2-rusty\r\ntypescript 6.0.3\r\n",
            @"(?im)^deno (?<version>\d+(?:\.\d+){1,3})(?:\s|$)");

        Assert.IsNotNull(version);
        Assert.AreEqual("2.8.1", version.ToString());
    }

    [TestMethod]
    public async Task Sha256VerificationUsesTheExpectedDigestAsync()
    {
        using TestDirectory directory = new();
        string file = directory.Combine("payload.bin");
        await File.WriteAllBytesAsync(file, Encoding.UTF8.GetBytes("abc"));
        HashVerificationService service = new();

        string digest = await service.ComputeSha256Async(file);

        Assert.AreEqual("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", digest);
        Assert.IsTrue(await service.VerifySha256Async(file, digest.ToUpperInvariant()));
        Assert.IsFalse(await service.VerifySha256Async(file, new string('0', 64)));
    }

    [TestMethod]
    public async Task SafeArchiveExtractorStripsASingleRootAsync()
    {
        using TestDirectory directory = new();
        string archive = directory.Combine("safe.zip");
        using (ZipArchive zip = ZipFile.Open(archive, ZipArchiveMode.Create))
        {
            ZipArchiveEntry entry = zip.CreateEntry("package/bin/tool.exe");
            await using StreamWriter writer = new(entry.Open(), Encoding.UTF8);
            await writer.WriteAsync("fake");
        }

        string destination = directory.Combine("out");
        await new SafeArchiveExtractor().ExtractZipAsync(archive, destination, stripSingleRootDirectory: true);

        Assert.AreEqual("fake", await File.ReadAllTextAsync(Path.Combine(destination, "bin", "tool.exe")));
    }

    [TestMethod]
    public async Task SafeArchiveExtractorRejectsPathTraversalAsync()
    {
        using TestDirectory directory = new();
        string archive = directory.Combine("traversal.zip");
        using (ZipArchive zip = ZipFile.Open(archive, ZipArchiveMode.Create))
        {
            ZipArchiveEntry entry = zip.CreateEntry("../outside.txt");
            await using StreamWriter writer = new(entry.Open(), Encoding.UTF8);
            await writer.WriteAsync("escape");
        }

        string destination = directory.Combine("out");
        await AssertThrowsAsync<InvalidDataException>(() =>
            new SafeArchiveExtractor().ExtractZipAsync(archive, destination, stripSingleRootDirectory: false));
        Assert.IsFalse(File.Exists(directory.Combine("outside.txt")));
    }

    [TestMethod]
    public void TrustedSourcePolicyRejectsHttpCredentialsAndUnknownHosts()
    {
        TrustedDownloadSourcePolicy policy = new();
        Assert.IsTrue(policy.IsAllowedInitialUri(
            new Uri("https://github.com/yt-dlp/yt-dlp/releases/download/2026.06.09/yt-dlp.exe")));
        Assert.IsFalse(policy.IsAllowedInitialUri(
            new Uri("http://github.com/yt-dlp/yt-dlp/releases/download/x/yt-dlp.exe")));
        Assert.IsFalse(policy.IsAllowedInitialUri(
            new Uri("https://user:secret@github.com/yt-dlp/yt-dlp/releases/download/x/yt-dlp.exe")));
        Assert.IsFalse(policy.IsAllowedInitialUri(new Uri("https://example.com/yt-dlp.exe")));
    }

    [TestMethod]
    public void SensitiveLoggingRemovesCredentialsTokensCookiesAndUrlQueries()
    {
        string redacted = SensitiveDataRedactor.Redact(
            "Authorization: Bearer topsecret --cookies C:\\private\\cookies.txt " +
            "https://user:password@example.com/watch?v=abc&token=secret#fragment session=abcd");

        Assert.IsFalse(redacted.Contains("topsecret", StringComparison.Ordinal));
        Assert.IsFalse(redacted.Contains("cookies.txt", StringComparison.Ordinal));
        Assert.IsFalse(redacted.Contains("password", StringComparison.Ordinal));
        Assert.IsFalse(redacted.Contains("token=secret", StringComparison.Ordinal));
        Assert.IsFalse(redacted.Contains("session=abcd", StringComparison.Ordinal));
        Assert.IsTrue(redacted.Contains("https://example.com/watch?<redacted>", StringComparison.Ordinal));
    }

    [TestMethod]
    public void ProgressParserUsesStableMachineReadableFields()
    {
        bool parsed = YtDlpProgressParser.TryParse(
            YtDlpProgressParser.DownloadPrefix + "512|1024|256|2|3|4",
            out DownloadProgress progress);

        Assert.IsTrue(parsed);
        Assert.AreEqual(50d, progress.Percentage);
        Assert.AreEqual(512L, progress.DownloadedBytes);
        Assert.AreEqual(TimeSpan.FromSeconds(2), progress.EstimatedTimeRemaining);
        Assert.AreEqual(3, progress.CurrentFragment);
        Assert.AreEqual(4, progress.TotalFragments);
    }

    [TestMethod]
    public async Task CookieArgumentsKeepThePathAsASeparateArgumentAsync()
    {
        using TestDirectory directory = new();
        string cookieFile = directory.Combine("cookies with spaces;and-symbols.txt");
        await File.WriteAllTextAsync(cookieFile, "# Netscape HTTP Cookie File");
        AppSettings settings = new() { EnableCookie = true, CookieFile = cookieFile };
        TestApplicationPathService paths = new(directory.Root);
        await paths.InitializeAsync();

        await using ICookieArgumentLease lease =
            await new CookieArgumentProvider(paths, new TestLoggingService()).CreateArgumentsAsync(settings);

        Assert.AreEqual("--cookies", lease.Arguments[0]);
        Assert.AreNotEqual(cookieFile, lease.Arguments[1], ignoreCase: true);
        StringAssert.EndsWith(lease.Arguments[1], "cookies.txt");
    }

    private static async Task AssertThrowsAsync<TException>(Func<Task> action)
        where TException : Exception
    {
        try
        {
            await action();
            Assert.Fail($"Expected {typeof(TException).Name}.");
        }
        catch (TException)
        {
        }
    }
}

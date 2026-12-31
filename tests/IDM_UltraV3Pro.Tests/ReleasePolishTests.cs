using System.ComponentModel;
using System.Windows;
using IDM_UltraV3Pro.Downloads;
using IDM_UltraV3Pro.Infrastructure;
using IDM_UltraV3Pro.Processes;
using IDM_UltraV3Pro.Services.Paths;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IDM_UltraV3Pro.Tests;

[TestClass]
public sealed class ReleasePolishTests
{
    [TestMethod]
    public void AcceptanceFoldersAreFreshDoNotMigrateAndNeverUsePersonalDownloads()
    {
        var first = ApplicationPathService.CreateIsolated();
        var second = ApplicationPathService.CreateIsolated();
        var normal = new ApplicationPathService();
        try
        {
            Assert.AreNotEqual(first.UserRootDirectory, second.UserRootDirectory);
            Assert.IsFalse(normal.IsIsolated);
            foreach (var paths in new[] { first, second })
            {
                Assert.IsTrue(paths.IsIsolated);
                Assert.AreEqual(paths.UserRootDirectory, paths.LegacyRootDirectory);
                Assert.AreNotEqual(normal.UserRootDirectory, paths.UserRootDirectory);
                Assert.AreNotEqual(normal.DefaultDownloadDirectory, paths.DefaultDownloadDirectory);
                Assert.IsFalse(Directory.Exists(paths.UserRootDirectory));
                foreach (string path in new[] { paths.SettingsFilePath, paths.HistoryFilePath, paths.StatisticsFilePath,
                             paths.DefaultDownloadDirectory, paths.ToolsDirectory, paths.LogsDirectory })
                {
                    StringAssert.StartsWith(path, paths.UserRootDirectory + Path.DirectorySeparatorChar);
                }
            }
        }
        finally
        {
            foreach (var paths in new[] { first, second })
            {
                var parent = Directory.GetParent(paths.UserRootDirectory)!;
                if (parent.Name.StartsWith("ytdlp-ui-acceptance-", StringComparison.Ordinal))
                {
                    parent.Delete(false);
                }
            }
        }
    }

    [TestMethod]
    public void ClientScalingKeepsNormalTextAndFloorsOnlyAtExtremeSizes()
    {
        var floor = new Size(944, 440);
        Assert.AreEqual(1d, WindowViewport.ScaleFor(new Size(1200, 700), floor));
        Assert.AreEqual(0.9d, WindowViewport.ScaleFor(new Size(944, 396), floor), 0.00001);
        Assert.AreEqual(0.8d, WindowViewport.ScaleFor(new Size(625, 282), floor));
        Assert.AreEqual(1d, WindowViewport.ScaleFor(floor, floor));
    }

    [TestMethod]
    public void PreflightErrorsRetainTheLanguageKeyAndTheSpecificCause()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var (detail, expected) in new[]
                 {
                     ("Sign in to confirm you are not a bot", "YtVerify"),
                     ("Connection reset by peer", "YtReset"),
                     ("SSL: CERTIFICATE_VERIFY_FAILED", "YtTls"),
                     ("TLS handshake failed", "YtHandshake"),
                     ("HTTP Error 403: Forbidden", "YtForbidden"),
                     ("Unable to download video data: HTTP Error 403", "YtMediaForbidden")
                 })
        {
            var input = new ProcessResult(1, "", "ERROR: " + detail, now, now, TimeSpan.Zero, false, false, true, false, null);
            var (code, key) = YouTubeFailure.ClassifyKey(input);
            var issue = new MediaPreflightException(code, key);
            Assert.AreEqual(expected, issue.MessageKey);
            Assert.AreEqual(YouTubeFailure.Classify(input).Message, issue.Message);
            foreach (var language in UiText.Languages)
            {
                Assert.IsTrue(UiText.Load(language.Code).ContainsKey(issue.MessageKey));
            }
        }
    }

    private static void Check(string expected, string diagnostic)
    {
        var now = DateTimeOffset.UtcNow;
        var result = new ProcessResult(1, "", "WARNING: cookies required\nERROR: " + diagnostic
            + " https://example.invalid/?test=private_marker", now, now, TimeSpan.Zero, false, false, true, false, null);
        var (code, message) = YouTubeFailure.Classify(result);
        Assert.AreEqual(expected, code, diagnostic);
        Assert.IsTrue(YouTubeFailure.StopsDownload(code));
        Assert.IsFalse(message.Contains("private_marker", StringComparison.Ordinal));
    }

    [TestMethod]
    public void HandshakeRequiresExplicitEvidence()
    {
        Check("network_reset", "[WinError 10054] Connection reset by peer");
        Check("network_tls", "TLS handshake failed: Connection reset by peer");
        Check("network_tls", "curl: (35) schannel: failed to receive handshake");
        Check("network_tls", "SSL: CERTIFICATE_VERIFY_FAILED");
    }

    [TestMethod]
    public void ExplicitProxyErrorsTakePrecedenceOverNestedFailures()
    {
        Check("network_proxy", "ProxyError: [SSL: WRONG_VERSION_NUMBER]");
        Check("network_proxy", "HTTP 407 Proxy Authentication Required");
        Check("network_proxy", "curl: (5) Could not resolve proxy: example.invalid");
    }

    [TestMethod]
    public void ResolverAndNetworkFailuresAreNotAuthenticationFailures()
    {
        Check("network_dns", "curl: (6) Could not resolve host: example.invalid");
        Check("network_timeout", "curl: (28) Operation timed out");
        Check("network_reset", "Failed to establish a new connection: connection refused");
    }

    [TestMethod]
    public void IncompleteYouTubeReadsUseRecoveryGuidanceWithoutHidingOtherFailures()
    {
        var now = DateTimeOffset.UtcNow;
        (string Code, string Key) Classify(string diagnostic) =>
            YouTubeFailure.ClassifyKey(new ProcessResult(1, "", diagnostic, now, now, TimeSpan.Zero, false, false, true, false, null));

        foreach (string detail in new[]
                 {
                     "ERROR: [download] Got error: 4096 bytes read, 512 more expected. Giving up after 4 retries",
                     "ERROR: [download] Got error: 1024 bytes read. Giving up after 4 retries",
                     "ERROR: \r[download] Got error: 16384 bytes read, 1032192 more expected. Giving up after 1 retries",
                     "ERROR: \r\n[download] Got error: 4096 bytes read, 512 more expected. Giving up after 4 retries",
                     "ERROR: IncompleteRead(125 bytes read, 200 more expected)"
                 })
        {
            var (code, key) = Classify(detail);
            Assert.AreEqual("network_incomplete", code);
            Assert.AreEqual("YtIncomplete", key);
            Check(code, detail[7..]);
            foreach (var locale in UiText.Languages)
            {
                Assert.IsTrue(UiText.Load(locale.Code).ContainsKey(key), locale.Code);
            }
        }

        const string warning = "WARNING: [download] Got error: 12 bytes read, 22 more expected\nERROR: ";
        Assert.AreEqual("http_403", Classify(warning + "HTTP Error 403").Code);
        Assert.AreEqual("http_429", Classify(warning + "HTTP Error 429").Code);
        Assert.AreEqual("authentication_required", Classify(warning + "Sign in to view this video").Code);
        Assert.AreEqual("network_tls", Classify(warning + "certificate verify failed").Code);
        Assert.AreEqual("http_403", Classify("ERROR: \r\n[download] Got error: HTTP Error 403: Forbidden").Code);
        Assert.AreEqual("yt_dlp_failed", Classify("ERROR:\nWARNING: cookies required").Code);
        Assert.AreEqual("video_unavailable", Classify("ERROR: Video unavailable\n[download] Got error: 22 bytes read, 512 more expected").Code);
        Assert.AreEqual("yt_dlp_failed", Classify("ERROR: Unsupported format: bytes read").Code);
    }

    [TestMethod]
    public void SiteLimitsAndAccountIssuesHaveDifferentRemedies()
    {
        Check("http_403", "HTTP Error 403: Forbidden");
        Check("http_429", "HTTP 429: rate limited");
        Check("verification_required", "Sign in to confirm you are not a bot");
        Check("authentication_required", "Sign in to view this video");
        Check("cookie_error", "Your cookies are no longer valid. Please sign in.");
    }

    [TestMethod]
    public void MonitorWorkAreaIsConvertedFromPixelsOnlyOnce()
    {
        var desired = new Size(1220, 760);
        Assert.AreEqual(new Size(960, 492), WindowWorkArea.Limit(desired, new Size(1920, 984), new DpiScale(2, 2)));
        Assert.AreEqual(new Size(1092, 581), WindowWorkArea.Limit(desired, new Size(1366, 727), new DpiScale(1.25, 1.25)));
        Assert.AreEqual(desired, WindowWorkArea.Limit(desired, new Size(2560, 1440), new DpiScale(1.5, 1.5)));
    }

    [TestMethod]
    public void OpeningAMissingOutputDoesNotCallTheShell()
    {
        using var directory = new TestDirectory();
        int calls = 0;
        Assert.AreEqual("MissingFile", OutputLauncher.TryOpen(directory.Combine("missing.mp4"), false, _ => true, _ => calls++));
        Assert.AreEqual("MissingFolder", OutputLauncher.TryOpen(null, true, _ => true, _ => calls++));
        Assert.AreEqual("MissingFile", OutputLauncher.TryOpen("https://example.invalid", false, _ => true, _ => calls++));
        Assert.AreEqual(0, calls);
    }

    [TestMethod]
    public void MissingPlayerDoesNotPreventOpeningTheFolder()
    {
        using var directory = new TestDirectory();
        string path = directory.Combine("sample.mp4");
        File.WriteAllBytes(path, []);
        string? opened = null;
        Assert.AreEqual("NoDefaultApp", OutputLauncher.TryOpen(path, false, ext => ext != ".mp4", p => opened = p));
        Assert.IsNull(opened);
        Assert.IsNull(OutputLauncher.TryOpen(directory.Root, true, _ => false, p => opened = p));
        Assert.AreEqual(directory.Root, opened);
        Assert.IsNull(OutputLauncher.TryOpen(path, false, _ => true, p => opened = p));
        Assert.AreEqual(path, opened);
    }

    [TestMethod]
    public void ShellAssociationFailureDiffersFromCancellationAndAccessDenied()
    {
        using var directory = new TestDirectory();
        string path = directory.Combine("sample.webm");
        File.WriteAllBytes(path, []);
        string? TryError(int code) => OutputLauncher.TryOpen(path, false, _ => true, _ => throw new Win32Exception(code));
        Assert.AreEqual("NoDefaultApp", TryError(1155));
        Assert.AreEqual("OpenFailed", TryError(5));
        Assert.IsNull(TryError(1223));
    }
}

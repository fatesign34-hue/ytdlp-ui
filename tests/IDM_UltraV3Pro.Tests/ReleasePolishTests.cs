using System.ComponentModel;
using System.Windows;
using IDM_UltraV3Pro.Downloads;
using IDM_UltraV3Pro.Infrastructure;
using IDM_UltraV3Pro.Processes;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IDM_UltraV3Pro.Tests;

[TestClass]
public sealed class ReleasePolishTests
{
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

using System.Text.Json;
using IDM_UltraV3Pro.Processes;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IDM_UltraV3Pro.Tests;

[TestClass]
public sealed class ProcessRunnerTests
{
    [TestMethod]
    public async Task ArgumentListPreservesMetacharactersWithoutExecutingThemAsync()
    {
        using TestDirectory directory = new();
        string sentinel = directory.Combine("should-not-exist.txt");
        string injection = $"; New-Item -Path '{sentinel}' ;";
        string url = "https://example.com/watch?v=one&next=$(Write-Output hacked)";
        ProcessRunner runner = new();

        ProcessResult result = await runner.RunAsync(new ProcessRequest
        {
            FileName = GetFakeToolPath(),
            Arguments = new[] { "echo-args", injection, url, "quoted \"value\"", "space value" },
            Timeout = TimeSpan.FromSeconds(10)
        });

        Assert.IsTrue(result.IsSuccess, result.StandardError);
        string[]? echoed = JsonSerializer.Deserialize<string[]>(result.StandardOutput.Trim());
        CollectionAssert.AreEqual(new[] { injection, url, "quoted \"value\"", "space value" }, echoed);
        Assert.IsFalse(File.Exists(sentinel));
    }

    [TestMethod]
    public async Task ConcurrentStdoutAndStderrReadingDoesNotDeadlockAsync()
    {
        ProcessRunner runner = new();

        ProcessResult result = await runner.RunAsync(new ProcessRequest
        {
            FileName = GetFakeToolPath(),
            Arguments = new[] { "flood", "20000" },
            Timeout = TimeSpan.FromSeconds(30),
            MaximumCapturedCharacters = 32 * 1024
        });

        Assert.IsTrue(result.IsSuccess, $"stderr: {result.StandardError}");
        Assert.IsTrue(result.OutputWasTruncated);
        Assert.IsTrue(result.StandardOutput.Contains("stdout-", StringComparison.Ordinal));
        Assert.IsTrue(result.StandardError.Contains("stderr-", StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task TimeoutTerminatesTheProcessTreeAndReturnsStructuredStatusAsync()
    {
        ProcessRunner runner = new();

        ProcessResult result = await runner.RunAsync(new ProcessRequest
        {
            FileName = GetFakeToolPath(),
            Arguments = new[] { "sleep", "5000" },
            Timeout = TimeSpan.FromMilliseconds(150)
        });

        Assert.IsTrue(result.Started);
        Assert.IsTrue(result.TimedOut);
        Assert.IsFalse(result.WasCancelled);
        Assert.IsFalse(result.IsSuccess);
        Assert.IsTrue(result.Duration < TimeSpan.FromSeconds(5));
    }

    [TestMethod]
    public async Task CallerCancellationTerminatesTheProcessTreeAsync()
    {
        ProcessRunner runner = new();
        using CancellationTokenSource cancellation = new(TimeSpan.FromMilliseconds(150));

        ProcessResult result = await runner.RunAsync(
            new ProcessRequest
            {
                FileName = GetFakeToolPath(),
                Arguments = new[] { "sleep", "5000" },
                Timeout = TimeSpan.FromSeconds(30)
            },
            cancellationToken: cancellation.Token);

        Assert.IsTrue(result.Started);
        Assert.IsTrue(result.WasCancelled);
        Assert.IsFalse(result.TimedOut);
        Assert.IsFalse(result.IsSuccess);
    }

    [TestMethod]
    public async Task StartFailureIsReturnedInsteadOfThrownAsync()
    {
        ProcessResult result = await new ProcessRunner().RunAsync(new ProcessRequest
        {
            FileName = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "missing.exe"),
            Arguments = Array.Empty<string>(),
            Timeout = TimeSpan.FromSeconds(1)
        });

        Assert.IsFalse(result.Started);
        Assert.IsNotNull(result.StartError);
        Assert.IsFalse(result.IsSuccess);
    }

    private static string GetFakeToolPath()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "FakeTool", "IDM_UltraV3Pro.FakeTool.exe");
        Assert.IsTrue(File.Exists(path), $"The fake tool was not copied to '{path}'.");
        return path;
    }
}

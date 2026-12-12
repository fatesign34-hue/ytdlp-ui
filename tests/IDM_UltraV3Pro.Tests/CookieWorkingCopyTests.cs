using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using IDM_UltraV3Pro.Downloads;
using IDM_UltraV3Pro.Models;
using IDM_UltraV3Pro.Models.Dependencies;
using IDM_UltraV3Pro.Processes;
using IDM_UltraV3Pro.Services.Dependencies;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IDM_UltraV3Pro.Tests;

[TestClass]
public sealed class CookieWorkingCopyTests
{
    private const string MetadataJson = """
        {
          "title": "offline cookie test",
          "formats": []
        }
        """;

    private static readonly byte[] TestCookieBytes = Encoding.UTF8.GetBytes(
        "# Netscape HTTP Cookie File\n" +
        ".example.invalid\tTRUE\t/\tFALSE\t2147483647\ttest_cookie\toriginal-test-value\n");

    [TestMethod]
    public async Task CookieSourceFileIsNeverPassedDirectlyToYtDlp()
    {
        using TestDirectory directory = new();
        string sourcePath = await CreateSourceCookieAsync(directory);
        string? observedCookiePath = null;
        CallbackProcessRunner runner = new((request, _, _) =>
        {
            observedCookiePath = GetCookiePath(request);
            return Task.FromResult(SuccessResult(MetadataJson));
        });
        EngineHarness harness = await CreateHarnessAsync(directory, sourcePath, runner);

        await harness.Engine.GetMediaInfoAsync(CreateTask(directory.Root));

        Assert.IsNotNull(observedCookiePath);
        Assert.AreNotEqual(
            Path.GetFullPath(sourcePath),
            Path.GetFullPath(observedCookiePath),
            ignoreCase: true,
            "The configured source Cookie file must never be passed to yt-dlp.");
    }

    [TestMethod]
    public async Task CookieWorkingCopyContainsOriginalBytes()
    {
        using TestDirectory directory = new();
        string sourcePath = await CreateSourceCookieAsync(directory);
        byte[]? observedBytes = null;
        CallbackProcessRunner runner = new(async (request, _, cancellationToken) =>
        {
            observedBytes = await File.ReadAllBytesAsync(GetCookiePath(request), cancellationToken);
            return SuccessResult(MetadataJson);
        });
        EngineHarness harness = await CreateHarnessAsync(directory, sourcePath, runner);

        await harness.Engine.GetMediaInfoAsync(CreateTask(directory.Root));

        CollectionAssert.AreEqual(TestCookieBytes, observedBytes);
    }

    [TestMethod]
    public async Task CookieSourceRemainsUnchangedWhenRunnerMutatesWorkingCopy()
    {
        using TestDirectory directory = new();
        string sourcePath = await CreateSourceCookieAsync(directory);
        byte[] sourceHashBefore = await ComputeSha256Async(sourcePath);
        CallbackProcessRunner runner = new(async (request, _, cancellationToken) =>
        {
            await File.WriteAllTextAsync(
                GetCookiePath(request),
                "runner replaced the working Cookie jar",
                cancellationToken);
            return SuccessResult(MetadataJson);
        });
        EngineHarness harness = await CreateHarnessAsync(directory, sourcePath, runner);

        await harness.Engine.GetMediaInfoAsync(CreateTask(directory.Root));

        byte[] sourceHashAfter = await ComputeSha256Async(sourcePath);
        CollectionAssert.AreEqual(
            sourceHashBefore,
            sourceHashAfter,
            "The configured source Cookie file must remain byte-for-byte unchanged.");
    }

    [TestMethod]
    public async Task CookieWorkingCopyDeletedAfterSuccess()
    {
        using TestDirectory directory = new();
        string sourcePath = await CreateSourceCookieAsync(directory);
        string? workingPath = null;
        CallbackProcessRunner runner = new((request, _, _) =>
        {
            workingPath = GetCookiePath(request);
            return Task.FromResult(SuccessResult(MetadataJson));
        });
        EngineHarness harness = await CreateHarnessAsync(directory, sourcePath, runner);

        await harness.Engine.GetMediaInfoAsync(CreateTask(directory.Root));

        Assert.IsNotNull(workingPath);
        Assert.IsFalse(File.Exists(workingPath), "The per-invocation working Cookie file must be deleted.");
    }

    [TestMethod]
    public async Task CookieWorkingCopyDeletedAfterFailure()
    {
        using TestDirectory directory = new();
        string sourcePath = await CreateSourceCookieAsync(directory);
        string? workingPath = null;
        CallbackProcessRunner runner = new((request, _, _) =>
        {
            workingPath = GetCookiePath(request);
            return Task.FromResult(FailureResult("offline failure"));
        });
        EngineHarness harness = await CreateHarnessAsync(directory, sourcePath, runner);

        await AssertThrowsAsync<InvalidOperationException>(() =>
            harness.Engine.GetMediaInfoAsync(CreateTask(directory.Root)));

        Assert.IsNotNull(workingPath);
        Assert.IsFalse(File.Exists(workingPath), "Failure must still clean the working Cookie file.");
    }

    [TestMethod]
    public async Task CookieWorkingCopyDeletedAfterCancellation()
    {
        using TestDirectory directory = new();
        string sourcePath = await CreateSourceCookieAsync(directory);
        string? workingPath = null;
        TaskCompletionSource<bool> started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        CallbackProcessRunner runner = new(async (request, _, cancellationToken) =>
        {
            workingPath = GetCookiePath(request);
            started.TrySetResult(true);
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return SuccessResult(MetadataJson);
        });
        EngineHarness harness = await CreateHarnessAsync(directory, sourcePath, runner);
        using CancellationTokenSource cancellation = new();

        Task<MediaInfo?> operation = harness.Engine.GetMediaInfoAsync(
            CreateTask(directory.Root),
            cancellation.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        await AssertCancelledAsync(operation);

        Assert.IsNotNull(workingPath);
        Assert.IsFalse(File.Exists(workingPath), "Cancellation must still clean the working Cookie file.");
    }

    [TestMethod]
    public async Task ConcurrentCookieInvocationsUseDifferentWorkingFiles()
    {
        using TestDirectory directory = new();
        string sourcePath = await CreateSourceCookieAsync(directory);
        ConcurrentQueue<string> workingPaths = new();
        TaskCompletionSource<bool> bothStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int invocationCount = 0;
        CallbackProcessRunner runner = new(async (request, _, cancellationToken) =>
        {
            workingPaths.Enqueue(GetCookiePath(request));
            if (Interlocked.Increment(ref invocationCount) == 2)
            {
                bothStarted.TrySetResult(true);
            }

            await bothStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
            return SuccessResult(MetadataJson);
        });
        EngineHarness harness = await CreateHarnessAsync(directory, sourcePath, runner);

        await Task.WhenAll(
            harness.Engine.GetMediaInfoAsync(CreateTask(directory.Root)),
            harness.Engine.GetMediaInfoAsync(CreateTask(directory.Root)));

        string[] paths = workingPaths.ToArray();
        Assert.AreEqual(2, paths.Length);
        Assert.AreEqual(
            2,
            paths.Distinct(StringComparer.OrdinalIgnoreCase).Count(),
            "Concurrent yt-dlp invocations must not share one writable Cookie jar.");
    }

    [TestMethod]
    public async Task DownloadInvocationUsesPrivateWorkingCopyAndCleansIt()
    {
        using TestDirectory directory = new();
        string sourcePath = await CreateSourceCookieAsync(directory);
        string? workingPath = null;
        CallbackProcessRunner runner = new((request, _, _) =>
        {
            workingPath = GetCookiePath(request);
            return Task.FromResult(FailureResult("offline download failure"));
        });
        EngineHarness harness = await CreateHarnessAsync(directory, sourcePath, runner);
        using DownloadTask task = CreateTask(directory.Root);
        task.CommitOutputStem("offline cookie test");

        await harness.Engine.DownloadAsync(task);

        Assert.IsNotNull(workingPath);
        Assert.AreNotEqual(Path.GetFullPath(sourcePath), Path.GetFullPath(workingPath), ignoreCase: true);
        Assert.IsFalse(File.Exists(workingPath), "Download failure must clean its private Cookie working file.");
    }

    [TestMethod]
    public async Task MetadataAndDownloadUseSeparateWorkingCopies()
    {
        using TestDirectory directory = new();
        string sourcePath = await CreateSourceCookieAsync(directory);
        List<string> observedPaths = new();
        CallbackProcessRunner runner = new((request, _, _) =>
        {
            observedPaths.Add(GetCookiePath(request));
            return Task.FromResult(request.Arguments.Contains("--dump-single-json", StringComparer.Ordinal)
                ? SuccessResult(MetadataJson)
                : FailureResult("offline download failure"));
        });
        EngineHarness harness = await CreateHarnessAsync(directory, sourcePath, runner);
        using DownloadTask task = CreateTask(directory.Root);

        await harness.Engine.GetMediaInfoAsync(task);
        task.CommitOutputStem("offline cookie test");
        await harness.Engine.DownloadAsync(task);

        Assert.AreEqual(2, observedPaths.Count);
        Assert.AreNotEqual(observedPaths[0], observedPaths[1], ignoreCase: true);
        Assert.IsTrue(observedPaths.All(path => !File.Exists(path)));
    }

    [TestMethod]
    public async Task DisabledCookieModeCreatesNoWorkingCopy()
    {
        using TestDirectory directory = new();
        TestApplicationPathService paths = new(directory.Root);
        await paths.InitializeAsync();
        CookieArgumentProvider provider = new(paths, new TestLoggingService());
        AppSettings settings = new()
        {
            EnableCookie = false,
            CookieFile = directory.Combine("missing source.txt")
        };

        await using ICookieArgumentLease lease = await provider.CreateArgumentsAsync(settings);

        Assert.AreEqual(0, lease.Arguments.Count);
        Assert.IsFalse(Directory.Exists(Path.Combine(paths.TempDirectory, "Cookies")));
    }

    [TestMethod]
    public async Task BrowserCookieModeCreatesNoWorkingCopy()
    {
        using TestDirectory directory = new();
        TestApplicationPathService paths = new(directory.Root);
        await paths.InitializeAsync();
        string browserRoot = directory.Combine("FakeBrowserProfile");
        Directory.CreateDirectory(browserRoot);
        CookieArgumentProvider provider = CreateProviderWithBrowser(paths, new TestLoggingService(), browserRoot);
        AppSettings settings = new()
        {
            EnableCookie = true,
            CookieFile = string.Empty,
            BrowserCookieSource = "edge"
        };

        await using ICookieArgumentLease lease = await provider.CreateArgumentsAsync(settings);

        CollectionAssert.AreEqual(
            new[] { "--cookies-from-browser", "edge" },
            lease.Arguments.ToArray());
        Assert.IsFalse(Directory.Exists(Path.Combine(paths.TempDirectory, "Cookies")));
    }

    [TestMethod]
    public async Task CookieFileStillTakesPriorityOverBrowserSource()
    {
        using TestDirectory directory = new();
        string sourcePath = await CreateSourceCookieAsync(directory);
        TestApplicationPathService paths = new(directory.Root);
        await paths.InitializeAsync();
        string browserRoot = directory.Combine("FakeBrowserProfile");
        Directory.CreateDirectory(browserRoot);
        CookieArgumentProvider provider = CreateProviderWithBrowser(paths, new TestLoggingService(), browserRoot);
        AppSettings settings = new()
        {
            EnableCookie = true,
            CookieFile = sourcePath,
            BrowserCookieSource = "edge"
        };

        await using ICookieArgumentLease lease = await provider.CreateArgumentsAsync(settings);

        Assert.AreEqual("--cookies", lease.Arguments[0]);
        Assert.IsFalse(lease.Arguments.Contains("--cookies-from-browser", StringComparer.Ordinal));
        Assert.AreNotEqual(sourcePath, lease.Arguments[1], ignoreCase: true);
    }

    [TestMethod]
    public async Task MissingSourceCookieStillReturnsExistingCookieConfigurationError()
    {
        using TestDirectory directory = new();
        string missingSource = directory.Combine("missing cookies.txt");
        CallbackProcessRunner runner = new((_, _, _) =>
            throw new AssertFailedException("The process runner must not start for a missing Cookie source."));
        EngineHarness harness = await CreateHarnessAsync(directory, missingSource, runner);
        using DownloadTask task = CreateTask(directory.Root);
        task.CommitOutputStem("offline cookie test");

        DownloadEngineResult result = await harness.Engine.DownloadAsync(task);

        Assert.AreEqual(DownloadEngineOutcome.Failed, result.Outcome);
        Assert.AreEqual("cookie_configuration", result.ErrorCode);
        Assert.IsNotNull(result.ErrorMessage);
        Assert.IsFalse(
            result.ErrorMessage.Contains(missingSource, StringComparison.OrdinalIgnoreCase),
            "Cookie configuration diagnostics must not expose the configured source path.");
        string cookieRoot = Path.Combine(harness.Paths.TempDirectory, "Cookies");
        Assert.AreEqual(0, Directory.Exists(cookieRoot)
            ? Directory.EnumerateDirectories(cookieRoot).Count()
            : 0);
    }

    [TestMethod]
    public async Task SensitiveLogsDoNotContainCookieContentsOrPaths()
    {
        using TestDirectory directory = new();
        string sourcePath = await CreateSourceCookieAsync(directory);
        TestApplicationPathService paths = new(directory.Root);
        await paths.InitializeAsync();
        TestLoggingService logging = new();
        CookieArgumentProvider provider = new(paths, logging);
        AppSettings settings = new() { EnableCookie = true, CookieFile = sourcePath };
        string workingPath;

        await using (ICookieArgumentLease lease = await provider.CreateArgumentsAsync(settings))
        {
            workingPath = lease.Arguments[1];
        }

        string logText = string.Join(
            Environment.NewLine,
            logging.GetRecentEntries().Select(entry => entry.Message + " " + entry.ExceptionType));
        Assert.IsFalse(logText.Contains("original-test-value", StringComparison.Ordinal));
        Assert.IsFalse(logText.Contains(sourcePath, StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(logText.Contains(workingPath, StringComparison.OrdinalIgnoreCase));
    }

    [TestMethod]
    public async Task CookieWorkingCopyDeletedWhenRunnerThrows()
    {
        using TestDirectory directory = new();
        string sourcePath = await CreateSourceCookieAsync(directory);
        string? workingPath = null;
        CallbackProcessRunner runner = new((request, _, _) =>
        {
            workingPath = GetCookiePath(request);
            throw new InvalidOperationException("offline runner exception");
        });
        EngineHarness harness = await CreateHarnessAsync(directory, sourcePath, runner);

        await AssertThrowsAsync<InvalidOperationException>(() =>
            harness.Engine.GetMediaInfoAsync(CreateTask(directory.Root)));

        Assert.IsNotNull(workingPath);
        Assert.IsFalse(File.Exists(workingPath));
    }

    [TestMethod]
    public async Task CookieWorkingCopyDeletedAfterMetadataParseError()
    {
        using TestDirectory directory = new();
        string sourcePath = await CreateSourceCookieAsync(directory);
        string? workingPath = null;
        CallbackProcessRunner runner = new((request, _, _) =>
        {
            workingPath = GetCookiePath(request);
            return Task.FromResult(SuccessResult("not-json"));
        });
        EngineHarness harness = await CreateHarnessAsync(directory, sourcePath, runner);

        await AssertThrowsAsync<InvalidDataException>(() =>
            harness.Engine.GetMediaInfoAsync(CreateTask(directory.Root)));

        Assert.IsNotNull(workingPath);
        Assert.IsFalse(File.Exists(workingPath));
    }

    [TestMethod]
    public async Task CookieWorkingCopyDeletedAfterTimeoutResult()
    {
        using TestDirectory directory = new();
        string sourcePath = await CreateSourceCookieAsync(directory);
        string? workingPath = null;
        CallbackProcessRunner runner = new((request, _, _) =>
        {
            workingPath = GetCookiePath(request);
            return Task.FromResult(TimeoutResult());
        });
        EngineHarness harness = await CreateHarnessAsync(directory, sourcePath, runner);

        await AssertThrowsAsync<InvalidOperationException>(() =>
            harness.Engine.GetMediaInfoAsync(CreateTask(directory.Root)));

        Assert.IsNotNull(workingPath);
        Assert.IsFalse(File.Exists(workingPath));
    }

    [TestMethod]
    public async Task DownloadCancellationCleansWorkingCopy()
    {
        using TestDirectory directory = new();
        string sourcePath = await CreateSourceCookieAsync(directory);
        string? workingPath = null;
        TaskCompletionSource<bool> started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        CallbackProcessRunner runner = new(async (request, _, cancellationToken) =>
        {
            workingPath = GetCookiePath(request);
            started.TrySetResult(true);
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                return SuccessResult(string.Empty);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return CancelledResult();
            }
        });
        EngineHarness harness = await CreateHarnessAsync(directory, sourcePath, runner);
        using DownloadTask task = CreateTask(directory.Root);
        task.CommitOutputStem("offline cookie test");
        using CancellationTokenSource cancellation = new();

        Task<DownloadEngineResult> operation = harness.Engine.DownloadAsync(
            task,
            cancellationToken: cancellation.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        DownloadEngineResult result = await operation;

        Assert.AreEqual(DownloadEngineOutcome.Cancelled, result.Outcome);
        Assert.IsNotNull(workingPath);
        Assert.IsFalse(File.Exists(workingPath));
    }

    [TestMethod]
    public async Task CleanupFailureDoesNotFailRequestAndStaleCopyIsRemovedLater()
    {
        using TestDirectory directory = new();
        string sourcePath = await CreateSourceCookieAsync(directory);
        string? workingPath = null;
        FileStream? deletionBlocker = null;
        CallbackProcessRunner runner = new((request, _, _) =>
        {
            workingPath = GetCookiePath(request);
            deletionBlocker = new FileStream(
                workingPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read);
            return Task.FromResult(SuccessResult(MetadataJson));
        });
        EngineHarness harness = await CreateHarnessAsync(directory, sourcePath, runner);

        MediaInfo? metadata;
        try
        {
            metadata = await harness.Engine.GetMediaInfoAsync(CreateTask(directory.Root));
        }
        finally
        {
            deletionBlocker?.Dispose();
        }

        Assert.IsNotNull(metadata);
        Assert.IsNotNull(workingPath);
        Assert.IsTrue(File.Exists(workingPath));
        Assert.IsTrue(harness.Logging.GetRecentEntries().Any(entry =>
            entry.Level == IDM_UltraV3Pro.Logging.LogLevel.Warning
            && entry.Message.Contains("清理失败", StringComparison.Ordinal)));

        string workingDirectory = Path.GetDirectoryName(workingPath)!;
        Directory.SetLastWriteTimeUtc(workingDirectory, DateTime.UtcNow.AddDays(-8));
        _ = new CookieArgumentProvider(harness.Paths, harness.Logging);

        Assert.IsFalse(Directory.Exists(workingDirectory));
    }

    private static async Task<EngineHarness> CreateHarnessAsync(
        TestDirectory directory,
        string sourceCookiePath,
        IProcessRunner processRunner)
    {
        TestApplicationPathService paths = new(directory.Root);
        await paths.InitializeAsync();
        TestLoggingService logging = new();
        AppSettings settings = new()
        {
            DownloadPath = directory.Root,
            EnableCookie = true,
            CookieFile = sourceCookiePath
        };

        YtDlpDownloadEngine engine = new(
            new StubDependencyResolver(directory.Root),
            new TestSettingsService(settings),
            paths,
            processRunner,
            new CookieArgumentProvider(paths, logging),
            logging);
        return new EngineHarness(engine, paths, logging);
    }

    private static async Task<string> CreateSourceCookieAsync(TestDirectory directory)
    {
        string path = directory.Combine("source cookies.txt");
        await File.WriteAllBytesAsync(path, TestCookieBytes);
        return path;
    }

    private static CookieArgumentProvider CreateProviderWithBrowser(
        TestApplicationPathService paths,
        TestLoggingService logging,
        string browserRoot) =>
        new(
            paths,
            logging,
            new Dictionary<string, Func<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["edge"] = () => browserRoot
            });

    private static DownloadTask CreateTask(string root) => new()
    {
        Url = "https://example.invalid/watch?v=offline",
        Title = "example.invalid",
        SaveFolder = root,
        EngineType = DownloadEngineType.YtDlp,
        DownloadMode = DownloadMode.Video
    };

    private static string GetCookiePath(ProcessRequest request)
    {
        int index = request.Arguments.ToList().IndexOf("--cookies");
        Assert.IsTrue(index >= 0, "Expected the file-based --cookies argument.");
        Assert.IsTrue(index + 1 < request.Arguments.Count, "Expected a path after --cookies.");
        return request.Arguments[index + 1];
    }

    private static async Task<byte[]> ComputeSha256Async(string path)
    {
        await using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return await SHA256.HashDataAsync(stream);
    }

    private static async Task AssertCancelledAsync(Task operation)
    {
        try
        {
            await operation;
            Assert.Fail("Expected cancellation.");
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static async Task AssertThrowsAsync<TException>(Func<Task> operation)
        where TException : Exception
    {
        try
        {
            await operation();
            Assert.Fail($"Expected {typeof(TException).Name}.");
        }
        catch (TException)
        {
        }
    }

    private static ProcessResult SuccessResult(string output)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        return new ProcessResult(
            0,
            output,
            string.Empty,
            now,
            now,
            TimeSpan.Zero,
            WasCancelled: false,
            TimedOut: false,
            Started: true,
            OutputWasTruncated: false,
            StartError: null);
    }

    private static ProcessResult FailureResult(string error)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        return new ProcessResult(
            1,
            string.Empty,
            error,
            now,
            now,
            TimeSpan.Zero,
            WasCancelled: false,
            TimedOut: false,
            Started: true,
            OutputWasTruncated: false,
            StartError: null);
    }

    private static ProcessResult TimeoutResult()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        return new ProcessResult(
            -1,
            string.Empty,
            "offline timeout",
            now,
            now,
            TimeSpan.FromMinutes(2),
            WasCancelled: false,
            TimedOut: true,
            Started: true,
            OutputWasTruncated: false,
            StartError: null);
    }

    private static ProcessResult CancelledResult()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        return new ProcessResult(
            -1,
            string.Empty,
            string.Empty,
            now,
            now,
            TimeSpan.Zero,
            WasCancelled: true,
            TimedOut: false,
            Started: true,
            OutputWasTruncated: false,
            StartError: null);
    }

    private sealed record EngineHarness(
        YtDlpDownloadEngine Engine,
        TestApplicationPathService Paths,
        TestLoggingService Logging);

    private sealed class CallbackProcessRunner(
        Func<ProcessRequest, Action<ProcessOutputLine>?, CancellationToken, Task<ProcessResult>> run)
        : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(
            ProcessRequest request,
            Action<ProcessOutputLine>? onOutput = null,
            CancellationToken cancellationToken = default) =>
            run(request, onOutput, cancellationToken);
    }

    private sealed class StubDependencyResolver(string root) : IDependencyResolver
    {
        public Task<DependencyResolutionResult> ResolveAsync(
            string executableId,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string path = Path.Combine(root, executableId, executableId + ".exe");
            return Task.FromResult(new DependencyResolutionResult(
                executableId,
                executableId,
                path,
                DependencyResolutionSource.ManagedTools,
                null));
        }

        public void Invalidate()
        {
        }
    }
}

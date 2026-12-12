using System.Text;
using IDM_UltraV3Pro.Downloads;
using IDM_UltraV3Pro.Infrastructure;
using IDM_UltraV3Pro.Models;
using IDM_UltraV3Pro.Models.Dependencies;
using IDM_UltraV3Pro.Processes;
using IDM_UltraV3Pro.Services.Dependencies;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IDM_UltraV3Pro.Tests;

[TestClass]
public sealed class YtDlpMetadataAndNamingTests
{
    [TestMethod]
    public async Task MetadataTitleReplacesHostBeforeStemCommit()
    {
        using TestDirectory directory = new();
        const string metadataJson = """
            {
              "title": "sample media title",
              "formats": [
                {
                  "format_id": "18",
                  "format": "360p",
                  "ext": "mp4",
                  "width": 640,
                  "height": 360,
                  "fps": 30,
                  "vcodec": "avc1",
                  "acodec": "mp4a",
                  "filesize": null,
                  "filesize_approx": null,
                  "tbr": null
                }
              ]
            }
            """;

        YtDlpDownloadEngine engine = CreateEngine(directory, metadataJson);
        using DownloadTask task = new()
        {
            Url = "https://media.example.invalid/watch?v=sample",
            Title = "media.example.invalid",
            SaveFolder = directory.Root,
            EngineType = DownloadEngineType.YtDlp
        };

        MediaInfo? metadata = await engine.GetMediaInfoAsync(task);
        Assert.IsNotNull(metadata);

        task.ApplyMetadata(metadata);

        Assert.AreEqual("sample media title", task.Title);
        Assert.AreEqual(string.Empty, task.StableOutputStem);
    }

    [TestMethod]
    public async Task LargeMetadataJsonBeyondLegacyCaptureLimitStillParses()
    {
        using TestDirectory directory = new();
        const int legacyCaptureCharacters = 8 * 1024 * 1024;
        string padding = new('x', legacyCaptureCharacters + 1024);
        string metadataJson = $$"""
            {
              "title": "large metadata title",
              "formats": [
                {
                  "format_id": "18",
                  "filesize": null,
                  "filesize_approx": null,
                  "tbr": null
                }
              ],
              "test_padding": "{{padding}}"
            }
            """;
        Assert.IsTrue(Encoding.UTF8.GetByteCount(metadataJson) > legacyCaptureCharacters);

        YtDlpDownloadEngine engine = CreateEngine(directory, metadataJson);
        using DownloadTask task = CreateTask(directory.Root);

        MediaInfo? metadata = await engine.GetMediaInfoAsync(task);

        Assert.IsNotNull(metadata);
        Assert.AreEqual("large metadata title", metadata.Title);
    }

    [TestMethod]
    public async Task FinalOutputPathUsesAfterMoveResult()
    {
        using TestDirectory directory = new();
        string expectedAfterMovePath = directory.Combine("actual after move result.webm");
        await File.WriteAllTextAsync(expectedAfterMovePath, "result");
        ProcessRequest? observedRequest = null;
        StubProcessRunner runner = new((request, onOutput) =>
        {
            observedRequest = request;
            onOutput?.Invoke(new ProcessOutputLine(
                DateTimeOffset.UtcNow,
                ProcessOutputSource.StandardOutput,
                YtDlpProgressParser.OutputFilePrefix + expectedAfterMovePath));
            return SuccessResult(string.Empty);
        });
        YtDlpDownloadEngine engine = CreateEngine(directory, runner);
        using DownloadTask task = CreateTask(directory.Root);
        task.CommitOutputStem("committed title");
        task.PreferredContainer = "mp4";
        task.PrepareForQueue(isRetry: false);
        task.TransitionTo(DownloadStatus.Resolving);
        task.TransitionTo(DownloadStatus.Downloading);

        DownloadEngineResult result = await engine.DownloadAsync(task);
        task.MarkCompleted(result);

        Assert.IsTrue(result.IsSuccess);
        Assert.AreEqual(expectedAfterMovePath, result.OutputFiles.Single());
        Assert.AreEqual(expectedAfterMovePath, task.OutputFilePath);
        Assert.IsNotNull(observedRequest);
        CollectionAssert.Contains(
            observedRequest.Arguments.ToArray(),
            "after_move:" + YtDlpProgressParser.OutputFilePrefix + "%(filepath)s");
        int outputArgumentIndex = observedRequest.Arguments.ToList().IndexOf("--output");
        Assert.IsTrue(outputArgumentIndex >= 0);
        Assert.AreEqual("committed title.%(ext)s", observedRequest.Arguments[outputArgumentIndex + 1]);
        Assert.IsFalse(
            observedRequest.Arguments[outputArgumentIndex + 1]
                .Contains(task.Id.ToString("N"), StringComparison.OrdinalIgnoreCase));
    }

    [TestMethod]
    public async Task TruncatedMetadataPreflightLogsExplicitReason()
    {
        using TestDirectory directory = new();
        StubProcessRunner runner = CreatePreflightFailureRunner(
            "truncated-json-tail",
            outputWasTruncated: true);
        YtDlpDownloadEngine engine = CreateEngine(directory, runner);
        await using DownloadQueueService queue = CreateQueue(directory.Root, engine);
        using DownloadTask task = CreateTask(directory.Root);

        await queue.EnqueueAsync(task);
        await TestWait.UntilAsync(() => task.Status == DownloadStatus.Failed);

        StringAssert.Contains(task.Log, "metadata_truncated");
    }

    [TestMethod]
    public async Task InvalidMetadataPreflightLogsExplicitParseReason()
    {
        using TestDirectory directory = new();
        StubProcessRunner runner = CreatePreflightFailureRunner(
            "not-json",
            outputWasTruncated: false);
        YtDlpDownloadEngine engine = CreateEngine(directory, runner);
        await using DownloadQueueService queue = CreateQueue(directory.Root, engine);
        using DownloadTask task = CreateTask(directory.Root);

        await queue.EnqueueAsync(task);
        await TestWait.UntilAsync(() => task.Status == DownloadStatus.Failed);

        StringAssert.Contains(task.Log, "metadata_parse_error");
    }

    private static YtDlpDownloadEngine CreateEngine(TestDirectory directory, string metadataJson)
        => CreateEngine(directory, new StubProcessRunner(metadataJson));

    private static YtDlpDownloadEngine CreateEngine(TestDirectory directory, IProcessRunner processRunner)
    {
        AppSettings settings = new()
        {
            DownloadPath = directory.Root,
            EnableCookie = false
        };

        return new YtDlpDownloadEngine(
            new StubDependencyResolver(directory.Root),
            new TestSettingsService(settings),
            new TestApplicationPathService(directory.Root),
            processRunner,
            new EmptyCookieArgumentProvider(),
            new TestLoggingService());
    }

    private static DownloadQueueService CreateQueue(string root, IDownloadEngine engine) =>
        new(
            new[] { engine },
            new TestSettingsService(new AppSettings
            {
                DownloadPath = root,
                MaxConcurrentDownloads = 1
            }),
            new ImmediateDispatcher(),
            new TestLoggingService());

    private static DownloadTask CreateTask(string root) => new()
    {
        Url = "https://media.example.invalid/watch?v=sample",
        Title = "media.example.invalid",
        SaveFolder = root,
        EngineType = DownloadEngineType.YtDlp,
        DownloadMode = DownloadMode.Video
    };

    private static StubProcessRunner CreatePreflightFailureRunner(
        string metadataOutput,
        bool outputWasTruncated) =>
        new((request, _) => request.Arguments.Contains("--dump-single-json", StringComparer.Ordinal)
            ? SuccessResult(metadataOutput, outputWasTruncated)
            : FailureResult("expected download failure"));

    private static ProcessResult SuccessResult(string output, bool outputWasTruncated = false)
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
            OutputWasTruncated: outputWasTruncated,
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

    private sealed class StubProcessRunner : IProcessRunner
    {
        private readonly Func<ProcessRequest, Action<ProcessOutputLine>?, ProcessResult> _run;

        public StubProcessRunner(string standardOutput)
            : this((_, _) => SuccessResult(standardOutput))
        {
        }

        public StubProcessRunner(Func<ProcessRequest, Action<ProcessOutputLine>?, ProcessResult> run)
        {
            _run = run;
        }

        public Task<ProcessResult> RunAsync(
            ProcessRequest request,
            Action<ProcessOutputLine>? onOutput = null,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(_run(request, onOutput));
        }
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

    private sealed class EmptyCookieArgumentProvider : ICookieArgumentProvider
    {
        public IReadOnlyList<string> GetAvailableBrowsers() => Array.Empty<string>();

        public ValueTask<ICookieArgumentLease> CreateArgumentsAsync(
            AppSettings settings,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult<ICookieArgumentLease>(new EmptyCookieArgumentLease());
        }
    }

    private sealed class EmptyCookieArgumentLease : ICookieArgumentLease
    {
        public IReadOnlyList<string> Arguments { get; } = Array.Empty<string>();

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

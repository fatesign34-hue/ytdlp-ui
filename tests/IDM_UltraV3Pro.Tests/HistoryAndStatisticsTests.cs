using IDM_UltraV3Pro.Downloads;
using IDM_UltraV3Pro.Infrastructure;
using IDM_UltraV3Pro.Models;
using IDM_UltraV3Pro.Persistence;
using IDM_UltraV3Pro.Services;
using IDM_UltraV3Pro.Services.History;
using IDM_UltraV3Pro.Services.Statistics;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IDM_UltraV3Pro.Tests;

[TestClass]
public sealed class HistoryAndStatisticsTests
{
    [TestMethod]
    public async Task HistoryPersistsRealOutputPathAndTaskTimestampsAsync()
    {
        using TestDirectory directory = new();
        TestApplicationPathService paths = new(directory.Root);
        await paths.InitializeAsync();
        string output = directory.Combine("Downloads", "result.mp4");
        await File.WriteAllBytesAsync(output, new byte[128]);
        using DownloadTask task = await CreateCompletedTaskAsync(output, 128, "https://example.com/video?token=secret");
        HistoryService service = new(paths, new AtomicJsonStore(), new TestLoggingService());
        await service.InitializeAsync();

        await service.RecordAsync(task, Success(output, 128));

        HistoryService reloaded = new(paths, new AtomicJsonStore(), new TestLoggingService());
        await reloaded.InitializeAsync();
        DownloadHistoryItem item = reloaded.GetSnapshot().Single();
        Assert.AreEqual(task.Id, item.TaskId);
        Assert.AreEqual(output, item.FilePath);
        CollectionAssert.AreEqual(new[] { output }, item.OutputFiles);
        Assert.AreEqual(128L, item.FileSize);
        Assert.AreEqual(task.CreatedAt, item.CreatedAt);
        Assert.AreEqual(task.StartedAt, item.StartedAt);
        Assert.AreEqual(task.CompletedAt, item.CompletedAt);
        Assert.IsTrue(item.FileExists);
        Assert.IsFalse(item.ErrorSummary.Contains("secret", StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task StatisticsRecordEachAttemptOnceAndUseCumulativeAverageAsync()
    {
        using TestDirectory directory = new();
        TestApplicationPathService paths = new(directory.Root);
        await paths.InitializeAsync();
        StatisticsService service = new(paths, new AtomicJsonStore(), new TestLoggingService());
        await service.InitializeAsync();
        using DownloadTask first = await CreateCompletedTaskAsync(string.Empty, 1_000, "https://one.example/video");
        using DownloadTask second = await CreateCompletedTaskAsync(string.Empty, 3_000, "https://two.example/video");

        bool firstRecorded = await service.RecordAsync(first, Success(string.Empty, 1_000));
        bool duplicateRecorded = await service.RecordAsync(first, Success(string.Empty, 1_000));
        bool secondRecorded = await service.RecordAsync(second, Success(string.Empty, 3_000));

        DownloadStatistics statistics = service.Current;
        Assert.IsTrue(firstRecorded);
        Assert.IsFalse(duplicateRecorded);
        Assert.IsTrue(secondRecorded);
        Assert.AreEqual(2L, statistics.TotalDownloads);
        Assert.AreEqual(2L, statistics.SuccessfulDownloads);
        Assert.AreEqual(4_000L, statistics.TotalDownloadedBytes);
        Assert.IsTrue(statistics.TotalSuccessfulDurationSeconds > 0);
        Assert.AreEqual(
            statistics.TotalDownloadedBytes / statistics.TotalSuccessfulDurationSeconds,
            statistics.AverageDownloadSpeedBytesPerSecond,
            0.001);
        Assert.AreEqual(100d, statistics.SuccessRate, 0.001);
        Assert.AreEqual(1L, statistics.BySite["one.example"]);
        Assert.AreEqual(1L, statistics.BySite["two.example"]);
    }

    [TestMethod]
    public async Task RetryingWhileHistoryIsBusyPreservesBothTerminalSnapshots()
    {
        using TestDirectory directory = new();
        TestApplicationPathService paths = new(directory.Root);
        await paths.InitializeAsync();
        var log = new TestLoggingService();
        var store = new AtomicJsonStore();
        var history = new HistoryService(paths, store, log);
        var stats = new StatisticsService(paths, store, log);
        var engine = new ControllableDownloadEngine();
        var settings = new TestSettingsService(new AppSettings { DownloadPath = directory.Root });
        await using var queue = new DownloadQueueService([engine], settings, new ImmediateDispatcher(), log);
        using var resumeWriter = new ManualResetEventSlim();
        var writing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        history.Changed += (_, _) =>
        {
            writing.TrySetResult();
            resumeWriter.Wait(TimeSpan.FromSeconds(10));
        };
        using var first = NewTask("https://example.invalid/first");
        using var second = NewTask("https://example.invalid/second");
        first.EngineType = second.EngineType = DownloadEngineType.DirectHttp;
        await using (var recorder = new DownloadActivityRecorder(queue, history, stats, log))
        {
            try
            {
                engine.Release.TrySetResult(true);
                await queue.EnqueueAsync(first);
                await writing.Task.WaitAsync(TimeSpan.FromSeconds(5));
                queue.PauseQueue();
                await queue.EnqueueAsync(second);
                Assert.IsTrue((await queue.CancelAsync(second)).Succeeded);
                Assert.IsTrue((await queue.RetryAsync(second)).Succeeded);
                queue.ResumeQueue();
                await TestWait.UntilAsync(() => second.IsCompleted && queue.RunningCount == 0);
            }
            finally
            {
                resumeWriter.Set();
            }
        }

        var records = history.GetSnapshot().Where(item => item.TaskId == second.Id).ToArray();
        Assert.AreEqual(2, records.Length);
        Assert.AreEqual("Cancelled", records.Single(item => item.RetryCount == 0).Status);
        Assert.AreEqual("Completed", records.Single(item => item.RetryCount == 1).Status);
        Assert.AreEqual(1L, stats.Current.CancelledDownloads);
        Assert.AreEqual(2L, stats.Current.SuccessfulDownloads);
    }

    [TestMethod]
    public async Task SuccessfulRetryCountsOnceAlongsideOriginalFailure()
    {
        using TestDirectory directory = new();
        TestApplicationPathService paths = new(directory.Root);
        await paths.InitializeAsync();
        StatisticsService service = new(paths, new AtomicJsonStore(), new TestLoggingService());
        using DownloadTask task = CreateFailedTask("https://example.com/retry");
        Guid id = task.Id;
        Assert.IsTrue(await service.RecordAsync(task, DownloadEngineResult.Failed("failed", "offline")));
        task.PrepareForQueue(isRetry: true);
        task.TransitionTo(DownloadStatus.Resolving);
        task.TransitionTo(DownloadStatus.Downloading);
        var success = Success(string.Empty, 1234);
        task.MarkCompleted(success);

        Assert.IsTrue(await service.RecordAsync(task, success));
        StatisticsService reloaded = new(paths, new AtomicJsonStore(), new TestLoggingService());
        await reloaded.InitializeAsync();
        Assert.IsFalse(await reloaded.RecordAsync(task, success));
        Assert.AreEqual(id, task.Id);
        Assert.AreEqual(2L, reloaded.Current.TotalDownloads);
        Assert.AreEqual(1L, reloaded.Current.FailedDownloads);
        Assert.AreEqual(1L, reloaded.Current.SuccessfulDownloads);
        Assert.AreEqual(1234L, reloaded.Current.TotalDownloadedBytes);
    }

    [TestMethod]
    public async Task StatisticsDistinguishFailureCancellationAndPartialSuccessAsync()
    {
        using TestDirectory directory = new();
        TestApplicationPathService paths = new(directory.Root);
        await paths.InitializeAsync();
        StatisticsService service = new(paths, new AtomicJsonStore(), new TestLoggingService());
        await service.InitializeAsync();
        using DownloadTask failed = CreateFailedTask("https://example.com/fail");
        using DownloadTask cancelled = CreateCancelledTask("https://example.com/cancel");
        using DownloadTask partial = await CreateCompletedTaskAsync(string.Empty, 100, "https://example.com/partial");

        await service.RecordAsync(failed, DownloadEngineResult.Failed("failure", "failed"));
        await service.RecordAsync(cancelled, DownloadEngineResult.Cancelled());
        await service.RecordAsync(
            partial,
            new DownloadEngineResult(
                DownloadEngineOutcome.PartialSuccess,
                Array.Empty<string>(),
                100,
                100,
                10,
                "partial",
                "one item failed",
                1,
                1));

        DownloadStatistics statistics = service.Current;
        Assert.AreEqual(3L, statistics.TotalDownloads);
        Assert.AreEqual(1L, statistics.FailedDownloads);
        Assert.AreEqual(1L, statistics.CancelledDownloads);
        Assert.AreEqual(1L, statistics.PartialDownloads);
    }

    private static async Task<DownloadTask> CreateCompletedTaskAsync(string output, long bytes, string url)
    {
        DownloadTask task = NewTask(url);
        task.PrepareForQueue(isRetry: false);
        task.TransitionTo(DownloadStatus.Resolving);
        task.TransitionTo(DownloadStatus.Downloading);
        task.ApplyProgress(new DownloadProgress(50, bytes / 2, bytes, 100));
        await Task.Delay(20);
        task.MarkCompleted(Success(output, bytes));
        return task;
    }

    private static DownloadTask CreateFailedTask(string url)
    {
        DownloadTask task = NewTask(url);
        task.PrepareForQueue(isRetry: false);
        task.TransitionTo(DownloadStatus.Resolving);
        task.MarkFailed("failure", "failed");
        return task;
    }

    private static DownloadTask CreateCancelledTask(string url)
    {
        DownloadTask task = NewTask(url);
        task.PrepareForQueue(isRetry: false);
        task.MarkCancelled();
        return task;
    }

    private static DownloadTask NewTask(string url) => new()
    {
        Url = url,
        Title = "Test media",
        SaveFolder = Path.GetTempPath(),
        EngineType = DownloadEngineType.YtDlp,
        DownloadMode = DownloadMode.Video,
        SelectedFormat = "best"
    };

    private static DownloadEngineResult Success(string output, long bytes) => new(
        DownloadEngineOutcome.Success,
        string.IsNullOrWhiteSpace(output) ? Array.Empty<string>() : new[] { output },
        bytes,
        bytes,
        100,
        SuccessfulItems: 1);
}

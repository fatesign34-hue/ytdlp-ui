using IDM_UltraV3Pro.Downloads;
using IDM_UltraV3Pro.Infrastructure;
using IDM_UltraV3Pro.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IDM_UltraV3Pro.Tests;

[TestClass]
public sealed class QueueLifecycleTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    [TestMethod]
    public async Task CancelWhileResolvingTakesPriorityOverLateMissingTool()
    {
        using TestDirectory directory = new();
        var engine = new DeferredEngine();
        await using var queue = CreateQueue(directory, engine);
        using var task = CreateTask(directory);
        int count = 0;
        queue.TaskTerminal += (_, _) => Interlocked.Increment(ref count);

        await queue.EnqueueAsync(task);
        await engine.Resolving.Task.WaitAsync(Timeout);
        bool accepted = (await queue.CancelAsync(task)).Succeeded;
        engine.Metadata.SetException(new FileNotFoundException("missing engine"));
        await TestWait.UntilAsync(() => queue.RunningCount == 0);
        Assert.IsTrue(accepted);
        Assert.AreEqual(DownloadStatus.Cancelled, task.Status);
        Assert.AreEqual(1, count);
        Assert.AreEqual(0, queue.QueuedCount);
        Assert.AreEqual(string.Empty, task.StableOutputStem);
    }

    [TestMethod]
    public async Task ShutdownDuringPreflightCannotLeaveWaitingRows()
    {
        using TestDirectory directory = new();
        var engine = new DeferredEngine();
        await using var queue = CreateQueue(directory, engine);
        using var task = CreateTask(directory);
        int count = 0;
        queue.TaskTerminal += (_, _) => Interlocked.Increment(ref count);

        await queue.EnqueueAsync(task);
        await engine.Resolving.Task.WaitAsync(Timeout);
        Task shutdown = queue.StopAsync();
        engine.Metadata.SetException(new FileNotFoundException("missing engine"));
        await shutdown.WaitAsync(Timeout);
        Assert.AreEqual(DownloadStatus.Cancelled, task.Status);
        Assert.AreEqual(1, count);
        Assert.AreEqual(0, queue.RunningCount);
    }

    [TestMethod]
    public async Task CancelledStopWaiterDoesNotLetLaterCallersOutrunCleanup()
    {
        using TestDirectory directory = new();
        var engine = new DeferredEngine();
        await using var queue = CreateQueue(directory, engine);
        using var task = CreateTask(directory);

        await queue.EnqueueAsync(task);
        await engine.Resolving.Task.WaitAsync(Timeout);
        Task first = queue.StopAsync(new CancellationToken(true));
        Task second = queue.StopAsync();
        bool finishedEarly = second.IsCompleted;
        engine.Metadata.SetResult(null);
        await Assert.ThrowsAsync<OperationCanceledException>(() => first);
        await second.WaitAsync(Timeout);
        Assert.IsFalse(finishedEarly);
        Assert.AreEqual(0, queue.RunningCount);
        Assert.AreEqual(DownloadStatus.Cancelled, task.Status);
    }

    [TestMethod]
    public async Task CancelDuringTransferKeepsCancellationWhenTransportThrows()
    {
        using TestDirectory directory = new();
        var engine = new DeferredEngine();
        engine.Metadata.SetResult(null);
        await using var queue = CreateQueue(directory, engine);
        using var task = CreateTask(directory);
        int count = 0;
        queue.TaskTerminal += (_, _) => Interlocked.Increment(ref count);

        await queue.EnqueueAsync(task);
        await engine.Transferring.Task.WaitAsync(Timeout);
        bool accepted = (await queue.CancelAsync(task)).Succeeded;
        engine.Result.SetException(new IOException("transport closed during cancellation"));
        await TestWait.UntilAsync(() => queue.RunningCount == 0);

        Assert.IsTrue(accepted);
        Assert.AreEqual(DownloadStatus.Cancelled, task.Status);
        Assert.AreEqual(1, count);
    }

    [TestMethod]
    public async Task MissingToolWithoutCancellationCanBeRepairedAndRequeued()
    {
        using TestDirectory directory = new();
        var engine = new DeferredEngine();
        engine.Metadata.SetException(new FileNotFoundException("missing engine"));
        await using var queue = CreateQueue(directory, engine);
        using var task = CreateTask(directory);

        await queue.EnqueueAsync(task);
        await TestWait.UntilAsync(() => task.Status == DownloadStatus.WaitingForDependency && queue.RunningCount == 0);
        Assert.AreEqual(string.Empty, task.StableOutputStem);
        engine.Metadata = new(TaskCreationOptions.RunContinuationsAsynchronously);
        engine.Metadata.SetResult(null);
        engine.Result.SetResult(DownloadEngineResult.Failed("test", "test"));
        Assert.IsTrue((await queue.RetryAsync(task)).Succeeded);
        await TestWait.UntilAsync(() => task.IsFailed && queue.RunningCount == 0);
        Assert.AreEqual(0, task.RetryCount);
        Assert.AreEqual("Clip", task.StableOutputStem);
    }

    [TestMethod]
    public async Task RemovingFailedRowReleasesOnlyItsOwnUnusedName()
    {
        using TestDirectory directory = new();
        var engine = new DeferredEngine();
        engine.Metadata.SetResult(null);
        engine.Result.SetResult(DownloadEngineResult.Failed("test", "test"));
        await using var queue = CreateQueue(directory, engine);
        using var first = CreateTask(directory);
        using var second = CreateTask(directory);

        await queue.EnqueueAsync(first);
        await TestWait.UntilAsync(() => first.IsFailed && queue.RunningCount == 0);
        await queue.EnqueueAsync(second);
        await TestWait.UntilAsync(() => second.IsFailed && queue.RunningCount == 0);
        Assert.AreEqual("Clip", first.StableOutputStem);
        Assert.AreEqual("Clip (2)", second.StableOutputStem);
        Assert.AreEqual("Clip (3)", await queue.PreviewOutputStemAsync(directory.Root, "Clip", default));
        Assert.IsTrue(await queue.RemoveAsync(first));
        Assert.AreEqual("Clip", await queue.PreviewOutputStemAsync(directory.Root, "Clip", default));
        string partial = directory.Combine("Clip.webm.part");
        await File.WriteAllTextAsync(partial, "partial");
        Assert.AreEqual("Clip (3)", await queue.PreviewOutputStemAsync(directory.Root, "Clip", default));
        Assert.IsTrue(await queue.RemoveAsync(second));
        Assert.AreEqual("Clip (2)", await queue.PreviewOutputStemAsync(directory.Root, "Clip", default));
        Assert.AreEqual("partial", await File.ReadAllTextAsync(partial));
    }

    [TestMethod]
    public async Task CancellationOnWaitingNotificationNeverGetsLost()
    {
        using TestDirectory directory = new();
        var engine = new DeferredEngine();
        engine.Metadata.SetException(new FileNotFoundException("missing engine"));
        await using var queue = CreateQueue(directory, engine);
        using var task = await Task.Run(() => CreateTask(directory));
        var cancellation = new TaskCompletionSource<Task<TaskOperationResult>>(TaskCreationOptions.RunContinuationsAsynchronously);
        int count = 0;
        queue.TaskTerminal += (_, _) => Interlocked.Increment(ref count);
        task.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(task.Status) && task.Status == DownloadStatus.WaitingForDependency)
            {
                cancellation.TrySetResult(queue.CancelAsync(task));
            }
        };

        await queue.EnqueueAsync(task);
        Assert.IsTrue((await cancellation.Task.Unwrap().WaitAsync(Timeout)).Succeeded);
        await TestWait.UntilAsync(() => queue.RunningCount == 0);
        Assert.AreEqual(DownloadStatus.Cancelled, task.Status);
        Assert.AreEqual(1, count);
    }

    [TestMethod]
    public async Task RemovedTaskCannotRestartWithoutAVisibleRow()
    {
        using TestDirectory directory = new();
        var engine = new DeferredEngine();
        engine.Metadata.SetResult(null);
        engine.Result.SetResult(DownloadEngineResult.Failed("test", "test"));
        await using var queue = CreateQueue(directory, engine);
        using var task = CreateTask(directory);
        await queue.EnqueueAsync(task);
        await TestWait.UntilAsync(() => task.IsFailed && queue.RunningCount == 0);
        Assert.IsTrue(await queue.RemoveAsync(task));
        Assert.IsFalse((await queue.RetryAsync(task)).Succeeded);
        Assert.IsEmpty(queue.Tasks);
        Assert.AreEqual(0, task.RetryCount);
        Assert.IsFalse(await queue.RemoveAsync(task));
    }

    [TestMethod]
    public void TerminalRowsClearEtaWithoutDiscardingRecordedSpeed()
    {
        using TestDirectory directory = new();
        foreach (var status in new[] { DownloadStatus.Failed, DownloadStatus.Cancelled, DownloadStatus.Completed })
        {
            using var task = CreateTask(directory);
            task.PrepareForQueue(false);
            task.TransitionTo(DownloadStatus.Resolving);
            task.TransitionTo(DownloadStatus.Downloading);
            task.ApplyProgress(new DownloadProgress(SpeedBytesPerSecond: 25, EstimatedTimeRemaining: TimeSpan.FromSeconds(8)));
            Assert.AreNotEqual("-", task.ETA);
            switch (status)
            {
                case DownloadStatus.Failed: task.MarkFailed("test", "test"); break;
                case DownloadStatus.Cancelled: task.MarkCancelled(); break;
                case DownloadStatus.Completed: task.MarkCompleted(new DownloadEngineResult(DownloadEngineOutcome.Success, [], 100, 100, 25)); break;
            }

            Assert.AreEqual(status, task.Status);
            Assert.AreEqual("-", task.ETA);
            Assert.IsNull(task.EstimatedTimeRemaining);
            Assert.AreEqual(25d, task.AverageSpeedBytesPerSecond);
        }
    }

    [TestMethod]
    public async Task PreCancelledEnqueueLeavesTaskUntrackedAndReusable()
    {
        using TestDirectory directory = new();
        var engine = new DeferredEngine();
        engine.Metadata.SetResult(null);
        engine.Result.SetResult(DownloadEngineResult.Failed("test", "test"));
        await using var queue = CreateQueue(directory, engine);
        using var task = CreateTask(directory);
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => queue.EnqueueAsync(task, new CancellationToken(true)));
        Assert.AreEqual(DownloadStatus.Created, task.Status);
        Assert.IsEmpty(queue.Tasks);
        Assert.AreEqual(0, queue.QueuedCount);
        await queue.EnqueueAsync(task);
        await TestWait.UntilAsync(() => task.IsFailed);
    }

    private static DownloadTask CreateTask(TestDirectory directory) => new()
    {
        Url = "https://example.com/clip",
        Title = "Clip",
        SaveFolder = directory.Root
    };

    private static DownloadQueueService CreateQueue(TestDirectory directory, DeferredEngine engine) => new(
        [engine],
        new TestSettingsService(new AppSettings { DownloadPath = directory.Root, MaxConcurrentDownloads = 1 }),
        new ImmediateDispatcher(),
        new TestLoggingService());

    // Deliberately finish after cancellation, as a child process or network stream can do.
    private sealed class DeferredEngine : IDownloadEngine
    {
        public DownloadEngineType EngineType => DownloadEngineType.YtDlp;
        public bool SupportsPause => true;
        public TaskCompletionSource Resolving { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Transferring { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<MediaInfo?> Metadata { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<DownloadEngineResult> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<MediaInfo?> GetMediaInfoAsync(DownloadTask task, CancellationToken cancellationToken = default)
        {
            Resolving.TrySetResult();
            return Metadata.Task.WaitAsync(Timeout);
        }

        public Task<DownloadEngineResult> DownloadAsync(DownloadTask task, IProgress<DownloadProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            Transferring.TrySetResult();
            return Result.Task.WaitAsync(Timeout);
        }
    }
}

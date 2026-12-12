using System.Collections.Concurrent;
using IDM_UltraV3Pro.Downloads;
using IDM_UltraV3Pro.Infrastructure;
using IDM_UltraV3Pro.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IDM_UltraV3Pro.Tests;

[TestClass]
public sealed class DownloadQueueTests
{
    [TestMethod]
    public void StateMachineRejectsInvalidTerminalTransitions()
    {
        Assert.IsTrue(
            DownloadTaskStateMachine.CanTransition(
                DownloadStatus.Created,
                DownloadStatus.Queued));

        Assert.IsTrue(
            DownloadTaskStateMachine.CanTransition(
                DownloadStatus.Failed,
                DownloadStatus.Queued));

        Assert.IsTrue(
            DownloadTaskStateMachine.CanTransition(
                DownloadStatus.Downloading,
                DownloadStatus.Paused));

        Assert.IsTrue(
            DownloadTaskStateMachine.CanTransition(
                DownloadStatus.Paused,
                DownloadStatus.Queued));

        Assert.IsTrue(
            DownloadTaskStateMachine.CanTransition(
                DownloadStatus.Paused,
                DownloadStatus.Cancelled));

        Assert.IsFalse(
            DownloadTaskStateMachine.CanTransition(
                DownloadStatus.Paused,
                DownloadStatus.Downloading));

        Assert.IsFalse(
            DownloadTaskStateMachine.CanTransition(
                DownloadStatus.PostProcessing,
                DownloadStatus.Paused));

        Assert.IsFalse(
            DownloadTaskStateMachine.CanTransition(
                DownloadStatus.Completed,
                DownloadStatus.Downloading));

        Assert.ThrowsExactly<InvalidOperationException>(() =>
            DownloadTaskStateMachine.EnsureTransition(
                DownloadStatus.Completed,
                DownloadStatus.Downloading));
    }

    [TestMethod]
    public async Task QueueNeverExceedsConfiguredConcurrencyAsync()
    {
        using TestDirectory directory = new();

        ControllableDownloadEngine engine =
            new(TimeSpan.FromMilliseconds(180));

        TestSettingsService settings =
            new(CreateSettings(directory.Root, concurrency: 2));

        await using DownloadQueueService queue = new(
            new[] { engine },
            settings,
            new ImmediateDispatcher(),
            new TestLoggingService());

        DownloadTask[] tasks = Enumerable
            .Range(0, 6)
            .Select(index => CreateTask(directory.Root, index))
            .ToArray();

        foreach (DownloadTask task in tasks)
        {
            await queue.EnqueueAsync(task);
        }

        await TestWait.UntilAsync(
            () => tasks.All(
                task => task.Status == DownloadStatus.Completed));

        Assert.AreEqual(2, engine.MaximumObserved);
        Assert.AreEqual(0, queue.RunningCount);
        Assert.AreEqual(0, queue.QueuedCount);
    }

    [TestMethod]
    public async Task DynamicConcurrencyChangesApplyWithoutRecreatingTheQueueAsync()
    {
        using TestDirectory directory = new();

        ControllableDownloadEngine engine =
            new(TimeSpan.FromMilliseconds(180));

        TestSettingsService settings =
            new(CreateSettings(directory.Root, concurrency: 1));

        await using DownloadQueueService queue = new(
            new[] { engine },
            settings,
            new ImmediateDispatcher(),
            new TestLoggingService());

        AppSettings updated = settings.Current;
        updated.MaxConcurrentDownloads = 3;

        await settings.SaveAsync(updated);

        DownloadTask[] tasks = Enumerable
            .Range(0, 6)
            .Select(index => CreateTask(directory.Root, index))
            .ToArray();

        foreach (DownloadTask task in tasks)
        {
            await queue.EnqueueAsync(task);
        }

        await TestWait.UntilAsync(
            () => tasks.All(
                task => task.Status == DownloadStatus.Completed));

        Assert.AreEqual(3, engine.MaximumObserved);
    }

    [TestMethod]
    public async Task CancellingQueuedTaskPreventsEngineExecutionAndNotifiesOnceAsync()
    {
        using TestDirectory directory = new();

        ControllableDownloadEngine engine = new();

        TestSettingsService settings =
            new(CreateSettings(directory.Root, concurrency: 1));

        await using DownloadQueueService queue = new(
            new[] { engine },
            settings,
            new ImmediateDispatcher(),
            new TestLoggingService());

        ConcurrentDictionary<Guid, int> terminalCounts = new();

        queue.TaskTerminal += (_, eventArgs) =>
            terminalCounts.AddOrUpdate(
                eventArgs.Task.Id,
                1,
                (_, value) => value + 1);

        DownloadTask first =
            CreateTask(directory.Root, 1);

        DownloadTask queued =
            CreateTask(directory.Root, 2);

        await queue.EnqueueAsync(first);

        await engine.FirstStarted.Task.WaitAsync(
            TimeSpan.FromSeconds(5));

        await queue.EnqueueAsync(queued);

        TaskOperationResult result =
            await queue.CancelAsync(queued);

        Assert.IsTrue(result.Succeeded);

        await TestWait.UntilAsync(
            () => queued.Status == DownloadStatus.Cancelled);

        engine.Release.TrySetResult(true);

        await TestWait.UntilAsync(
            () => first.Status == DownloadStatus.Completed);

        Assert.IsFalse(
            engine.StartedTaskIds.Contains(queued.Id));

        Assert.AreEqual(
            1,
            terminalCounts[queued.Id]);
    }

    [TestMethod]
    public async Task CancellingRunningTaskPropagatesToEngineAndNotifiesOnceAsync()
    {
        using TestDirectory directory = new();

        ControllableDownloadEngine engine = new();

        TestSettingsService settings =
            new(CreateSettings(directory.Root, concurrency: 1));

        await using DownloadQueueService queue = new(
            new[] { engine },
            settings,
            new ImmediateDispatcher(),
            new TestLoggingService());

        int terminalCount = 0;

        DownloadTask task =
            CreateTask(directory.Root, 1);

        queue.TaskTerminal += (_, eventArgs) =>
        {
            if (eventArgs.Task.Id == task.Id)
            {
                Interlocked.Increment(ref terminalCount);
            }
        };

        await queue.EnqueueAsync(task);

        await engine.FirstStarted.Task.WaitAsync(
            TimeSpan.FromSeconds(5));

        TaskOperationResult result =
            await queue.CancelAsync(task);

        Assert.IsTrue(result.Succeeded);

        await TestWait.UntilAsync(
            () => task.Status == DownloadStatus.Cancelled);

        await TestWait.UntilAsync(
            () => Volatile.Read(ref terminalCount) == 1);

        await TestWait.UntilAsync(
            () => queue.RunningCount == 0);

        Assert.AreEqual(
            1,
            Volatile.Read(ref terminalCount));

        Assert.AreEqual(
            0,
            queue.RunningCount);
    }

    [TestMethod]
    public async Task SoftPausePreservesProgressAndDoesNotNotifyTerminalAsync()
    {
        using TestDirectory directory = new();

        PausableDownloadEngine engine = new();

        TestSettingsService settings =
            new(CreateSettings(directory.Root, concurrency: 1));

        await using DownloadQueueService queue = new(
            new IDownloadEngine[] { engine },
            settings,
            new ImmediateDispatcher(),
            new TestLoggingService());

        int terminalCount = 0;

        queue.TaskTerminal += (_, _) =>
            Interlocked.Increment(ref terminalCount);

        DownloadTask task =
            CreateYtDlpTask(directory.Root, 10);

        await queue.EnqueueAsync(task);

        await engine.FirstStarted.Task.WaitAsync(
            TimeSpan.FromSeconds(5));

        await TestWait.UntilAsync(
            () =>
                task.Status == DownloadStatus.Downloading &&
                task.Progress >= 37);

        TaskOperationResult pause =
            await queue.PauseAsync(task);

        Assert.IsTrue(
            pause.Succeeded,
            pause.Message);

        Assert.AreEqual(
            DownloadStatus.Paused,
            task.Status);

        Assert.AreEqual(
            37d,
            task.Progress,
            0.001d);

        Assert.AreEqual(
            370L,
            task.DownloadedBytes);

        Assert.AreEqual(
            0,
            task.RetryCount);

        Assert.IsTrue(task.CanResume);
        Assert.IsFalse(task.CanPause);

        Assert.AreEqual(
            0,
            queue.RunningCount);

        Assert.AreEqual(
            0,
            Volatile.Read(ref terminalCount));

        Assert.AreEqual(
            1,
            engine.CancelledRuns);
    }

    [TestMethod]
    public async Task ResumeReusesSameTaskWithoutIncrementingRetryAndCompletesOnceAsync()
    {
        using TestDirectory directory = new();

        PausableDownloadEngine engine = new();

        TestSettingsService settings =
            new(CreateSettings(directory.Root, concurrency: 1));

        await using DownloadQueueService queue = new(
            new IDownloadEngine[] { engine },
            settings,
            new ImmediateDispatcher(),
            new TestLoggingService());

        DownloadTask task =
            CreateYtDlpTask(directory.Root, 11);

        int terminalCount = 0;

        TaskCompletionSource<bool> terminalObserved = new(
            TaskCreationOptions.RunContinuationsAsynchronously);

        queue.TaskTerminal += (_, eventArgs) =>
        {
            if (eventArgs.Task.Id != task.Id)
            {
                return;
            }

            int currentCount =
                Interlocked.Increment(ref terminalCount);

            if (currentCount == 1)
            {
                terminalObserved.TrySetResult(true);
            }
        };

        await queue.EnqueueAsync(task);

        await engine.FirstStarted.Task.WaitAsync(
            TimeSpan.FromSeconds(5));

        await TestWait.UntilAsync(
            () =>
                task.Status == DownloadStatus.Downloading &&
                task.Progress >= 37);

        Guid originalTaskId = task.Id;

        TaskOperationResult pause =
            await queue.PauseAsync(task);

        Assert.IsTrue(
            pause.Succeeded,
            pause.Message);

        Assert.AreEqual(
            DownloadStatus.Paused,
            task.Status);

        Assert.AreEqual(
            0,
            Volatile.Read(ref terminalCount),
            "暂停不应产生终态通知。");

        Assert.AreEqual(
            originalTaskId,
            task.Id,
            "暂停不应更改任务标识。");

        Assert.AreEqual(
            37d,
            task.Progress,
            0.001d);

        Assert.AreEqual(
            370L,
            task.DownloadedBytes);

        TaskOperationResult resume =
            await queue.ResumeAsync(task);

        Assert.IsTrue(
            resume.Succeeded,
            resume.Message);

        Assert.AreEqual(
            originalTaskId,
            task.Id,
            "恢复必须复用原始任务对象和任务标识。");

        Assert.AreEqual(
            0,
            task.RetryCount,
            "恢复不应增加重试次数。");

        Assert.AreEqual(
            37d,
            task.Progress,
            0.001d,
            "恢复不应清零暂停前的进度。");

        Assert.AreEqual(
            370L,
            task.DownloadedBytes,
            "恢复不应清零暂停前的已下载字节数。");

        await engine.SecondStarted.Task.WaitAsync(
            TimeSpan.FromSeconds(5));

        Assert.AreEqual(
            2,
            engine.RunCount);

        Assert.AreEqual(
            2,
            engine.StartedTaskIds.Count(
                id => id == task.Id));

        engine.CompleteResumedRun.TrySetResult(true);

        await TestWait.UntilAsync(
            () => task.Status == DownloadStatus.Completed);

        await terminalObserved.Task.WaitAsync(
            TimeSpan.FromSeconds(5));

        await TestWait.UntilAsync(
            () =>
                queue.RunningCount == 0 &&
                queue.QueuedCount == 0);

        Assert.AreEqual(
            DownloadStatus.Completed,
            task.Status);

        Assert.AreEqual(
            100d,
            task.Progress,
            0.001d);

        Assert.AreEqual(
            0,
            task.RetryCount);

        Assert.AreEqual(
            1,
            Volatile.Read(ref terminalCount),
            "恢复后的成功任务必须且只能产生一次终态通知。");

        Assert.AreEqual(
            0,
            queue.RunningCount);

        Assert.AreEqual(
            0,
            queue.QueuedCount);
    }

    [TestMethod]
    public async Task CancellingPausedTaskNotifiesTerminalExactlyOnceAsync()
    {
        using TestDirectory directory = new();

        PausableDownloadEngine engine = new();

        TestSettingsService settings =
            new(CreateSettings(directory.Root, concurrency: 1));

        await using DownloadQueueService queue = new(
            new IDownloadEngine[] { engine },
            settings,
            new ImmediateDispatcher(),
            new TestLoggingService());

        int terminalCount = 0;

        queue.TaskTerminal += (_, _) =>
            Interlocked.Increment(ref terminalCount);

        DownloadTask task =
            CreateYtDlpTask(directory.Root, 12);

        await queue.EnqueueAsync(task);

        await engine.FirstStarted.Task.WaitAsync(
            TimeSpan.FromSeconds(5));

        await TestWait.UntilAsync(
            () => task.Status == DownloadStatus.Downloading);

        TaskOperationResult pause =
            await queue.PauseAsync(task);

        Assert.IsTrue(
            pause.Succeeded,
            pause.Message);

        TaskOperationResult cancel =
            await queue.CancelAsync(task);

        Assert.IsTrue(
            cancel.Succeeded,
            cancel.Message);

        Assert.AreEqual(
            DownloadStatus.Cancelled,
            task.Status);

        Assert.AreEqual(
            1,
            Volatile.Read(ref terminalCount));

        Assert.IsTrue(task.CanRetry);
    }

    [TestMethod]
    public async Task PauseIsRejectedForAnEngineWithoutPauseSupportAsync()
    {
        using TestDirectory directory = new();

        ControllableDownloadEngine engine = new();

        TestSettingsService settings =
            new(CreateSettings(directory.Root, concurrency: 1));

        await using DownloadQueueService queue = new(
            new IDownloadEngine[] { engine },
            settings,
            new ImmediateDispatcher(),
            new TestLoggingService());

        DownloadTask task =
            CreateTask(directory.Root, 13);

        await queue.EnqueueAsync(task);

        await engine.FirstStarted.Task.WaitAsync(
            TimeSpan.FromSeconds(5));

        await TestWait.UntilAsync(
            () => task.Status == DownloadStatus.Downloading);

        TaskOperationResult pause =
            await queue.PauseAsync(task);

        Assert.IsFalse(pause.Succeeded);

        Assert.AreEqual(
            DownloadStatus.Downloading,
            task.Status);

        engine.Release.TrySetResult(true);

        await TestWait.UntilAsync(
            () => task.Status == DownloadStatus.Completed);
    }

    private static AppSettings CreateSettings(
        string root,
        int concurrency) => new()
        {
            DownloadPath = root,
            MaxConcurrentDownloads = concurrency
        };

    private static DownloadTask CreateYtDlpTask(
        string folder,
        int index) => new()
        {
            Url = $"https://example.com/media/{index}",
            Title = $"Media {index}",
            SaveFolder = folder,
            EngineType = DownloadEngineType.YtDlp,
            DownloadMode = DownloadMode.Video
        };

    private static DownloadTask CreateTask(
        string folder,
        int index) => new()
        {
            Url = $"https://example.com/files/{index}.bin",
            Title = $"Task {index}",
            SaveFolder = folder,
            EngineType = DownloadEngineType.DirectHttp,
            DownloadMode = DownloadMode.DirectFile
        };
}

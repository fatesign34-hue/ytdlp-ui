using System.Collections.Concurrent;
using IDM_UltraV3Pro.Downloads;
using IDM_UltraV3Pro.Infrastructure;
using IDM_UltraV3Pro.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IDM_UltraV3Pro.Tests;

[TestClass]
public sealed class OutputStemTests
{
    [TestMethod]
    public async Task NormalCommittedStemDoesNotContainTaskGuid()
    {
        using TestDirectory directory = new();
        BlockingStemEngine engine = new("sample media title", expectedStarts: 1);
        await using DownloadQueueService queue = CreateQueue(directory.Root, engine, concurrency: 1);
        using DownloadTask task = CreateTask(directory.Root, 1);

        await queue.EnqueueAsync(task);
        await engine.AllStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.AreEqual("sample media title", task.StableOutputStem);
        Assert.IsFalse(
            task.StableOutputStem.Contains(task.Id.ToString("N"), StringComparison.OrdinalIgnoreCase));

        engine.Release.TrySetResult(true);
        await TestWait.UntilAsync(() => task.Status == DownloadStatus.Completed);
    }

    [TestMethod]
    public async Task ResumeKeepsCommittedStem()
    {
        using TestDirectory directory = new();
        PauseResumeStemEngine engine = new("resume title");
        await using DownloadQueueService queue = CreateQueue(directory.Root, engine, concurrency: 1);
        using DownloadTask task = CreateTask(directory.Root, 2);

        await queue.EnqueueAsync(task);
        await engine.FirstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        string firstStem = task.StableOutputStem;

        TaskOperationResult pause = await queue.PauseAsync(task);
        Assert.IsTrue(pause.Succeeded, pause.Message);

        TaskOperationResult resume = await queue.ResumeAsync(task);
        Assert.IsTrue(resume.Succeeded, resume.Message);
        await engine.SecondStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.AreEqual("resume title", firstStem);
        Assert.AreEqual(firstStem, task.StableOutputStem);
        Assert.AreEqual(1, engine.MetadataCalls, "恢复必须继续跳过重复 metadata preflight。");

        engine.Release.TrySetResult(true);
        await TestWait.UntilAsync(() => task.Status == DownloadStatus.Completed);
    }

    [TestMethod]
    public async Task EditedNameSurvivesPauseAndResumeWithoutAnotherPreflight()
    {
        using TestDirectory directory = new();
        PauseResumeStemEngine engine = new("original title");
        await using var queue = CreateQueue(directory.Root, engine, concurrency: 1);
        using var task = CreateTask(directory.Root, 10);
        task.RequestedOutputStem = "My clip";
        await queue.EnqueueAsync(task);
        await engine.FirstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await File.WriteAllTextAsync(directory.Combine("My clip.mp4.part"), "partial");
        Assert.IsTrue((await queue.PauseAsync(task)).Succeeded);
        Assert.IsTrue((await queue.ResumeAsync(task)).Succeeded);
        await engine.SecondStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        engine.Release.TrySetResult(true);
        await TestWait.UntilAsync(() => task.IsCompleted);
        Assert.AreEqual(1, engine.MetadataCalls);
        CollectionAssert.AreEqual(new[] { "My clip", "My clip" }, engine.StartedStems.ToArray());
        Assert.AreEqual("original title", task.Title);
        Assert.AreEqual(0, task.RetryCount);
    }

    [TestMethod]
    public async Task RetryAfterDownloadStartedKeepsCommittedStem()
    {
        using TestDirectory directory = new();
        RetryStemEngine engine = new();
        await using DownloadQueueService queue = CreateQueue(directory.Root, engine, concurrency: 1);
        using DownloadTask task = CreateTask(directory.Root, 3);

        await queue.EnqueueAsync(task);
        await TestWait.UntilAsync(() => task.Status == DownloadStatus.Failed);
        string firstStem = engine.StartedStems.Single();

        TaskOperationResult retry = await queue.RetryAsync(task);
        Assert.IsTrue(retry.Succeeded, retry.Message);
        await TestWait.UntilAsync(() => task.Status == DownloadStatus.Completed);

        string[] stems = engine.StartedStems.ToArray();
        Assert.AreEqual(2, stems.Length);
        Assert.AreEqual("retry title", firstStem);
        Assert.AreEqual(firstStem, stems[1]);
        Assert.AreEqual(firstStem, task.StableOutputStem);
    }

    [TestMethod]
    public async Task MetadataChangeAfterCommitDoesNotRenameStem()
    {
        using TestDirectory directory = new();
        BlockingStemEngine engine = new("original title", expectedStarts: 1);
        await using DownloadQueueService queue = CreateQueue(directory.Root, engine, concurrency: 1);
        using DownloadTask task = CreateTask(directory.Root, 4);

        await queue.EnqueueAsync(task);
        await engine.AllStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        string committed = task.StableOutputStem;

        task.ApplyMetadata(CreateMetadata("changed after commit"));

        Assert.AreEqual("changed after commit", task.Title);
        Assert.AreEqual("original title", committed);
        Assert.AreEqual(committed, task.StableOutputStem);

        engine.Release.TrySetResult(true);
        await TestWait.UntilAsync(() => task.Status == DownloadStatus.Completed);
    }

    [TestMethod]
    public async Task UnsafeWindowsTitleIsSanitized()
    {
        using TestDirectory directory = new();
        BlockingStemEngine engine = new("bad<name>:?*", expectedStarts: 1);
        await using DownloadQueueService queue = CreateQueue(directory.Root, engine, concurrency: 1);
        using DownloadTask task = CreateTask(directory.Root, 5);

        await queue.EnqueueAsync(task);
        await engine.AllStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.AreEqual("bad_name____", task.StableOutputStem);
        Assert.IsFalse(task.StableOutputStem.Any(Path.GetInvalidFileNameChars().Contains));

        engine.Release.TrySetResult(true);
        await TestWait.UntilAsync(() => task.Status == DownloadStatus.Completed);
    }

    [TestMethod]
    public async Task EmptyTitleUsesSafeFallback()
    {
        using TestDirectory directory = new();
        BlockingStemEngine engine = new(string.Empty, expectedStarts: 1);
        await using DownloadQueueService queue = CreateQueue(directory.Root, engine, concurrency: 1);
        using DownloadTask task = CreateTask(directory.Root, 6, initialTitle: string.Empty);

        await queue.EnqueueAsync(task);
        await engine.AllStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.AreEqual("download", task.StableOutputStem);

        engine.Release.TrySetResult(true);
        await TestWait.UntilAsync(() => task.Status == DownloadStatus.Completed);
    }

    [TestMethod]
    public async Task DuplicateTitleGetsDeterministicCollisionSuffix()
    {
        using TestDirectory directory = new();
        await File.WriteAllTextAsync(directory.Combine("title.mp4"), "existing");
        BlockingStemEngine engine = new("title", expectedStarts: 1);
        await using DownloadQueueService queue = CreateQueue(directory.Root, engine, concurrency: 1);
        using DownloadTask task = CreateTask(directory.Root, 7);

        await queue.EnqueueAsync(task);
        await engine.AllStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.AreEqual("title (2)", task.StableOutputStem);

        engine.Release.TrySetResult(true);
        await TestWait.UntilAsync(() => task.Status == DownloadStatus.Completed);
    }

    [TestMethod]
    public async Task ExistingPartFileForcesCollisionSuffix()
    {
        using TestDirectory directory = new();
        await File.WriteAllTextAsync(directory.Combine("title.f137.mp4.part"), "partial");
        BlockingStemEngine engine = new("title", expectedStarts: 1);
        await using DownloadQueueService queue = CreateQueue(directory.Root, engine, concurrency: 1);
        using DownloadTask task = CreateTask(directory.Root, 70);

        await queue.EnqueueAsync(task);
        await engine.AllStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.AreEqual("title (2)", task.StableOutputStem);

        engine.Release.TrySetResult(true);
        await TestWait.UntilAsync(() => task.Status == DownloadStatus.Completed);
    }

    [TestMethod]
    public async Task ConcurrentDuplicateTasksCannotCommitSameStem()
    {
        using TestDirectory directory = new();
        BlockingStemEngine engine = new("title", expectedStarts: 2);
        await using DownloadQueueService queue = CreateQueue(directory.Root, engine, concurrency: 2);
        using DownloadTask first = CreateTask(directory.Root, 8);
        using DownloadTask second = CreateTask(directory.Root, 9);

        await Task.WhenAll(queue.EnqueueAsync(first), queue.EnqueueAsync(second));
        await engine.AllStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        CollectionAssert.AreEquivalent(
            new[] { "title", "title (2)" },
            engine.StartedStems.ToArray());
        Assert.AreNotEqual(first.StableOutputStem, second.StableOutputStem, true);

        engine.Release.TrySetResult(true);
        await TestWait.UntilAsync(() =>
            first.Status == DownloadStatus.Completed &&
            second.Status == DownloadStatus.Completed);
    }

    private static DownloadQueueService CreateQueue(
        string root,
        IDownloadEngine engine,
        int concurrency)
    {
        TestSettingsService settings = new(new AppSettings
        {
            DownloadPath = root,
            MaxConcurrentDownloads = concurrency
        });

        return new DownloadQueueService(
            new[] { engine },
            settings,
            new ImmediateDispatcher(),
            new TestLoggingService());
    }

    private static DownloadTask CreateTask(string folder, int index, string initialTitle = "www.youtube.com") =>
        new()
        {
            Url = $"https://example.com/video/{index}",
            Title = initialTitle,
            SaveFolder = folder,
            EngineType = DownloadEngineType.YtDlp,
            DownloadMode = DownloadMode.Video
        };

    private static MediaInfo CreateMetadata(string title) =>
        new(title, null, null, null, false, null, Array.Empty<MediaFormatInfo>());

    private sealed class BlockingStemEngine(string metadataTitle, int expectedStarts) : IDownloadEngine
    {
        private int _starts;

        public DownloadEngineType EngineType => DownloadEngineType.YtDlp;
        public bool SupportsPause => false;
        public ConcurrentQueue<string> StartedStems { get; } = new();
        public TaskCompletionSource<bool> AllStarted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> Release { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<MediaInfo?> GetMediaInfoAsync(
            DownloadTask task,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<MediaInfo?>(CreateMetadata(metadataTitle));

        public async Task<DownloadEngineResult> DownloadAsync(
            DownloadTask task,
            IProgress<DownloadProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            StartedStems.Enqueue(task.StableOutputStem);
            if (Interlocked.Increment(ref _starts) == expectedStarts)
            {
                AllStarted.TrySetResult(true);
            }

            await Release.Task.WaitAsync(cancellationToken);
            return Success();
        }
    }

    private sealed class PauseResumeStemEngine(string metadataTitle) : IDownloadEngine
    {
        private int _runs;
        private int _metadataCalls;

        public DownloadEngineType EngineType => DownloadEngineType.YtDlp;
        public bool SupportsPause => true;
        public int MetadataCalls => Volatile.Read(ref _metadataCalls);
        public ConcurrentQueue<string> StartedStems { get; } = new();
        public TaskCompletionSource<bool> FirstStarted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> SecondStarted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> Release { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<MediaInfo?> GetMediaInfoAsync(
            DownloadTask task,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _metadataCalls);
            return Task.FromResult<MediaInfo?>(CreateMetadata(metadataTitle));
        }

        public async Task<DownloadEngineResult> DownloadAsync(
            DownloadTask task,
            IProgress<DownloadProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            int run = Interlocked.Increment(ref _runs);
            StartedStems.Enqueue(task.StableOutputStem);
            if (run == 1)
            {
                FirstStarted.TrySetResult(true);
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return DownloadEngineResult.Cancelled();
                }
            }
            else
            {
                SecondStarted.TrySetResult(true);
                await Release.Task.WaitAsync(cancellationToken);
            }

            return Success();
        }
    }

    private sealed class RetryStemEngine : IDownloadEngine
    {
        private int _metadataCalls;
        private int _runs;

        public DownloadEngineType EngineType => DownloadEngineType.YtDlp;
        public bool SupportsPause => false;
        public ConcurrentQueue<string> StartedStems { get; } = new();

        public Task<MediaInfo?> GetMediaInfoAsync(
            DownloadTask task,
            CancellationToken cancellationToken = default)
        {
            int call = Interlocked.Increment(ref _metadataCalls);
            return Task.FromResult<MediaInfo?>(CreateMetadata(
                call == 1 ? "retry title" : "changed retry title"));
        }

        public Task<DownloadEngineResult> DownloadAsync(
            DownloadTask task,
            IProgress<DownloadProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            StartedStems.Enqueue(task.StableOutputStem);
            return Task.FromResult(Interlocked.Increment(ref _runs) == 1
                ? DownloadEngineResult.Failed("expected", "first attempt fails")
                : Success());
        }
    }

    private static DownloadEngineResult Success() =>
        new(
            DownloadEngineOutcome.Success,
            Array.Empty<string>(),
            1,
            1,
            1,
            SuccessfulItems: 1);
}

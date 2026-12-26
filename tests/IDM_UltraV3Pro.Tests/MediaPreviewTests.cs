using IDM_UltraV3Pro.Downloads;
using IDM_UltraV3Pro.Infrastructure;
using IDM_UltraV3Pro.Models;
using IDM_UltraV3Pro.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IDM_UltraV3Pro.Tests;

[TestClass]
public sealed class MediaPreviewTests
{
    private static MediaInfo Sample() => new("Clip", null, null, null, false, null,
    [
        new("hdr", "", "webm", 3840, 2160, 60, "vp09", "none", 4000, 1500, DynamicRange: "HDR10"),
        new("hd", "", "mp4", 1920, 1080, 60, "av01.0", "none", 2000, 1200, DynamicRange: "SDR"),
        new("fast", "", "mp4", 1280, 720, 60, "avc1.64", "mp4a.40.2", 900, 900, DynamicRange: "SDR"),
        new("small", "", "mp4", 1280, 720, 30, "avc1", "aac", 500, 600, true, "SDR"),
        new("aac", "", "m4a", null, null, null, null, "mp4a.40.2", 100, 128),
        new("opus", "", "webm", null, null, null, "none", "opus", 150, 192)
    ]);

    [TestMethod]
    public async Task FilterIntersectionControlsSelectionWithoutMutatingTheTask()
    {
        using TestDirectory directory = new();
        await using var queue = CreateQueue(directory, new PreviewEngine());
        using var task = CreateTask(directory);
        var picker = new MediaSelectionViewModel(Sample(), task, queue);
        await picker.CheckFolderAsync(directory.Root, default);
        picker.Filters[0].Selected = "720p";
        Assert.AreEqual(2, picker.Tracks.Count);
        picker.Selected = picker.Tracks.Single(t => t.Format.FormatId == "small");
        picker.Filters[3].Selected = "H.264";
        Assert.AreEqual("small", picker.Selected!.Format.FormatId);
        picker.Filters[2].Selected = "HDR10";
        Assert.IsTrue(picker.NoMatches);
        Assert.IsFalse(picker.CanConfirm);
        picker.AudioOnly = true;
        Assert.IsFalse(picker.ShowFilters);
        Assert.AreEqual("opus", picker.Selected!.Format.FormatId);
        picker.AudioOnly = false;
        Assert.IsFalse(picker.HasRecommendation);
        picker.ClearFiltersCommand.Execute(null);
        picker.Filters[4].Selected = UiText.Get("WithAudio");
        picker.Filters[1].Selected = "60 FPS";
        Assert.AreEqual("fast", picker.Tracks.Single().Format.FormatId);
        Assert.IsTrue(picker.CanConfirm);
        Assert.AreEqual("", task.SelectedFormat);
        Assert.AreEqual(0, queue.Tasks.Count);
    }

    [TestMethod]
    public async Task RecommendationsRespectQualitySpaceCompatibilityAndCombinedSize()
    {
        using TestDirectory directory = new();
        await using var queue = CreateQueue(directory, new PreviewEngine());
        foreach (var (preset, height, expected) in new[]
                 {
                     (MediaPreset.BestQuality, "best", "hdr+opus"),
                     (MediaPreset.Mp4FullHd, "1080", "hd+aac"),
                     (MediaPreset.SaveSpace, "720", "small"),
                     (MediaPreset.Compatibility, "best", "fast"),
                     (MediaPreset.Custom, "720", "fast")
                 })
        {
            using var task = CreateTask(directory);
            task.Preset = preset;
            task.DownloadMode = preset == MediaPreset.Compatibility ? DownloadMode.BestCompatible : DownloadMode.Video;
            task.PreferredContainer = preset == MediaPreset.BestQuality ? "mkv" : "mp4";
            task.PreferredResolution = height;
            var picker = new MediaSelectionViewModel(Sample(), task, queue);
            await picker.CheckFolderAsync(directory.Root, default);
            Assert.IsTrue(picker.HasRecommendation);
            StringAssert.Contains(picker.Recommendation, expected);
            picker.Selected = picker.Tracks.Last();
            picker.Companion = picker.AudioTracks.Last();
            picker.UseRecommendationCommand.Execute(null);
            picker.Apply();
            Assert.AreEqual(expected, task.SelectedFormat, preset.ToString());
        }
    }

    [TestMethod]
    public async Task MissingResolutionMatchRequiresAnExplicitSelection()
    {
        using TestDirectory directory = new();
        await using var queue = CreateQueue(directory, new PreviewEngine());
        using var task = CreateTask(directory);
        task.PreferredResolution = "480";
        var picker = new MediaSelectionViewModel(Sample(), task, queue);
        await picker.CheckFolderAsync(directory.Root, default);
        Assert.IsFalse(picker.HasRecommendation);
        Assert.IsNull(picker.Selected);
        Assert.IsFalse(picker.CanConfirm);
        picker.Selected = picker.Tracks.Last();
        Assert.IsTrue(picker.CanConfirm);
        picker.Apply();
        Assert.AreEqual("small", task.SelectedFormat);
    }

    [TestMethod]
    public async Task AudioOnlyRequestWithoutAudioCannotSilentlyEnqueueVideo()
    {
        using TestDirectory directory = new();
        await using var queue = CreateQueue(directory, new PreviewEngine());
        using var task = CreateTask(directory);
        task.DownloadMode = DownloadMode.AudioOnly;
        MediaInfo sample = Sample();
        var picker = new MediaSelectionViewModel(sample with { Formats = [sample.Formats[0]] }, task, queue);
        await picker.CheckFolderAsync(directory.Root, default);
        Assert.IsFalse(picker.HasAudio);
        Assert.IsTrue(picker.AudioOnly);
        Assert.IsFalse(picker.CanConfirm);
        Assert.Throws<InvalidOperationException>(picker.Apply);
        Assert.AreEqual(DownloadMode.AudioOnly, task.DownloadMode);
        picker.AudioOnly = false;
        Assert.IsTrue(picker.CanConfirm);
        Assert.AreEqual(UiText.Get("Silent"), picker.Guidance);
    }

    [TestMethod]
    public async Task ChangingContainerUpdatesAnAutomaticSelectionButNotAnExplicitOverride()
    {
        using TestDirectory directory = new();
        await using var queue = CreateQueue(directory, new PreviewEngine());
        using var task = CreateTask(directory);
        MediaInfo sample = Sample();
        var picker = new MediaSelectionViewModel(sample, task, queue);
        await picker.CheckFolderAsync(directory.Root, default);
        Assert.AreEqual("aac", picker.Companion!.Format.FormatId);
        picker.Container = "webm";
        Assert.AreEqual("opus", picker.Companion!.Format.FormatId);
        picker.Selected = picker.Tracks.First(t => t.Format.FormatId == "fast");
        Assert.AreEqual(UiText.Get("WebmWarning"), picker.Guidance);
        picker.Container = "mkv";
        Assert.AreEqual("fast", picker.Selected!.Format.FormatId);
        picker.UseRecommendationCommand.Execute(null);
        Assert.AreEqual("hdr", picker.Selected!.Format.FormatId);
        picker.Container = "mp4";
        picker.Companion = picker.AudioTracks.Single(t => t.Format.FormatId == "opus");
        picker.Container = "mkv";
        picker.Container = "mp4";
        Assert.AreEqual("opus", picker.Companion!.Format.FormatId);
    }

    [TestMethod]
    public void CodecAliasesRetainUnknownAndNonAacDetails()
    {
        Assert.AreEqual("H.265", StreamRecommendation.Codec("hvc1.1.6.L90"));
        Assert.AreEqual("AV1", StreamRecommendation.Codec("av01.0"));
        Assert.AreEqual("VP9", StreamRecommendation.Codec("vp09.2"));
        Assert.AreEqual("Opus", StreamRecommendation.Codec("opus"));
        Assert.AreEqual("xyz.new", StreamRecommendation.Codec("xyz.new"));
        Assert.AreEqual("mp4a.69", StreamRecommendation.Codec("mp4a.69"));
    }

    [TestMethod]
    public async Task PreviewDoesNotQueueOrReserveAndIsConsumedByTheFirstAttemptOnly()
    {
        using TestDirectory directory = new();
        var engine = new PreviewEngine();
        await using var queue = CreateQueue(directory, engine);
        using DownloadTask task = CreateTask(directory);
        MediaInfo info = await queue.PreviewMediaAsync(task, default);
        Assert.AreEqual("Song", task.Title);
        Assert.AreEqual("", task.ThumbnailUrl);
        Assert.IsNotNull(info.ThumbnailUrl);
        Assert.AreEqual(0, queue.Tasks.Count);
        Assert.AreEqual(DownloadStatus.Created, task.Status);
        Assert.AreEqual("", task.StableOutputStem);
        Assert.AreEqual("Song", await queue.PreviewOutputStemAsync(directory.Root, task.Title, default));
        Assert.AreEqual("Song", await queue.PreviewOutputStemAsync(directory.Root, task.Title, default));

        await File.WriteAllTextAsync(directory.Combine("Song.f137.mp4.part"), "untouched");
        await queue.EnqueueAsync(task);
        await TestWait.UntilAsync(() => task.IsFailed && queue.RunningCount == 0);
        Assert.AreEqual(1, engine.MetadataCalls);
        Assert.AreEqual("Song (2)", task.StableOutputStem);
        Assert.AreEqual("Song (3)", await queue.PreviewOutputStemAsync(directory.Root, task.Title, default));
        await queue.RetryAsync(task);
        await TestWait.UntilAsync(() => task.IsFailed && queue.RunningCount == 0);
        Assert.AreEqual(2, engine.MetadataCalls);
        Assert.AreEqual("Song (2)", task.StableOutputStem);
    }

    [TestMethod]
    public async Task ExpiredPreviewOrChangedSettingsOrLinkRequireFreshPreflight()
    {
        foreach (string change in new[] { "age", "settings", "url" })
        {
            using TestDirectory directory = new();
            var engine = new PreviewEngine();
            var clock = new PreviewClock();
            var settings = new TestSettingsService(new AppSettings { DownloadPath = directory.Root });
            await using var queue = new DownloadQueueService([engine], settings, new ImmediateDispatcher(), new TestLoggingService(), clock);
            using DownloadTask task = CreateTask(directory);
            await queue.PreviewMediaAsync(task, default);
            if (change == "age")
            {
                clock.Elapsed = TimeSpan.FromMinutes(5);
            }
            else if (change == "settings")
            {
                await settings.SaveAsync(settings.Current);
            }
            else
            {
                task.Url = "https://example.invalid/another";
            }

            await queue.EnqueueAsync(task);
            await TestWait.UntilAsync(() => task.IsFailed);
            Assert.AreEqual(2, engine.MetadataCalls, change);
            Assert.AreEqual("Fresh title", task.StableOutputStem, change);
        }
    }

    [TestMethod]
    public async Task CancellationOrPlaylistNeverAddsTaskOrCommitsName()
    {
        using TestDirectory directory = new();
        var engine = new PreviewEngine { Playlist = true };
        await using var queue = CreateQueue(directory, engine);
        using DownloadTask task = CreateTask(directory);
        await Assert.ThrowsAsync<OperationCanceledException>(() => queue.PreviewMediaAsync(task, new CancellationToken(true)));
        Assert.AreEqual(0, engine.MetadataCalls);
        await Assert.ThrowsAsync<InvalidOperationException>(() => queue.PreviewMediaAsync(task, default));
        Assert.AreEqual(0, queue.Tasks.Count);
        Assert.AreEqual(DownloadStatus.Created, task.Status);
        Assert.AreEqual(string.Empty, task.StableOutputStem);
    }

    private static DownloadTask CreateTask(TestDirectory directory) => new()
    {
        SaveFolder = directory.Root,
        Url = "https://example.invalid/clip"
    };

    private static DownloadQueueService CreateQueue(TestDirectory directory, IDownloadEngine engine) =>
        new([engine], new TestSettingsService(new AppSettings { DownloadPath = directory.Root }),
            new ImmediateDispatcher(), new TestLoggingService());

    private sealed class PreviewClock : TimeProvider
    {
        public TimeSpan Elapsed { get; set; }
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Elapsed.Ticks;
    }

    private sealed class PreviewEngine : IDownloadEngine
    {
        public int MetadataCalls { get; private set; }
        public bool Playlist { get; init; }
        public DownloadEngineType EngineType => DownloadEngineType.YtDlp;
        public bool SupportsPause => true;

        public Task<MediaInfo?> GetMediaInfoAsync(DownloadTask task, CancellationToken cancellationToken = default)
        {
            MetadataCalls++;
            return Task.FromResult<MediaInfo?>(new MediaInfo(
                MetadataCalls == 1 ? "Song" : "Fresh title", "Artist", null,
                "https://example.invalid/cover", Playlist, null, []));
        }

        public Task<DownloadEngineResult> DownloadAsync(DownloadTask task,
            IProgress<DownloadProgress>? progress = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(DownloadEngineResult.Failed("test", "offline"));
    }
}

using System.Net;
using System.Net.Http;
using IDM_UltraV3Pro.Downloads;
using IDM_UltraV3Pro.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IDM_UltraV3Pro.Tests;

[TestClass]
public sealed class DirectHttpDownloadTests
{
    private static readonly byte[] Content = [1, 2, 3, 4];

    [TestMethod]
    public async Task SuccessfulResponseClosesTheWriterBeforePublishingTheFile()
    {
        using TestDirectory directory = new();
        var result = await DownloadAsync(directory);
        Assert.IsTrue(result.IsSuccess, result.ErrorMessage);
        Assert.AreEqual(directory.Combine("clip.mp4"), result.OutputFiles.Single());
        CollectionAssert.AreEqual(Content, await File.ReadAllBytesAsync(result.OutputFiles.Single()));
        Assert.IsFalse(File.Exists(directory.Combine("clip.mp4.part")));
    }

    [TestMethod]
    public async Task FileAppearingDuringTransferIsPreservedAndCompletedBytesAreNotLost()
    {
        using TestDirectory directory = new();
        string other = directory.Combine("clip.mp4");
        using var engine = new DirectHttpDownloadEngine(new ResponseHandler(null));
        using DownloadTask task = new() { Url = "https://example.com/clip.mp4", SaveFolder = directory.Root };
        var result = await engine.DownloadAsync(task, new OnProgress(() => File.WriteAllText(other, "other")));
        Assert.IsTrue(result.IsSuccess, result.ErrorMessage);
        Assert.AreEqual("other", await File.ReadAllTextAsync(other));
        Assert.AreEqual(directory.Combine("clip (1).mp4"), result.OutputFiles.Single());
        CollectionAssert.AreEqual(Content, await File.ReadAllBytesAsync(result.OutputFiles.Single()));
        Assert.AreEqual(2, Directory.GetFiles(directory.Root).Length);
    }

    [TestMethod]
    public async Task UnsolicitedPartialContentMustNotBecomeACompletedDownload()
    {
        using TestDirectory directory = new();
        using var engine = new DirectHttpDownloadEngine(new ResponseHandler(null, status: HttpStatusCode.PartialContent));
        using DownloadTask task = new() { Url = "https://example.com/clip.mp4", SaveFolder = directory.Root };
        var result = await engine.DownloadAsync(task);
        Assert.IsFalse(result.IsSuccess);
        Assert.AreEqual(0, Directory.GetFiles(directory.Root).Length);
    }

    private sealed class OnProgress(Action callback) : IProgress<DownloadProgress>
    {
        public void Report(DownloadProgress value) => callback();
    }

    [TestMethod]
    public async Task ExistingPartialAndControlFilesBelongToOtherDownloads()
    {
        using TestDirectory directory = new();
        var part = directory.Combine("clip.mp4.part");
        var control = directory.Combine("clip (1).mp4.aria2");
        await File.WriteAllTextAsync(part, "resume me");
        await File.WriteAllTextAsync(control, "keep");
        var result = await DownloadAsync(directory);
        Assert.IsTrue(File.Exists(part), "Never clean up another task's partial file.");
        Assert.AreEqual("resume me", await File.ReadAllTextAsync(part));
        Assert.AreEqual("keep", await File.ReadAllTextAsync(control));
        Assert.IsTrue(result.IsSuccess, result.ErrorMessage);
        Assert.AreEqual(directory.Combine("clip (2).mp4"), result.OutputFiles.Single());
    }

    [TestMethod]
    public async Task ShortResponseDoesNotPublishOrLeaveItsOwnPartial()
    {
        using TestDirectory directory = new();
        var result = await DownloadAsync(directory, Content.Length + 1);
        Assert.AreEqual("length_mismatch", result.ErrorCode);
        Assert.IsFalse(File.Exists(directory.Combine("clip.mp4")));
        Assert.IsFalse(File.Exists(directory.Combine("clip.mp4.part")));
    }

    [TestMethod]
    public async Task InsufficientSpaceRejectsOversizedResponseBeforeWritingAndAllowsRetry()
    {
        using TestDirectory directory = new();
        var result = await DownloadAsync(directory, long.MaxValue);
        Assert.AreEqual("direct_download_failed", result.ErrorCode);
        StringAssert.Contains(result.ErrorMessage!, "磁盘空间不足");
        Assert.AreEqual(0, Directory.GetFiles(directory.Root).Length);
        Assert.IsTrue((await DownloadAsync(directory)).IsSuccess);
    }

    [TestMethod]
    public async Task InterruptedStreamCleansOnlyItsOwnPartialAndAllowsRetry()
    {
        using TestDirectory directory = new();
        using var engine = new DirectHttpDownloadEngine(new ResponseHandler(null, interrupted: true));
        using DownloadTask task = new() { Url = "https://media.example.invalid/clip.mp4", SaveFolder = directory.Root };
        var interrupted = await engine.DownloadAsync(task);
        Assert.AreEqual("direct_download_failed", interrupted.ErrorCode);
        StringAssert.Contains(interrupted.ErrorMessage!, "lost connection");
        Assert.AreEqual(0, Directory.GetFiles(directory.Root).Length);
        Assert.IsTrue((await DownloadAsync(directory)).IsSuccess);
    }

    [TestMethod]
    public async Task StalledReadTimesOutAndReleasesItsTemporaryFile()
    {
        using TestDirectory directory = new();
        using var engine = new DirectHttpDownloadEngine(new StalledHandler())
        {
            InactivityTimeout = TimeSpan.FromMilliseconds(300)
        };
        using DownloadTask task = new() { Url = "https://example.com/clip.mp4", SaveFolder = directory.Root };
        var result = await engine.DownloadAsync(task).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.AreEqual("direct_timeout", result.ErrorCode);
        Assert.AreEqual(0, Directory.GetFiles(directory.Root).Length);
        Assert.IsTrue((await DownloadAsync(directory)).IsSuccess);
    }

    [TestMethod]
    public async Task CancellingAStalledReadIsNotReportedAsTimeout()
    {
        using TestDirectory directory = new();
        using var handler = new StalledHandler();
        using var engine = new DirectHttpDownloadEngine(handler);
        using DownloadTask task = new() { Url = "https://example.com/clip.mp4", SaveFolder = directory.Root };
        using var cancel = new CancellationTokenSource();
        var pending = engine.DownloadAsync(task, cancellationToken: cancel.Token);
        await handler.Waiting.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancel.Cancel();
        var result = await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.AreEqual(DownloadEngineOutcome.Cancelled, result.Outcome);
        Assert.AreEqual(0, Directory.GetFiles(directory.Root).Length);
    }

    private sealed class StalledHandler : HttpMessageHandler
    {
        public TaskCompletionSource Waiting { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(new StalledStream(Waiting)),
                RequestMessage = request
            });
    }

    private sealed class StalledStream(TaskCompletionSource waiting) : MemoryStream(Content)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Position == 0)
            {
                return await base.ReadAsync(buffer[..2], cancellationToken);
            }

            waiting.TrySetResult();
            await Task.Delay(TimeSpan.FromSeconds(3), cancellationToken);
            return 0;
        }
    }

    private static async Task<DownloadEngineResult> DownloadAsync(TestDirectory directory, long? size = null)
    {
        using var engine = new DirectHttpDownloadEngine(new ResponseHandler(size));
        using DownloadTask task = new() { Url = "https://media.example.invalid/clip.mp4", SaveFolder = directory.Root };
        return await engine.DownloadAsync(task);
    }

    private sealed class InterruptedStream() : MemoryStream(Content)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            Position == 0 ? base.ReadAsync(buffer[..2], cancellationToken) : throw new IOException("lost connection");
    }

    private sealed class ResponseHandler(long? size, bool interrupted = false, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            HttpContent content = interrupted ? new StreamContent(new InterruptedStream()) : new ByteArrayContent(Content);
            content.Headers.ContentLength = size ?? Content.Length;
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = content,
                RequestMessage = request
            });
        }
    }
}

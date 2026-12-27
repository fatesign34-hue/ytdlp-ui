using IDM_UltraV3Pro.Downloads;
using IDM_UltraV3Pro.Models.Dependencies;
using IDM_UltraV3Pro.Processes;
using IDM_UltraV3Pro.Services.Dependencies;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IDM_UltraV3Pro.Tests;

[TestClass]
public sealed class MediaProcessorTests
{
    [TestMethod]
    public async Task CancelBeforeProcessingCreatesNoDirectoryAndStartsNoTool()
    {
        using var folder = new TestDirectory();
        string input = await InputAsync(folder);
        var runner = new Runner((_, _) => Result(cancelled: true));
        var processor = Create(runner);
        var result = await processor.ConvertToMp4Async(
            input, folder.Combine("unused", "out.mp4"), cancellationToken: new CancellationToken(true));
        Assert.IsTrue(result.WasCancelled);
        Assert.AreEqual("cancelled", result.ErrorCode);
        Assert.AreEqual(0, runner.Calls);
        Assert.IsFalse(Directory.Exists(folder.Combine("unused")));
    }

    [TestMethod]
    public async Task CancelDuringProbeIsNotReportedAsAMissingDependency()
    {
        using var folder = new TestDirectory();
        string input = await InputAsync(folder);
        using var cancel = new CancellationTokenSource();
        var runner = new Runner((_, _) =>
        {
            cancel.Cancel();
            return Result(cancelled: true);
        });
        var result = await Create(runner).RemuxAsync(input, folder.Combine("out.mkv"), cancellationToken: cancel.Token);
        Assert.IsTrue(result.WasCancelled);
        Assert.IsFalse(result.Succeeded);
        Assert.AreEqual("cancelled", result.ErrorCode);
        Assert.AreEqual(1, runner.Calls);
        CollectionAssert.AreEqual(new[] { input }, Directory.GetFiles(folder.Root));
    }

    [TestMethod]
    public async Task StandaloneProbePropagatesStructuredCancellation()
    {
        using var folder = new TestDirectory();
        string input = await InputAsync(folder);
        var runner = new Runner((_, _) => Result(cancelled: true));
        await Assert.ThrowsAsync<OperationCanceledException>(() => Create(runner).ProbeAsync(input));
        Assert.AreEqual(1, runner.Calls);
    }

    [TestMethod]
    public async Task FailedProbeIsNotMistakenForCancellation()
    {
        using var folder = new TestDirectory();
        string input = await InputAsync(folder);
        var runner = new Runner((_, _) => Result(exit: 1));
        var result = await Create(runner).RemuxAsync(input, folder.Combine("bad.mkv"));
        Assert.IsFalse(result.Succeeded);
        Assert.IsFalse(result.WasCancelled);
        Assert.IsFalse(string.IsNullOrWhiteSpace(result.ErrorCode));
        Assert.AreEqual(1, runner.Calls);
    }

    [TestMethod]
    public async Task CancelledEncoderRemovesOnlyItsOwnScratchFile()
    {
        using var folder = new TestDirectory();
        string input = await InputAsync(folder);
        string target = folder.Combine("out.mp4");
        await File.WriteAllTextAsync(target, "previous");
        var runner = new Runner((request, call) =>
        {
            if (call == 1)
            {
                return Result("{}");
            }

            File.WriteAllText(request.Arguments.Last(), "unfinished");
            return Result(cancelled: true);
        });
        var result = await Create(runner).ConvertToMp4Async(input, target);
        Assert.IsTrue(result.WasCancelled);
        Assert.IsFalse(result.Succeeded);
        Assert.AreEqual(2, runner.Calls);
        Assert.AreEqual("previous", await File.ReadAllTextAsync(target));
        Assert.AreEqual("original", await File.ReadAllTextAsync(input));
        CollectionAssert.AreEquivalent(new[] { input, target }, Directory.GetFiles(folder.Root));
    }

    [TestMethod]
    public async Task OptionalNullProbeMetadataDoesNotDiscardUsableStreams()
    {
        using var folder = new TestDirectory();
        string input = await InputAsync(folder);
        const string json = """
            {"format":{"duration":"N/A","size":"1234"},"streams":[
              {"index":0,"codec_type":"video","width":1280,"height":720,"channels":null,"tags":null},
              {"index":1,"codec_type":"audio","width":null,"channels":2,"tags":{"language":"eng"}}
            ]}
            """;
        var probe = await Create(new Runner((_, _) => Result(json))).ProbeAsync(input);
        Assert.IsNull(probe.Duration);
        Assert.AreEqual(1234L, probe.FileSize);
        Assert.AreEqual(2, probe.Streams.Count);
        Assert.AreEqual(720, probe.Streams[0].Height);
        Assert.IsNull(probe.Streams[0].Channels);
        Assert.IsNull(probe.Streams[1].Width);
        Assert.AreEqual(2, probe.Streams[1].Channels);
        Assert.AreEqual("eng", probe.Streams[1].Language);
    }

    [TestMethod]
    public async Task InvalidDurationsCannotOverflowOrProduceNegativeProgress()
    {
        using var folder = new TestDirectory();
        string input = await InputAsync(folder);
        foreach (var seconds in new[] { "NaN", "Infinity", "1e30", "-1" })
        {
            var json = "{\"format\":{\"duration\":\"" + seconds + "\"}}";
            var probe = await Create(new Runner((_, _) => Result(json))).ProbeAsync(input);
            Assert.IsNull(probe.Duration);
        }
    }

    private static async Task<string> InputAsync(TestDirectory folder)
    {
        string path = folder.Combine("input.webm");
        await File.WriteAllTextAsync(path, "original");
        return path;
    }

    private static FfmpegMediaProcessor Create(Runner runner) =>
        new(new Resolver(), runner, new TestLoggingService());

    private static ProcessResult Result(string output = "", int exit = 0, bool cancelled = false)
    {
        var now = DateTimeOffset.UtcNow;
        return new ProcessResult(exit, output, "", now, now, TimeSpan.Zero, cancelled, false, true, false, null);
    }

    private sealed class Runner(Func<ProcessRequest, int, ProcessResult> respond) : IProcessRunner
    {
        public int Calls { get; private set; }

        public Task<ProcessResult> RunAsync(ProcessRequest request, Action<ProcessOutputLine>? onOutput = null,
            CancellationToken cancellationToken = default) => Task.FromResult(respond(request, ++Calls));
    }

    private sealed class Resolver : IDependencyResolver
    {
        public Task<DependencyResolutionResult> ResolveAsync(string executableId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new DependencyResolutionResult("ffmpeg", executableId, executableId + ".exe", DependencyResolutionSource.ManagedTools, null));

        public void Invalidate() { }
    }
}

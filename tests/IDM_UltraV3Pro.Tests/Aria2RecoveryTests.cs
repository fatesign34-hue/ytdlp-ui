using System.Net;
using System.Net.Http;
using IDM_UltraV3Pro.Downloads;
using IDM_UltraV3Pro.Models;
using IDM_UltraV3Pro.Models.Dependencies;
using IDM_UltraV3Pro.Processes;
using IDM_UltraV3Pro.Services.Dependencies;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IDM_UltraV3Pro.Tests;

[TestClass]
public sealed class Aria2RecoveryTests
{
    [TestMethod]
    public async Task FailureDoesNotPublishHalfAFileOrStealTheOriginalNameFromFallback()
    {
        using TestDirectory dir = new();
        using var fallback = new DirectHttpDownloadEngine(new CompleteResponse());
        var engine = CreateEngine(dir, fallback, new InterruptedRunner(false));
        using DownloadTask task = NewTask(dir);
        var result = await engine.DownloadAsync(task);
        Assert.IsTrue(result.IsSuccess);
        Assert.AreEqual(dir.Combine("movie.mp4"), result.OutputFiles.Single());
        Assert.AreEqual("complete", await File.ReadAllTextAsync(result.OutputFiles.Single()));
        Assert.AreEqual(1, Directory.GetFiles(dir.Root).Length);
    }

    [TestMethod]
    public async Task CancelDoesNotLeaveAFinalFileOrDeleteExistingPartialData()
    {
        using TestDirectory dir = new();
        string other = dir.Combine("movie.mp4.part");
        await File.WriteAllTextAsync(other, "keep");
        using var fallback = new DirectHttpDownloadEngine(new CompleteResponse());
        var engine = CreateEngine(dir, fallback, new InterruptedRunner(true));
        using DownloadTask task = NewTask(dir);
        var result = await engine.DownloadAsync(task);
        Assert.AreEqual(DownloadEngineOutcome.Cancelled, result.Outcome);
        Assert.AreEqual("keep", await File.ReadAllTextAsync(other));
        Assert.AreEqual(1, Directory.GetFiles(dir.Root).Length);
    }

    private static Aria2DownloadEngine CreateEngine(TestDirectory dir, DirectHttpDownloadEngine fallback, IProcessRunner runner) =>
        new(new Resolver(), new TestSettingsService(new AppSettings { DownloadPath = dir.Root }), runner, fallback);

    private static DownloadTask NewTask(TestDirectory dir) => new()
    {
        DownloadMode = DownloadMode.DirectFile,
        Url = "https://example.invalid/movie.mp4",
        SaveFolder = dir.Root
    };

    private sealed class Resolver : IDependencyResolver
    {
        public Task<DependencyResolutionResult> ResolveAsync(string executableId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new DependencyResolutionResult(executableId, executableId, "fake.exe", DependencyResolutionSource.ManagedTools, null));

        public void Invalidate() { }
    }

    private sealed class CompleteResponse : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                RequestMessage = request,
                Content = new StringContent("complete")
            });
    }

    private sealed class InterruptedRunner(bool cancel) : IProcessRunner
    {
        public async Task<ProcessResult> RunAsync(ProcessRequest request, Action<ProcessOutputLine>? onOutput = null,
            CancellationToken cancellationToken = default)
        {
            var args = request.Arguments.ToList();
            string file = Path.Combine(args[args.IndexOf("--dir") + 1], args[args.IndexOf("--out") + 1]);
            await File.WriteAllTextAsync(file, "incomplete", cancellationToken);
            await File.WriteAllTextAsync(file + ".aria2", "control", cancellationToken);
            var now = DateTimeOffset.UtcNow;
            return new ProcessResult(1, "", "", now, now, TimeSpan.Zero, cancel, false, true, false, null);
        }
    }
}

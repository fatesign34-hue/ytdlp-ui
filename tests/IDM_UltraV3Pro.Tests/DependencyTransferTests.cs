using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using IDM_UltraV3Pro.Models.Dependencies;
using IDM_UltraV3Pro.Services.Dependencies;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IDM_UltraV3Pro.Tests;

[TestClass]
public sealed class DependencyTransferTests
{
    private static readonly Uri Source = new("https://github.com/yt-dlp/yt-dlp/releases/download/test/fixture.exe");
    private const string Tag = "\"version-A\"";

    private sealed class Stub(Func<int, HttpRequestMessage, HttpResponseMessage> next) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public List<(long? From, string? IfRange)> Headers { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Headers.Add((request.Headers.Range?.Ranges.Single().From, request.Headers.IfRange?.EntityTag?.Tag));
            return Task.FromResult(next(++Calls, request));
        }
    }

    private static FileDownloadService Service(Stub stub, TestLoggingService? log = null) =>
        new(new TrustedDownloadSourcePolicy(), log ?? new TestLoggingService(), stub, TimeSpan.FromSeconds(2), TimeSpan.FromMilliseconds(1));

    private static HttpResponseMessage Response(string data, long length = 6, int? from = null, string? tag = Tag)
    {
        var message = new HttpResponseMessage(from.HasValue ? HttpStatusCode.PartialContent : HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(System.Text.Encoding.ASCII.GetBytes(data))
        };
        message.Content.Headers.ContentLength = length;
        if (from.HasValue)
        {
            message.Content.Headers.ContentRange = new ContentRangeHeaderValue(from.Value, 5, 6);
        }

        if (tag != null)
        {
            message.Headers.ETag = EntityTagHeaderValue.Parse(tag);
        }

        return message;
    }

    [TestMethod]
    public async Task InterruptedTransferRequestsOnlyTheRemainderWithStrongValidator()
    {
        using TestDirectory root = new();
        var stub = new Stub((attempt, _) => attempt == 1 ? Response("ab") : Response("cdef", 4, 2));
        using var service = Service(stub);
        var result = await service.DownloadAsync(Source, root.Combine("pkg.partial"), 6, null, "yt-dlp");
        Assert.AreEqual(2L, stub.Headers[1].From);
        Assert.AreEqual(Tag, stub.Headers[1].IfRange);
        Assert.IsTrue(result.Success);
        Assert.AreEqual(6L, result.BytesWritten);
        Assert.AreEqual("abcdef", await File.ReadAllTextAsync(result.DestinationPath));
    }

    [TestMethod]
    public async Task IgnoredRangeRestartsFromZeroInsteadOfAppending()
    {
        using TestDirectory root = new();
        var stub = new Stub((attempt, _) => attempt == 1 ? Response("bad") : Response("abcdef", tag: "\"version-B\""));
        using var service = Service(stub);
        var result = await service.DownloadAsync(Source, root.Combine("pkg.partial"), 6, null, "yt-dlp");
        Assert.AreEqual(3L, stub.Headers[1].From);
        Assert.IsTrue(result.Success);
        Assert.AreEqual("abcdef", await File.ReadAllTextAsync(result.DestinationPath));
    }

    [TestMethod]
    public async Task A416CanOnlyRestartFromZero()
    {
        using TestDirectory root = new();
        var stub = new Stub((n, _) => n switch
        {
            1 => Response("old"),
            2 => new(HttpStatusCode.RequestedRangeNotSatisfiable),
            _ => Response("abcdef")
        });
        using var service = Service(stub);
        var result = await service.DownloadAsync(Source, root.Combine("pkg.partial"), 6, null, "yt-dlp");
        Assert.IsTrue(result.Success);
        Assert.AreEqual(3L, stub.Headers[1].From);
        Assert.IsNull(stub.Headers[2].From);
        Assert.AreEqual("abcdef", await File.ReadAllTextAsync(result.DestinationPath));
    }

    [TestMethod]
    public async Task InvalidPartialResponseIsNeverAppended()
    {
        foreach (var invalid in new Func<HttpResponseMessage>[]
        {
            () => Response("bcdef", 5, 1),
            () => Response("cdef", 4, 2, "\"other\""),
            () => Response("cdef", 3, 2),
            () => Response("cdef", 4, 2, "W/\"version-A\""),
            () => new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new StringContent("cdef") }
        })
        {
            using TestDirectory root = new();
            var stub = new Stub((n, _) => n == 1 ? Response("ab") : invalid());
            using var service = Service(stub);
            var result = await service.DownloadAsync(Source, root.Combine("pkg.partial"), 6, null, "yt-dlp");
            Assert.AreEqual(2L, stub.Headers[1].From);
            Assert.IsFalse(result.Success);
            Assert.IsFalse(File.Exists(result.DestinationPath));
        }
    }

    private static DependencyDescriptor Pin(string id = "yt-dlp", string contents = "abcdef") => new()
    {
        Id = id,
        DisplayName = id,
        Version = "1.2",
        MinimumVersion = "1.0",
        Architecture = "x64",
        DownloadUri = Source,
        FileName = id + ".exe",
        ArchiveType = DependencyArchiveType.None,
        ExecutableRelativePath = id + ".exe",
        VersionPattern = @"^(?<version>\d+\.\d+)$",
        ExpectedSizeBytes = 6,
        Sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(contents))),
        SourceUri = Source,
        LicenseName = "Test",
        LicenseUri = Source,
        Required = id != "other",
        UpdateChannel = "test"
    };

    private static async Task<string> InterruptAsync(TestDirectory root)
    {
        var stub = new Stub((n, _) => n == 1 ? Response("ab") : new(HttpStatusCode.ServiceUnavailable));
        using var download = Service(stub);
        var result = await download.DownloadPackageAsync(Pin(), root.Combine("pkg.partial"), root.Root, null);
        Assert.IsFalse(result.Success);
        Assert.AreEqual("HTTP_503", result.ErrorCode);
        Assert.AreEqual(5, stub.Calls);
        Assert.IsFalse(File.Exists(result.DestinationPath));
        return Directory.GetFiles(root.Root, "*.resume").Single();
    }

    [TestMethod]
    public async Task RetryAfterReopeningRevalidatesThePrefixAndPropagatesRangeAcrossRedirects()
    {
        using TestDirectory root = new();
        string checkpoint = await InterruptAsync(root);
        var stub = new Stub((n, _) =>
        {
            if (n > 1)
            {
                return Response("cdef", 4, 2);
            }

            return new(HttpStatusCode.Redirect) { Headers = { Location = new Uri("https://release-assets.githubusercontent.com/pkg") } };
        });
        using var download = Service(stub);
        var result = await download.DownloadPackageAsync(Pin(), root.Combine("next.partial"), root.Root, null);
        Assert.IsTrue(result.Success, result.ErrorMessage);
        Assert.AreEqual(2, stub.Headers.Count);
        Assert.IsTrue(stub.Headers.All(h => h.From == 2 && h.IfRange == Tag));
        Assert.AreEqual("abcdef", await File.ReadAllTextAsync(result.DestinationPath));
        Assert.IsFalse(File.Exists(checkpoint));
    }

    [TestMethod]
    public async Task CorruptExpiredOrDifferentlyPinnedPrefixIsNotReused()
    {
        foreach (var mode in new[] { "corrupt", "expired", "different" })
        {
            using TestDirectory root = new();
            string checkpoint = await InterruptAsync(root);
            if (mode == "corrupt")
            {
                var bytes = await File.ReadAllBytesAsync(checkpoint);
                bytes[^1] ^= 1;
                await File.WriteAllBytesAsync(checkpoint, bytes);
            }
            else if (mode == "expired")
            {
                File.SetLastWriteTimeUtc(checkpoint, DateTime.UtcNow.AddDays(-8));
            }

            string content = mode == "different" ? "ghijkl" : "abcdef";
            var stub = new Stub((_, _) => Response(content));
            using var download = Service(stub);
            var result = await download.DownloadPackageAsync(Pin(contents: content), root.Combine("next.partial"), root.Root, null);
            Assert.IsTrue(result.Success);
            Assert.IsNull(stub.Headers.Single().From);
            Assert.AreEqual(content, await File.ReadAllTextAsync(result.DestinationPath));
            Assert.AreEqual(mode == "different", File.Exists(checkpoint));
        }
    }

    [TestMethod]
    public async Task CancellationDuringResumedRequestClearsOnlyOwnedData()
    {
        using TestDirectory root = new();
        string checkpoint = await InterruptAsync(root);
        string other = root.Combine("unrelated.resume");
        await File.WriteAllTextAsync(other, "keep");
        using var stop = new CancellationTokenSource();
        var stub = new Stub((_, _) =>
        {
            stop.Cancel();
            throw new OperationCanceledException(stop.Token);
        });
        using var download = Service(stub);
        var result = await download.DownloadPackageAsync(Pin(), root.Combine("pkg.partial"), root.Root, null, stop.Token);
        Assert.IsTrue(result.Cancelled);
        Assert.AreEqual(2L, stub.Headers.Single().From);
        Assert.IsFalse(File.Exists(checkpoint));
        Assert.IsFalse(File.Exists(result.DestinationPath));
        Assert.AreEqual("keep", await File.ReadAllTextAsync(other));
    }

    [TestMethod]
    public async Task WeakOrMissingETagDoesNotProduceAnIfRange()
    {
        foreach (string? tag in new[] { null, "W/\"weak\"" })
        {
            using TestDirectory root = new();
            var stub = new Stub((n, _) => n == 1 ? Response("ab", tag: tag) : Response("cdef", 4, 2, null));
            using var download = Service(stub);
            var result = await download.DownloadPackageAsync(Pin(), root.Combine("pkg.partial"), root.Root, null);
            Assert.IsTrue(result.Success);
            Assert.AreEqual(2L, stub.Headers[1].From);
            Assert.IsNull(stub.Headers[1].IfRange);
            Assert.IsTrue(await new HashVerificationService().VerifySha256Async(result.DestinationPath, Pin().Sha256));
        }
    }

    [TestMethod]
    public async Task DisallowedRedirectOnRetryCannotPublishOrLeakLocation()
    {
        using TestDirectory root = new();
        var log = new TestLoggingService();
        var stub = new Stub((n, _) => n == 1 ? Response("ab") : new(HttpStatusCode.Redirect)
        {
            Headers = { Location = new Uri("https://example.invalid/do-not-log-this?test=sample") }
        });
        using var service = Service(stub, log);
        var r = await service.DownloadPackageAsync(Pin(), root.Combine("pkg.partial"), root.Root, null);
        Assert.AreEqual("REDIRECT_REJECTED", r.ErrorCode);
        Assert.AreEqual(2, stub.Calls);
        Assert.IsFalse(log.GetRecentEntries().Any(e => e.ToString().Contains("do-not-log-this")));
        Assert.IsEmpty(Directory.GetFiles(root.Root));
    }

    [TestMethod]
    public async Task RateLimitDoesNotRetryBeforeLongRetryAfter()
    {
        using TestDirectory root = new();
        var stub = new Stub((_, _) => new(HttpStatusCode.TooManyRequests)
        {
            Headers = { RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromMinutes(5)) }
        });
        using var service = Service(stub);
        var result = await service.DownloadAsync(Source, root.Combine("pkg.partial"), 6, null, "yt-dlp");
        Assert.AreEqual("HTTP_429", result.ErrorCode);
        Assert.AreEqual(1, stub.Calls);
        Assert.IsEmpty(Directory.GetFiles(root.Root));
    }

    [TestMethod]
    public async Task PermanentLengthOrEncodingErrorsDoNotRetry()
    {
        foreach (var mode in new[] { "wrong header", "extra bytes", "encoded" })
        {
            using TestDirectory root = new();
            var stub = new Stub((_, _) =>
            {
                var response = Response("abcdefg", mode == "wrong header" ? 7 : 6);
                if (mode == "encoded")
                {
                    response.Content.Headers.ContentEncoding.Add("gzip");
                }

                return response;
            });
            using var service = Service(stub);
            var result = await service.DownloadPackageAsync(Pin(), root.Combine("pkg.partial"), root.Root, null);
            Assert.AreEqual(mode == "encoded" ? "INVALID_ENCODING" : "LENGTH_MISMATCH", result.ErrorCode);
            Assert.AreEqual(1, stub.Calls);
            Assert.IsEmpty(Directory.GetFiles(root.Root));
        }
    }

    [TestMethod]
    public void ErrorsAreClassifiedWithoutRawExceptionText()
    {
        foreach (var (error, expected, retry) in new (Exception, string, bool)[]
        {
            (new HttpIOException(HttpRequestError.ResponseEnded, "private"), "RESPONSE_ENDED", true),
            (new HttpRequestException(HttpRequestError.NameResolutionError, "private"), "DNS_FAILED", true),
            (new HttpRequestException(HttpRequestError.SecureConnectionError, "private", new System.Security.Authentication.AuthenticationException()), "TLS_AUTH", false),
            (new HttpRequestException(HttpRequestError.SecureConnectionError, "private", new System.Net.Sockets.SocketException(10054)), "CONNECTION_LOST", true),
            (new TaskCanceledException("private", new TimeoutException()), "CONNECT_TIMEOUT", true),
            (new HttpRequestException("private", null, HttpStatusCode.Forbidden), "HTTP_403", false),
            (new IOException("private"), "PACKAGE_IO", false)
        })
        {
            var f = DependencyTransferFailure.Classify(error, false);
            Assert.AreEqual(expected, f.Code);
            Assert.AreEqual(retry, f.Retryable);
            Assert.IsFalse(f.Message.Contains("private"));
        }

        Assert.AreEqual("READ_TIMEOUT", DependencyTransferFailure.Classify(new OperationCanceledException(), true).Code);
    }

    private sealed class FakeVersion : IDependencyVersionService
    {
        public int Probes { get; private set; }

        public Task<DependencyValidationResult> ValidateAsync(DependencyDescriptor descriptor, string executablePath,
            CancellationToken cancellationToken = default)
        {
            Probes++;
            return Task.FromResult(new DependencyValidationResult(true, executablePath, DependencyVersion.Parse("1.2"),
                true, AuthenticodeStatus.Unknown, [], null, null));
        }
    }

    [TestMethod]
    public async Task WrongResumedBytesNeverReachVerifiedCacheOrExecution()
    {
        using TestDirectory root = new();
        var paths = new TestApplicationPathService(root.Root);
        await paths.InitializeAsync();
        var manifest = new TestManifestService(Pin("phase-eleven"));
        using var resolver = new DependencyResolver(manifest, new TestSettingsService(new Models.AppSettings()), paths);
        var version = new FakeVersion();
        var stub = new Stub((n, _) => n == 1 ? Response("ab") : Response("xxxx", 4, 2));
        using var download = Service(stub);
        var installer = new DependencyInstallerService(manifest, resolver, version, download,
            new SafeArchiveExtractor(), new HashVerificationService(), paths, new TestLoggingService());
        var result = await installer.RepairAsync("phase-eleven");
        Assert.AreEqual("HASH_MISMATCH", result.ErrorCode);
        Assert.AreEqual(0, version.Probes);
        Assert.IsEmpty(Directory.GetFiles(paths.CacheDirectory, "*", SearchOption.AllDirectories));
        Assert.IsEmpty(Directory.GetFileSystemEntries(paths.TempDirectory));
        Assert.IsEmpty(Directory.GetFileSystemEntries(paths.ToolsDirectory));
    }

    [TestMethod]
    public async Task RetryOnlyRechecksFailedOnlineItemsAndKeepsOtherToolsReady()
    {
        using TestDirectory root = new();
        var paths = new TestApplicationPathService(root.Root);
        await paths.InitializeAsync();
        var manifest = new TestManifestService(Pin("first-online"), Pin("second-online"), Pin("other"));
        using var resolver = new DependencyResolver(manifest, new TestSettingsService(new Models.AppSettings()), paths);
        var version = new FakeVersion();
        var stub = new Stub((n, _) => n == 2 ? new(HttpStatusCode.Forbidden) : Response("abcdef"));
        using var download = Service(stub);
        var installer = new DependencyInstallerService(manifest, resolver, version, download,
            new SafeArchiveExtractor(), new HashVerificationService(), paths, new TestLoggingService());
        var vm = new ViewModels.DependencyWindowViewModel(installer);
        await vm.RefreshAsync();
        await vm.InstallMissingAsync(false);
        Assert.AreEqual(DependencyStatusKind.Ready, vm.Items[0].Status);
        Assert.AreEqual("second-online", vm.FailedItems.Single().Id);
        Assert.IsTrue(vm.CanRetryFailed);
        await vm.RefreshAsync();
        StringAssert.Contains(vm.Items[1].Message, "HTTP_403");
        await vm.RetryFailedAsync();
        Assert.IsFalse(vm.CanRetryFailed);
        Assert.AreEqual(3, stub.Calls);
        Assert.AreEqual(DependencyStatusKind.Ready, vm.Items[0].Status);
        Assert.AreEqual(DependencyStatusKind.Ready, vm.Items[1].Status);
        Assert.AreEqual(DependencyStatusKind.Missing, vm.Items[2].Status);
        await vm.ImportOfflineAsync(vm.Items[2], root.Combine("missing"));
        Assert.IsFalse(vm.CanRetryFailed);
        await vm.RetryFailedAsync();
        Assert.AreEqual(3, stub.Calls);
    }

    [TestMethod]
    public void CompletedRowAndRetryProgressAreVisibleDuringLongBatches()
    {
        var item = new ViewModels.DependencyItemViewModel(Pin());
        item.ApplyProgress(new("yt-dlp", DependencyInstallStage.Downloading, 2, 6, 33, "Retry 3/5"));
        StringAssert.Contains(item.Message, "3/5");
        item.ApplyProgress(new("yt-dlp", DependencyInstallStage.Completed, 0, null, null, string.Empty));
        Assert.AreEqual(DependencyStatusKind.Ready, item.Status);
        Assert.AreEqual(100d, item.Progress);
        Assert.AreEqual(item.TargetVersion, item.CurrentVersion);
        Assert.IsFalse(item.IsBusy);
    }

    [TestMethod]
    public async Task AnotherFileAppearingDuringResumeIsNeverOverwrittenOrDeleted()
    {
        using TestDirectory root = new();
        string checkpoint = await InterruptAsync(root);
        var stub = new Stub((n, _) =>
        {
            if (n == 1)
            {
                using var other = new FileStream(checkpoint, FileMode.CreateNew);
                other.WriteByte(42);
            }

            return new(HttpStatusCode.ServiceUnavailable);
        });
        using var download = Service(stub);
        var result = await download.DownloadPackageAsync(Pin(), root.Combine("pkg.partial"), root.Root, null);
        Assert.AreEqual("HTTP_503", result.ErrorCode);
        CollectionAssert.AreEqual(new byte[] { 42 }, File.ReadAllBytes(checkpoint));
        Assert.IsFalse(File.Exists(result.DestinationPath));
    }

    [TestMethod]
    public async Task RedirectLoopStopsAtTheRedirectLimit()
    {
        using TestDirectory root = new();
        var stub = new Stub((_, _) => new(HttpStatusCode.Redirect) { Headers = { Location = Source } });
        using var download = Service(stub);
        var result = await download.DownloadAsync(Source, root.Combine("pkg.partial"), 6, null, "yt-dlp");
        Assert.AreEqual("REDIRECT_REJECTED", result.ErrorCode);
        Assert.AreEqual(6, stub.Calls);
        Assert.AreEqual(1, result.Attempts);
        Assert.IsEmpty(Directory.GetFiles(root.Root));
    }

    private sealed class CancelOnDelay(CancellationTokenSource source) : IProgress<DependencyInstallProgress>
    {
        public void Report(DependencyInstallProgress value) => source.Cancel();
    }

    [TestMethod]
    public async Task CancellationStopsBackoffBeforeSendingAnotherRequest()
    {
        using TestDirectory root = new();
        using var stop = new CancellationTokenSource();
        var stub = new Stub((_, _) => new(HttpStatusCode.ServiceUnavailable));
        using var download = Service(stub);
        var result = await download.DownloadAsync(Source, root.Combine("pkg.partial"), 6,
            new CancelOnDelay(stop), "yt-dlp", stop.Token).WaitAsync(TimeSpan.FromSeconds(2));
        Assert.IsTrue(result.Cancelled);
        Assert.AreEqual(1, stub.Calls);
        Assert.IsEmpty(Directory.GetFiles(root.Root));
    }

    private sealed class BrokenBody(Exception failure) : MemoryStream("abc"u8.ToArray())
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default) =>
            Position == Length ? ValueTask.FromException<int>(failure) : base.ReadAsync(buffer, token);
    }

    private static HttpResponseMessage BrokenResponse(Exception failure)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new BrokenBody(failure)) };
        response.Headers.ETag = EntityTagHeaderValue.Parse(Tag);
        response.Content.Headers.ContentLength = 6;
        return response;
    }

    [TestMethod]
    public async Task PlainResponseReadIOExceptionResumesWithValidatorWithoutLeakingDetails()
    {
        using TestDirectory root = new();
        await using var log = new TestLoggingService();
        var stub = new Stub((n, _) => n == 1
            ? BrokenResponse(new IOException("synthetic-frame-detail"))
            : Response("def", 3, 3));
        using var service = Service(stub, log);
        var result = await service.DownloadPackageAsync(Pin(), root.Combine("pkg.partial"), root.Root, null);
        Assert.IsTrue(result.Success, result.ErrorCode);
        Assert.AreEqual(2, stub.Calls);
        Assert.AreEqual(3L, stub.Headers[1].From);
        Assert.AreEqual(Tag, stub.Headers[1].IfRange);
        Assert.AreEqual("abcdef", await File.ReadAllTextAsync(result.DestinationPath));
        Assert.IsTrue(log.GetRecentEntries().Any(e => e.Message.Contains("RESPONSE_ENDED")));
        Assert.IsFalse(log.GetRecentEntries().Any(e => e.ToString().Contains("synthetic-frame-detail")));
    }

    [TestMethod]
    public async Task RepeatedBodyReadFailuresRetainOneVerifiedCheckpointWithinTheRetryBudget()
    {
        using TestDirectory root = new();
        var stub = new Stub((_, _) => BrokenResponse(new IOException("incomplete frame")));
        using var service = Service(stub);
        var interrupted = await service.DownloadPackageAsync(Pin(), root.Combine("pkg.partial"), root.Root, null);
        Assert.IsFalse(interrupted.Success);
        Assert.AreEqual("RESPONSE_ENDED", interrupted.ErrorCode);
        Assert.AreEqual(5, stub.Calls);
        Assert.IsFalse(File.Exists(interrupted.DestinationPath));
        string checkpoint = Directory.GetFiles(root.Root, "*.resume").Single();
        var second = new Stub((_, _) => Response("def", 3, 3));
        using var retry = Service(second);
        var result = await retry.DownloadPackageAsync(Pin(), root.Combine("next.partial"), root.Root, null);
        Assert.IsTrue(result.Success);
        Assert.AreEqual(3L, second.Headers.Single().From);
        Assert.AreEqual(Tag, second.Headers.Single().IfRange);
        Assert.AreEqual("abcdef", await File.ReadAllTextAsync(result.DestinationPath));
        Assert.IsFalse(File.Exists(checkpoint));
    }

    [TestMethod]
    public async Task CertificateFailureWhileReadingResponseCannotBeRetriedAsAnInterruptedBody()
    {
        using TestDirectory root = new();
        var stub = new Stub((_, _) => BrokenResponse(new IOException("TLS", new System.Security.Authentication.AuthenticationException())));
        using var service = Service(stub);
        var result = await service.DownloadPackageAsync(Pin(), root.Combine("pkg.partial"), root.Root, null);
        Assert.IsFalse(result.Success);
        Assert.AreEqual("TLS_AUTH", result.ErrorCode);
        Assert.AreEqual(1, stub.Calls);
        Assert.IsEmpty(Directory.GetFiles(root.Root));
    }

    [TestMethod]
    public async Task ExistingPackageDestinationIsAStorageErrorAndNeverRetriedOrRemoved()
    {
        using TestDirectory root = new();
        var stub = new Stub((_, _) => Response("abcdef"));
        using var service = Service(stub);
        string existing = root.Combine("owned-by-other.partial");
        await File.WriteAllTextAsync(existing, "keep");
        var result = await service.DownloadPackageAsync(Pin(), existing, root.Root, null);
        Assert.IsFalse(result.Success);
        Assert.AreEqual("PACKAGE_IO", result.ErrorCode);
        Assert.AreEqual(0, stub.Calls);
        Assert.AreEqual("keep", await File.ReadAllTextAsync(existing));
        Assert.IsFalse(DependencyTransferFailure.Classify(new IOException("storage"), true).Retryable);
    }

    private sealed class PrematureStream() : MemoryStream("abc"u8.ToArray())
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default) =>
            Position == Length
                ? ValueTask.FromException<int>(new HttpIOException(HttpRequestError.ResponseEnded, "synthetic-interruption"))
                : base.ReadAsync(buffer, token);
    }

    [TestMethod]
    public async Task PrematureBodyAfterTwoTimeoutsStillHasBudgetToResume()
    {
        using TestDirectory root = new();
        var log = new TestLoggingService();
        var stub = new Stub((n, _) =>
        {
            if (n < 3)
            {
                throw new TaskCanceledException("synthetic timeout", new TimeoutException());
            }

            if (n == 3)
            {
                var message = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new PrematureStream()) };
                message.Content.Headers.ContentLength = 6;
                return message;
            }

            return Response("def", 3, 3, null);
        });
        using var download = Service(stub, log);
        var result = await download.DownloadPackageAsync(Pin(), root.Combine("pkg.partial"), root.Root, null);
        Assert.IsTrue(result.Success);
        Assert.AreEqual(4, result.Attempts);
        Assert.AreEqual(3L, stub.Headers[3].From);
        Assert.AreEqual("abcdef", await File.ReadAllTextAsync(result.DestinationPath));
        Assert.AreEqual(2, log.GetRecentEntries().Count(e => e.Message.Contains("CONNECT_TIMEOUT")));
        Assert.IsTrue(log.GetRecentEntries().Any(e => e.Message.Contains("RESPONSE_ENDED")));
        Assert.IsFalse(log.GetRecentEntries().Any(e => e.ToString().Contains("synthetic-interruption")));
    }
}

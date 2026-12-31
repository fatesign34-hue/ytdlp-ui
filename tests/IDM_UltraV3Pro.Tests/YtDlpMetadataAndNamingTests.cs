using System.Net;
using System.Text;
using IDM_UltraV3Pro.Downloads;
using IDM_UltraV3Pro.Infrastructure;
using IDM_UltraV3Pro.Models;
using IDM_UltraV3Pro.Models.Dependencies;
using IDM_UltraV3Pro.Processes;
using IDM_UltraV3Pro.Services.Dependencies;
using IDM_UltraV3Pro.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IDM_UltraV3Pro.Tests;

[TestClass]
public sealed class YtDlpMetadataAndNamingTests
{
    [TestMethod]
    [DoNotParallelize]
    public async Task PostprocessingFailuresUseTheSelectedLanguageAndNeverClaimSuccess()
    {
        using TestDirectory directory = new();
        var engine = CreateEngine(directory, new StubProcessRunner((_, _) =>
            FailureResult("WARNING: cookies may be outdated\nERROR: Postprocessing: Conversion failed!")));
        using var task = CreateTask(directory.Root);
        task.CommitOutputStem("Sample");
        string previous = UiText.Current.Code;
        try
        {
            foreach (var language in UiText.Languages)
            {
                UiText.Current.Apply(language.Code);
                var result = await engine.DownloadAsync(task);
                Assert.AreEqual(DownloadEngineOutcome.Failed, result.Outcome);
                Assert.AreEqual(0, result.OutputFiles.Count);
                Assert.AreEqual("yt_dlp_failed", result.ErrorCode);
                Assert.AreEqual(UiText.Load(language.Code)["ConversionFailed"], result.ErrorMessage);
                Assert.AreEqual(result.ErrorMessage,
                    YouTubeFailure.Classify(FailureResult("ERROR: Postprocessing: Conversion failed!")).Message);
            }

            var other = CreateEngine(directory, new StubProcessRunner((_, _) =>
                FailureResult("WARNING: login required\nERROR: offline https://example.invalid/?id=private_marker")));
            var generic = await other.DownloadAsync(task);
            Assert.AreEqual("yt_dlp_failed", generic.ErrorCode);
            Assert.IsFalse(generic.ErrorMessage!.Contains("private_marker", StringComparison.Ordinal));
            StringAssert.Contains(generic.ErrorMessage, "offline");
        }
        finally
        {
            UiText.Current.Apply(previous);
        }
    }

    [TestMethod]
    public async Task SlowTransfersUseBoundedRetriesAndNeverSkipMissingFragments()
    {
        using TestDirectory directory = new();
        var requests = new List<string[]>();
        var engine = CreateEngine(directory, new StubProcessRunner((request, _) =>
        {
            requests.Add(request.Arguments.ToArray());
            return SuccessResult("");
        }));
        using var task = CreateTask(directory.Root);
        task.CommitOutputStem("Sample");
        await engine.DownloadAsync(task);
        await engine.DownloadAsync(task);
        Assert.AreEqual(2, requests.Count);
        foreach (string[] args in requests)
        {
            foreach (string flag in new[] { "--part", "--continue", "--abort-on-unavailable-fragments", "http:exp=1:8", "fragment:exp=1:8" })
            {
                CollectionAssert.Contains(args, flag);
            }

            Assert.AreEqual("4", args[Array.IndexOf(args, "--retries") + 1]);
            Assert.AreEqual("4", args[Array.IndexOf(args, "--fragment-retries") + 1]);
            Assert.AreEqual("30", args[Array.IndexOf(args, "--socket-timeout") + 1]);
            Assert.AreEqual(1, args.Count(arg => arg == "--buffer-size"));
            Assert.AreEqual("160K", args[Array.IndexOf(args, "--buffer-size") + 1]);
            CollectionAssert.DoesNotContain(args, "--no-resize-buffer");
        }
    }

    [TestMethod]
    public async Task YouTubePreviewDownloadAndResumeResolveTheCurrentLocalProxyPerInvocation()
    {
        using TestDirectory directory = new();
        var requests = new List<string[]>();
        var runner = new StubProcessRunner((request, _) =>
        {
            requests.Add(request.Arguments.ToArray());
            return SuccessResult("""{"title":"Sample"}""");
        });
        var proxy = new WebProxy("http://127.0.0.1:43210");
        var engine = CreateEngine(directory, runner, network: new(() => proxy, _ => null));
        using var task = CreateTask(directory.Root);
        task.Url = "https://www.youtube.com/watch?v=sample";
        await engine.GetMediaInfoAsync(task);
        task.CommitOutputStem("Sample");
        await engine.DownloadAsync(task);
        proxy.Address = new Uri("http://[::1]:43211");
        await engine.DownloadAsync(task);

        Assert.AreEqual(3, requests.Count);
        for (int i = 0; i < requests.Count; i++)
        {
            var args = requests[i];
            Assert.AreEqual(1, args.Count(a => a == "--proxy"));
            Assert.AreEqual(i == 2 ? "http://[::1]:43211" : "http://127.0.0.1:43210",
                args[Array.IndexOf(args, "--proxy") + 1]);
            Assert.AreEqual("--", args[^2]);
            Assert.AreEqual(task.Url, args[^1]);
            CollectionAssert.DoesNotContain(args, "--cookies");
            CollectionAssert.DoesNotContain(args, "--no-check-certificates");
        }
        CollectionAssert.Contains(requests[0], "--dump-single-json");
        CollectionAssert.Contains(requests[2], "--continue");
        CollectionAssert.DoesNotContain(requests[0], "--buffer-size");
        CollectionAssert.Contains(requests[1], "--buffer-size");
        CollectionAssert.Contains(requests[2], "--buffer-size");
        CollectionAssert.Contains(requests[2], "Sample.%(ext)s");
    }

    [TestMethod]
    public void YouTubeRoutingIsScopedToOfficialHostsAndRespectsProxyExceptions()
    {
        var proxy = new WebProxy("http://localhost:43210");
        string? variable = null;
        string? value = null;
        var policy = new YouTubeNetworkPolicy(() => proxy, name => name == variable ? value : null);
        foreach (string host in new[] { "youtu.be", "www.youtube.com", "youtube.com", "m.youtube.com",
                     "music.youtube.com", "www.youtube-nocookie.com" })
        {
            Assert.AreEqual("http://localhost:43210", policy.Resolve(new Uri($"https://{host}/sample")));
        }
        foreach (string url in new[] { "https://notyoutube.com/", "https://youtube.com.example.invalid/",
                     "https://example.invalid/?www.youtube.com", "https://www.youtube.com:8443/", "http://youtu.be/" })
        {
            Assert.IsNull(policy.Resolve(new Uri(url)));
        }
        var destination = new Uri("https://www.youtube.com/watch?v=sample");
        proxy.BypassList = [@"youtube\.com"];
        Assert.IsNull(policy.Resolve(destination));
        proxy.BypassList = [];
        foreach (var pair in new[] { ("NO_PROXY", "*"), ("NO_PROXY", "localhost, .YouTube.com:443"),
                     ("HTTPS_PROXY", "configured"), ("ALL_PROXY", "configured"), ("HTTP_PROXY", "configured") })
        {
            (variable, value) = pair;
            Assert.IsNull(policy.Resolve(destination));
        }
        (variable, value) = ("NO_PROXY", "localhost,example.invalid");
        Assert.AreEqual("http://localhost:43210", policy.Resolve(destination));
    }

    [TestMethod]
    public void YouTubeProxyNeverCopiesCredentialsOrUntrustedEndpoints()
    {
        foreach (string address in new[] { "http://user:example@127.0.0.1:443", "http://localhost:80/path",
                     "http://localhost:80/?token=sample", "http://localhost:80/#part", "http://example.invalid:80",
                     "http://localhost.example.invalid:80", "file:///tmp", "socks5://127.0.0.1:1234" })
        {
            var policy = new YouTubeNetworkPolicy(() => new WebProxy(address), _ => null);
            Assert.IsNull(policy.Resolve(new Uri("https://youtube.com/")), address);
        }
    }

    [TestMethod]
    public async Task YouTubeTransportFailuresAreNotCookieErrorsEvenWithCookieWarnings()
    {
        using TestDirectory directory = new();
        using var task = CreateTask(directory.Root);
        task.Url = "https://www.youtube.com/watch?v=sample";
        task.CommitOutputStem("clip");
        foreach (var (detail, code) in new[]
                 {
                     ("Unable to download API page: Connection to www.youtube.com timed out.", "network_timeout"),
                     ("[WinError 10054] Connection reset by peer", "network_reset"),
                     ("Unable to connect to proxy: ProxyError", "network_proxy"),
                     ("[Errno 11001] getaddrinfo failed", "network_dns"),
                     ("[SSL: CERTIFICATE_VERIFY_FAILED] certificate verify failed", "network_tls"),
                     ("HTTP Error 403: Forbidden", "http_403"),
                     ("HTTP Error 429: Too Many Requests", "http_429")
                 })
        {
            string stderr = $"WARNING: cookies may be outdated\nERROR: [youtube] sample: {detail} https://media.invalid/test?token=hidden-value";
            var engine = CreateEngine(directory, new StubProcessRunner((_, _) => FailureResult(stderr)));
            var failure = await engine.DownloadAsync(task);
            Assert.AreEqual(code, failure.ErrorCode, detail);
            Assert.IsFalse(failure.ErrorMessage!.Contains("hidden-value", StringComparison.Ordinal));
            var preview = await Assert.ThrowsAsync<InvalidOperationException>(() => engine.GetMediaInfoAsync(task));
            Assert.AreEqual(failure.ErrorMessage, preview.Message);
        }
    }

    [TestMethod]
    public async Task YouTubeDeniedPreflightDoesNotStartDownloadOrCommitTheHostBeforeManualRetry()
    {
        using TestDirectory directory = new();
        using var task = CreateTask(directory.Root);
        task.Url = "https://www.youtube.com/watch?v=sample";
        task.Title = "www.youtube.com";
        string output = directory.Combine("Sample.mp4");
        int starts = 0;
        int terminals = 0;
        var runner = new StubProcessRunner((request, send) =>
        {
            starts++;
            if (task.RetryCount == 0)
            {
                return FailureResult("ERROR: [youtube] sample: HTTP Error 403: Forbidden");
            }
            if (request.Arguments.Contains("--dump-single-json"))
            {
                return SuccessResult("""{"title":"Sample"}""");
            }

            File.WriteAllText(output, "offline");
            send?.Invoke(new ProcessOutputLine(DateTimeOffset.UtcNow, ProcessOutputSource.StandardOutput,
                YtDlpProgressParser.OutputFilePrefix + output));
            return SuccessResult("");
        });
        await using var queue = CreateQueue(directory.Root, CreateEngine(directory, runner));
        queue.TaskTerminal += (_, _) => Interlocked.Increment(ref terminals);
        await queue.EnqueueAsync(task);
        await TestWait.UntilAsync(() => task.IsFailed && queue.RunningCount == 0);
        Assert.AreEqual(1, starts);
        Assert.AreEqual(1, terminals);
        Assert.AreEqual("http_403", task.ErrorCode);
        Assert.IsNull(task.StartedAt);
        Assert.AreEqual("", task.StableOutputStem);
        Assert.IsTrue(task.CanRetry);

        await queue.RetryAsync(task);
        await TestWait.UntilAsync(() => task.IsCompleted && queue.RunningCount == 0);
        Assert.AreEqual(3, starts);
        Assert.AreEqual(2, terminals);
        Assert.AreEqual(1, task.RetryCount);
        Assert.AreEqual("Sample", task.StableOutputStem);
        Assert.AreEqual(output, task.OutputFilePath);
    }

    [TestMethod]
    public async Task YouTubeQuickDownloadDoesNotRepeatExplicitAccessOrTransportFailures()
    {
        using TestDirectory directory = new();
        foreach (var (reason, code) in new[]
                 {
                     ("HTTP Error 429: Too Many Requests", "http_429"),
                     ("Sign in to confirm your age", "age_restricted"),
                     ("Sign in to confirm you’re not a bot", "verification_required"),
                     ("Private video. Sign in", "access_restricted"),
                     ("Login required", "authentication_required"),
                     ("Connection to www.youtube.com timed out.", "network_timeout")
                 })
        {
            using var task = CreateTask(directory.Root);
            task.Url = "https://youtu.be/sample";
            int starts = 0;
            var runner = new StubProcessRunner((_, _) =>
            {
                starts++;
                return FailureResult("ERROR: [youtube] sample: " + reason);
            });
            await using var queue = CreateQueue(directory.Root, CreateEngine(directory, runner));
            await queue.EnqueueAsync(task);
            await TestWait.UntilAsync(() => task.IsFailed && queue.RunningCount == 0);
            Assert.AreEqual(1, starts, reason);
            Assert.AreEqual(code, task.ErrorCode);
            Assert.AreEqual(0, task.RetryCount);
        }
    }

    [TestMethod]
    public async Task YouTubeMediaRefusalIsDistinctFromMetadataRefusalAndNeverProducesAFile()
    {
        using TestDirectory directory = new();
        using var task = CreateTask(directory.Root);
        task.Url = "https://www.youtube.com/watch?v=sample";
        task.SelectedFormat = "396+140";
        task.CommitOutputStem("clip");
        int starts = 0;
        var runner = new StubProcessRunner((request, onOutput) =>
        {
            starts++;
            var args = request.Arguments.ToArray();
            Assert.AreEqual(task.SelectedFormat, args[Array.IndexOf(args, "--format") + 1]);
            const string refusal = "ERROR: unable to download video data: HTTP Error 403: Forbidden";
            onOutput?.Invoke(new ProcessOutputLine(DateTimeOffset.UtcNow, ProcessOutputSource.StandardError, refusal));
            return FailureResult("WARNING: older than 90 days\n" + refusal);
        });
        var result = await CreateEngine(directory, runner).DownloadAsync(task);
        Assert.AreEqual(1, starts);
        Assert.AreEqual(DownloadEngineOutcome.Failed, result.Outcome);
        Assert.AreEqual(0, result.OutputFiles.Count);
        Assert.AreEqual("http_403", result.ErrorCode);
        Assert.AreEqual(UiText.Get("YtMediaForbidden"), result.ErrorMessage);
        Assert.AreNotEqual(UiText.Get("YtForbidden"), result.ErrorMessage);
        foreach (var language in UiText.Languages)
        {
            var catalog = UiText.Load(language.Code);
            StringAssert.Contains(catalog["YtMediaForbidden"], "403");
            Assert.AreNotEqual(catalog["YtForbidden"], catalog["YtMediaForbidden"]);
        }
    }

    [TestMethod]
    public async Task YouTubeAccessRestrictionsAreDistinctFromConnectionAndFormatErrors()
    {
        using TestDirectory directory = new();
        using var task = CreateTask(directory.Root);
        task.Url = "https://youtu.be/sample";
        task.CommitOutputStem("clip");
        foreach (var (reason, code) in new[]
                 {
                     ("Private video. Sign in if you have been granted access", "access_restricted"),
                     ("Sign in to confirm your age. Use --cookies", "age_restricted"),
                     ("Sign in to confirm you’re not a bot. Use --cookies-from-browser", "verification_required"),
                     ("Login required. Use --cookies", "authentication_required"),
                     ("This video is not available in your country", "region_restricted"),
                     ("Requested format is not available", "format_unavailable"),
                     ("Video unavailable. This video has been removed", "video_unavailable"),
                     ("Video unavailable. Use --cookies for authentication", "video_unavailable"),
                     ("Could not copy Chrome cookie database", "cookie_error"),
                     ("Extractor error, video id: v10054xyz", "yt_dlp_failed")
                 })
        {
            var engine = CreateEngine(directory, new StubProcessRunner((_, _) =>
                FailureResult($"WARNING: network timed out, retrying\nERROR: [youtube] sample: {reason}")));
            Assert.AreEqual(code, (await engine.DownloadAsync(task)).ErrorCode, reason);
        }
    }

    [TestMethod]
    public async Task ProgressiveMp4WithoutCodecTagsIsSelectableWithoutAssumingASilentVideo()
    {
        using TestDirectory directory = new();
        const string json = """
            {"title":"Clip","formats":[
              {"format_id":"240p","ext":"mp4","height":240,"filesize":1125344},
              {"format_id":"858p","ext":"mp4","height":858,"vcodec":null,"acodec":null},
              {"format_id":"other","ext":"m4a","vcodec":"none","acodec":"aac"}]}
            """;
        await using var queue = CreateQueue(directory.Root, CreateEngine(directory, json));
        using var task = CreateTask(directory.Root);
        var model = new MediaSelectionViewModel(await queue.PreviewMediaAsync(task, default), task, queue);
        await model.CheckFolderAsync(task.SaveFolder, default);
        Assert.IsTrue(model.HasVideo);
        Assert.IsFalse(model.AudioOnly);
        Assert.AreEqual(2, model.Tracks.Count);
        Assert.AreEqual("858p", model.Selected!.Format.FormatId);
        Assert.AreEqual(UiText.Get("Unknown"), model.Selected.Audio);
        StringAssert.Contains(model.Guidance, UiText.Get("Unknown"));
        Assert.IsFalse(model.NeedsAudio);
        Assert.IsFalse(model.Recommendation.Contains("+other", StringComparison.Ordinal));
        model.Selected = model.Tracks.Last();
        model.Apply();
        Assert.AreEqual("240p", task.SelectedFormat);
        Assert.AreEqual(DownloadMode.Video, task.DownloadMode);
    }

    [TestMethod]
    public async Task AudioPresetAllowsUnverifiedProgressiveAudioButNotExplicitlySilentStreams()
    {
        using TestDirectory directory = new();
        const string json = """
            {"title":"Clip","formats":[
              {"format_id":"240p","ext":"mp4","height":240,"filesize":1125344},
              {"format_id":"360p","ext":"mp4","height":360,"filesize":2080112},
              {"format_id":"720p","ext":"mp4","height":720,"acodec":"none"}]}
            """;
        await using var queue = CreateQueue(directory.Root, CreateEngine(directory, json));
        using var task = CreateTask(directory.Root);
        task.DownloadMode = DownloadMode.AudioOnly;
        var model = new MediaSelectionViewModel(await queue.PreviewMediaAsync(task, default), task, queue);
        await model.CheckFolderAsync(task.SaveFolder, default);
        Assert.IsTrue(model.AudioOnly);
        Assert.IsTrue(model.CanConfirm);
        Assert.IsFalse(model.Selected!.Format.HasAudio, "Do not promise an audio codec the extractor did not report.");
        Assert.AreEqual(2, model.Tracks.Count);
        StringAssert.Contains(model.Guidance, UiText.Get("Unknown"));
        model.Selected = model.Tracks.Single(t => t.Format.FormatId == "240p");
        model.Apply();
        Assert.AreEqual("240p", task.SelectedFormat);
        Assert.AreEqual(DownloadMode.AudioOnly, task.DownloadMode);
    }

    [TestMethod]
    public async Task HeightAloneCannotEnableStoryboardsBlockedOrUnsafeFormats()
    {
        using TestDirectory directory = new();
        const string json = """
            {"title":"Clip","formats":[
              {"format_id":"sb","height":200,"ext":"mhtml"},
              {"format_id":"image","height":100,"ext":"jpg"},
              {"format_id":"silent","height":360,"ext":"mp4","vcodec":"none","acodec":"none"},
              {"format_id":"bad+id","height":360,"ext":"mp4"},
              {"format_id":"locked","height":360,"ext":"mp4","has_drm":true},
              {"format_id":"empty","height":0,"ext":"mp4"}]}
            """;
        await using var queue = CreateQueue(directory.Root, CreateEngine(directory, json));
        using var task = CreateTask(directory.Root);
        var model = new MediaSelectionViewModel(await queue.PreviewMediaAsync(task, default), task, queue);
        await model.CheckFolderAsync(task.SaveFolder, default);
        Assert.IsFalse(model.CanConfirm);
        Assert.AreEqual(0, model.Tracks.Count);
        Assert.IsFalse(model.AudioOnly, "Missing metadata must not switch a video request to MP3.");
    }

    [TestMethod]
    public async Task WarningOnStandardErrorIsNotReportedAsAnErrorInTheTaskLog()
    {
        using TestDirectory directory = new();
        using var task = CreateTask(directory.Root);
        task.CommitOutputStem("clip");
        var engine = CreateEngine(directory, new StubProcessRunner((_, output) =>
        {
            foreach (string text in new[] { "WARNING: version notice", "    More details", "ERROR: stopped" })
            {
                output?.Invoke(new ProcessOutputLine(DateTimeOffset.UtcNow, ProcessOutputSource.StandardError, text));
            }

            return FailureResult("ERROR: stopped");
        }));
        var result = await engine.DownloadAsync(task);
        Assert.IsFalse(result.IsSuccess);
        StringAssert.Contains(task.Log, "WARNING: version notice");
        StringAssert.Contains(task.Log, "[ERROR] ERROR: stopped");
        Assert.AreEqual(1, task.Log.Split("[ERROR]").Length - 1);
    }

    [TestMethod]
    public async Task PreviewShowsFriendlyNamesWithoutChangingStreamIds()
    {
        using TestDirectory directory = new();
        const string json = """
            {"title":"Sample","formats":[{"format_id":"22","vcodec":"avc1.640028","acodec":"mp4a.40.2","height":720}]}
            """;
        await using var queue = CreateQueue(directory.Root, CreateEngine(directory, json));
        using var task = CreateTask(directory.Root);
        var model = new MediaSelectionViewModel(await queue.PreviewMediaAsync(task, default), task, queue);
        await model.CheckFolderAsync(task.SaveFolder, default);
        Assert.AreEqual("H.264", model.Selected!.Video);
        Assert.AreEqual("AAC", model.Selected.Audio);
        Assert.AreEqual("avc1.640028", model.Selected.Format.VideoCodec);
        model.Apply();
        Assert.AreEqual("22", task.SelectedFormat);
    }

    [TestMethod]
    public async Task WebmRecommendationPrefersACompatiblePairOverHigherUnsupportedStreams()
    {
        using TestDirectory directory = new();
        const string json = """
            {"title":"Clip","formats":[
              {"format_id":"a","height":2160,"vcodec":"avc1","acodec":"none"},
              {"format_id":"v","height":1080,"vcodec":"vp09.00","acodec":"none"},
              {"format_id":"aa","acodec":"mp4a.40.2","ext":"m4a","tbr":320},
              {"format_id":"op","acodec":"opus","ext":"webm","tbr":128}]}
            """;
        await using var queue = CreateQueue(directory.Root, CreateEngine(directory, json));
        using var task = CreateTask(directory.Root);
        task.PreferredContainer = "webm";
        var model = new MediaSelectionViewModel(await queue.PreviewMediaAsync(task, default), task, queue);
        await model.CheckFolderAsync(task.SaveFolder, default);
        model.Apply();
        Assert.AreEqual("v+op", task.SelectedFormat);
    }

    [TestMethod]
    public async Task SinglePreviewOverridesGlobalSubtitleAndCoverOptionsWithoutChangingPreferences()
    {
        using TestDirectory directory = new();
        var requests = new List<string[]>();
        var runner = new StubProcessRunner((request, _) =>
        {
            requests.Add(request.Arguments.ToArray());
            return request.Arguments.Contains("--dump-single-json")
                ? SuccessResult("""
                    {"title":"Sample","formats":[{"format_id":"18","vcodec":"avc1","acodec":"aac"}],
                     "subtitles":{"fr":[{}]},"automatic_captions":{"en":[{}]}}
                    """)
                : FailureResult("arguments only");
        });
        var defaults = new AppSettings { DownloadPath = directory.Root, DownloadSubtitle = true, DownloadThumbnail = true };
        var engine = new YtDlpDownloadEngine(new StubDependencyResolver(directory.Root),
            new TestSettingsService(defaults), new TestApplicationPathService(directory.Root),
            runner, new EmptyCookieArgumentProvider(), new TestLoggingService());
        await using var queue = CreateQueue(directory.Root, engine);
        using DownloadTask task = CreateTask(directory.Root);
        task.DownloadSubtitles = task.DownloadThumbnail = true;
        task.SubtitleLanguages = "zh,en";
        MediaInfo info = await queue.PreviewMediaAsync(task, default);
        var model = new MediaSelectionViewModel(info, task, queue);
        await model.CheckFolderAsync(directory.Root, default);
        Assert.IsFalse(model.SaveSubtitle, "Do not silently select unrelated or automatic captions.");
        model.SaveThumbnail = false;
        model.Apply();
        task.CommitOutputStem("Sample");
        await engine.DownloadAsync(task);
        CollectionAssert.DoesNotContain(requests[1], "--write-subs");
        CollectionAssert.DoesNotContain(requests[1], "--write-auto-subs");
        CollectionAssert.DoesNotContain(requests[1], "--write-thumbnail");
        model.SaveSubtitle = model.SaveThumbnail = true;
        model.SelectedSubtitle = info.Subtitles.Single(s => s.Automatic);
        model.Apply();
        await engine.DownloadAsync(task);
        CollectionAssert.Contains(requests[2], "--write-auto-subs");
        CollectionAssert.DoesNotContain(requests[2], "--write-subs");
        CollectionAssert.Contains(requests[2], "--write-thumbnail");
        Assert.AreEqual("en", requests[2][Array.IndexOf(requests[2], "--sub-langs") + 1]);
        Assert.IsTrue(defaults.DownloadSubtitle && defaults.DownloadThumbnail);
        foreach (var args in requests)
        {
            CollectionAssert.Contains(args, "--no-playlist");
            Assert.AreEqual("1", args[Array.IndexOf(args, "--playlist-items") + 1]);
        }
    }

    [TestMethod]
    public async Task NoEligibleStreamsCannotBeConfirmed()
    {
        using TestDirectory directory = new();
        await using var queue = CreateQueue(directory.Root, CreateEngine(directory, """{"title":"Sample","formats":[]}"""));
        using DownloadTask task = CreateTask(directory.Root);
        var model = new MediaSelectionViewModel(await queue.PreviewMediaAsync(task, default), task, queue);
        await model.CheckFolderAsync(directory.Root, default);
        Assert.IsFalse(model.CanConfirm);
        Assert.Throws<InvalidOperationException>(model.Apply);
        Assert.AreEqual(0, queue.Tasks.Count);
        Assert.AreEqual("", task.StableOutputStem);
    }

    [TestMethod]
    public async Task PreviewUsesAvailableStreamsOnlyAndPairsSeparateAudio()
    {
        using TestDirectory directory = new();
        const string json = """
            {"title":"Song?", "channel":"Author","duration":150,
             "formats":[null,
               {"format_id":"137","vcodec":"avc1","acodec":"none","height":1080,"fps":60,"dynamic_range":"SDR","filesize":1048576},
               {"format_id":"140","vcodec":"none","acodec":"aac","ext":"m4a","filesize_approx":1048576},
               {"format_id":"18","height":360,"acodec":"aac","vcodec":"avc1","filesize":null},
               {"format_id":"f/best","height":4320,"vcodec":"bad"},
               {"format_id":"--output","vcodec":"bad"},
               {"format_id":"protected","vcodec":"avc","has_drm":true},
               {"format_id":"storyboards","acodec":"none","vcodec":"none"}],
             "subtitles":{"en":[{}],"live_chat":[{}],"empty":[]},
             "automatic_captions":{"zh-Hans":[{}],"bad.*":[{}]}}
            """;
        await using var queue = CreateQueue(directory.Root, CreateEngine(directory, json));
        using DownloadTask task = CreateTask(directory.Root);
        MediaInfo info = await queue.PreviewMediaAsync(task, default);
        var model = new MediaSelectionViewModel(info, task, queue);
        await model.CheckFolderAsync(task.SaveFolder, default);
        Assert.AreEqual(2, model.Tracks.Count);
        Assert.AreEqual("1080p", model.Selected!.Resolution);
        Assert.AreEqual("60", model.Selected.Fps);
        Assert.AreEqual("SDR", model.Selected.Format.DynamicRange);
        Assert.AreEqual("约 2 MB", model.TransferSize);
        Assert.AreEqual("Song_.mp4", model.FileName);
        Assert.AreEqual(2, info.Subtitles.Count);
        model.SelectedSubtitle = info.Subtitles.Last();
        model.SaveSubtitle = true;
        model.Apply();
        Assert.AreEqual("137+140", task.SelectedFormat);
        Assert.IsTrue(task.AutomaticSubtitles);
        Assert.AreEqual("zh-Hans", task.SubtitleLanguages);
        Assert.AreEqual("", task.StableOutputStem);
        model.Selected = model.Tracks.Last();
        Assert.IsFalse(model.NeedsAudio);
        Assert.AreEqual("未知", model.TransferSize);
        model.Apply();
        Assert.AreEqual("18", task.SelectedFormat);
        model.AudioOnly = true;
        model.Container = "flac";
        model.Apply();
        Assert.AreEqual("140", task.SelectedFormat);
        Assert.AreEqual("Song_.flac", model.FileName);
        Assert.AreEqual(DownloadMode.AudioOnly, task.DownloadMode);
    }

    [TestMethod]
    public async Task ExplicitAudioSelectionStillExtractsTheRequestedFormat()
    {
        string[] arguments = await CaptureArgumentsAsync(DownloadMode.AudioOnly, "140");
        Assert.AreEqual(1, arguments.Count(arg => arg == "--format"));
        Assert.AreEqual("140", arguments[Array.IndexOf(arguments, "--format") + 1]);
        CollectionAssert.Contains(arguments, "--extract-audio");
        Assert.AreEqual("flac", arguments[Array.IndexOf(arguments, "--audio-format") + 1]);
        CollectionAssert.DoesNotContain(arguments, "--merge-output-format");
    }

    [TestMethod]
    public async Task ExplicitVideoAndAudioSelectionKeepsMergeAndResumeArguments()
    {
        string[] arguments = await CaptureArgumentsAsync(DownloadMode.Video, "137+140");
        Assert.AreEqual(1, arguments.Count(arg => arg == "--format"));
        Assert.AreEqual("137+140", arguments[Array.IndexOf(arguments, "--format") + 1]);
        CollectionAssert.Contains(arguments, "--merge-output-format");
        Assert.AreEqual("mkv", arguments[Array.IndexOf(arguments, "--merge-output-format") + 1]);
        CollectionAssert.Contains(arguments, "--part");
        CollectionAssert.Contains(arguments, "--continue");
        CollectionAssert.Contains(arguments, "preview.%(ext)s");
        CollectionAssert.Contains(arguments, "after_move:" + YtDlpProgressParser.OutputFilePrefix + "%(filepath)s");
    }

    [TestMethod]
    public async Task VideoPresetsKeepResolutionLimitsAndContainerEvenWhenGlobalRemuxIsOff()
    {
        foreach (var (preset, height, container) in new[]
                 {
                     (MediaPreset.BestQuality, "best", "mkv"),
                     (MediaPreset.Mp4FullHd, "1080", "mp4"),
                     (MediaPreset.SaveSpace, "720", "mp4")
                 })
        {
            var args = await CaptureArgumentsAsync(DownloadMode.Video, "", preset, height, container);
            var selector = args[Array.IndexOf(args, "--format") + 1];
            Assert.AreEqual(height == "best" ? "bv*+ba/b" : $"bv*[height<={height}]+ba/b[height<={height}]", selector);
            Assert.AreEqual(container, args[Array.IndexOf(args, "--remux-video") + 1]);
            Assert.AreEqual(container, args[Array.IndexOf(args, "--merge-output-format") + 1]);
            Assert.AreEqual(preset == MediaPreset.SaveSpace, args.Contains("res,+size,+br"));
            Assert.AreEqual(1, args.Count(a => a == "--format"));
        }
    }

    [TestMethod]
    public async Task CompatibilityPrefersH264AndAacButManualSelectionsRemainAuthoritative()
    {
        var compatible = await CaptureArgumentsAsync(DownloadMode.BestCompatible, "", MediaPreset.Compatibility);
        CollectionAssert.Contains(compatible, "vcodec:h264,acodec:aac,ext:mp4:m4a");
        Assert.AreEqual("mp4", compatible[Array.IndexOf(compatible, "--remux-video") + 1]);
        var manual = await CaptureArgumentsAsync(DownloadMode.Video, "18", MediaPreset.SaveSpace, "720", "mp4");
        Assert.AreEqual("18", manual[Array.IndexOf(manual, "--format") + 1]);
        CollectionAssert.DoesNotContain(manual, "--format-sort");
    }

    [TestMethod]
    public async Task AudioPresetsDoNotAddVideoPostProcessing()
    {
        foreach (var (preset, format) in new[] { (MediaPreset.OriginalAudio, "best"), (MediaPreset.Mp3Audio, "mp3") })
        {
            var args = await CaptureArgumentsAsync(DownloadMode.AudioOnly, "", preset, audio: format);
            Assert.AreEqual("bestaudio/best", args[Array.IndexOf(args, "--format") + 1]);
            Assert.AreEqual(format, args[Array.IndexOf(args, "--audio-format") + 1]);
            CollectionAssert.Contains(args, "--extract-audio");
            CollectionAssert.DoesNotContain(args, "--remux-video");
        }
    }

    private static async Task<string[]> CaptureArgumentsAsync(DownloadMode mode, string selection,
        MediaPreset preset = MediaPreset.Custom, string resolution = "best", string container = "mkv", string audio = "flac")
    {
        using TestDirectory directory = new();
        ProcessRequest? request = null;
        YtDlpDownloadEngine engine = CreateEngine(directory, new StubProcessRunner((input, _) =>
        {
            request = input;
            return FailureResult("argument capture only");
        }), forceMp4: false);
        using DownloadTask task = CreateTask(directory.Root);
        task.CommitOutputStem("preview");
        task.DownloadMode = mode;
        task.SelectedFormat = selection;
        task.Preset = preset;
        task.PreferredResolution = resolution;
        task.PreferredContainer = container;
        task.PreferredAudioFormat = audio;
        await engine.DownloadAsync(task);
        Assert.IsNotNull(request);
        return request.Arguments.ToArray();
    }

    [TestMethod]
    public async Task EditedStemKeepsTitleEscapesTemplateAndRechecksConflictsAtCommit()
    {
        using TestDirectory directory = new();
        const string json = """
            {"title":"Interview","formats":[{"format_id":"22","vcodec":"avc1","acodec":"aac","height":720}]}
            """;
        string? template = null;
        string expectedPath = directory.Combine("50%_ (2).webm");
        var runner = new StubProcessRunner((request, onOutput) =>
        {
            if (request.Arguments.Contains("--dump-single-json"))
            {
                return SuccessResult(json);
            }

            template = request.Arguments[request.Arguments.ToList().IndexOf("--output") + 1];
            File.WriteAllText(expectedPath, "offline");
            onOutput?.Invoke(new ProcessOutputLine(DateTimeOffset.UtcNow, ProcessOutputSource.StandardOutput,
                YtDlpProgressParser.OutputFilePrefix + expectedPath));
            return SuccessResult("");
        });
        await using var queue = CreateQueue(directory.Root, CreateEngine(directory, runner));
        using var task = CreateTask(directory.Root);
        var model = new MediaSelectionViewModel(await queue.PreviewMediaAsync(task, default), task, queue);
        await model.CheckNameAsync(directory.Root, "50%?.mp4", default);
        Assert.AreEqual("50%_.mp4", model.FileName);
        Assert.IsNull(task.RequestedOutputStem);
        model.Apply();
        Assert.AreEqual("", task.StableOutputStem);
        string partial = directory.Combine("50%_.f22.mp4.part");
        await File.WriteAllTextAsync(partial, "keep");
        await queue.EnqueueAsync(task);
        await TestWait.UntilAsync(() => task.IsCompleted);
        Assert.AreEqual("Interview", task.Title);
        Assert.AreEqual("50%_ (2)", task.StableOutputStem);
        Assert.AreEqual("50%%_ (2).%(ext)s", template);
        Assert.AreEqual(expectedPath, task.OutputFilePath);
        Assert.AreEqual("keep", await File.ReadAllTextAsync(partial));
        var paths = new TestApplicationPathService(directory.Root);
        await paths.InitializeAsync();
        var history = new Services.History.HistoryService(paths, new Persistence.AtomicJsonStore(), new TestLoggingService());
        await history.RecordAsync(task, null);
        var item = history.GetSnapshot().Single();
        Assert.AreEqual("Interview", item.Title);
        Assert.AreEqual(expectedPath, item.FilePath);
    }

    [TestMethod]
    public async Task UnsafeOrStaleEditsNeverConfirmThePreviousFilename()
    {
        using TestDirectory directory = new();
        const string json = """
            {"title":"Source","formats":[{"format_id":"22","vcodec":"avc1","acodec":"aac"}]}
            """;
        await using var queue = CreateQueue(directory.Root, CreateEngine(directory, json));
        using var task = CreateTask(directory.Root);
        var model = new MediaSelectionViewModel(await queue.PreviewMediaAsync(task, default), task, queue);
        await model.CheckFolderAsync(directory.Root, default);
        foreach (string invalid in new[] { " ", "..", "../clip", @"C:\test\movie", " /name" })
        {
            await model.CheckNameAsync(directory.Root, invalid, default);
            Assert.IsFalse(model.CanConfirm);
            Assert.Throws<InvalidOperationException>(model.Apply);
        }

        Task obsolete = model.CheckNameAsync(directory.Root, "old", default, debounce: true);
        Assert.IsFalse(model.CanConfirm);
        await model.CheckNameAsync(directory.Root, "CON.episode", default);
        await obsolete;
        Assert.AreEqual("_CON.episode.mp4", model.FileName);
        await model.CheckNameAsync(directory.Root, new string('n', 95) + "🎧", default);
        Assert.AreEqual(new string('n', 95) + ".mp4", model.FileName);
        await model.CheckNameAsync(directory.Root, model.OriginalStem, default);
        model.Apply();
        Assert.IsNull(task.RequestedOutputStem);
        Assert.AreEqual("Source.mp4", model.FileName);
    }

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

    private static YtDlpDownloadEngine CreateEngine(TestDirectory directory, IProcessRunner processRunner,
        bool forceMp4 = true, YouTubeNetworkPolicy? network = null)
    {
        AppSettings settings = new()
        {
            DownloadPath = directory.Root,
            ForceMp4 = forceMp4,
            EnableCookie = false
        };

        return new YtDlpDownloadEngine(
            new StubDependencyResolver(directory.Root),
            new TestSettingsService(settings),
            new TestApplicationPathService(directory.Root),
            processRunner,
            new EmptyCookieArgumentProvider(),
            new TestLoggingService())
        {
            NetworkPolicy = network ?? new YouTubeNetworkPolicy(() => new WebProxy(), _ => null)
        };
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

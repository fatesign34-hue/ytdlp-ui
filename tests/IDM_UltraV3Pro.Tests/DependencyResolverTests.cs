using IDM_UltraV3Pro.Infrastructure;
using IDM_UltraV3Pro.Models;
using IDM_UltraV3Pro.Models.Dependencies;
using IDM_UltraV3Pro.Processes;
using IDM_UltraV3Pro.Services.Dependencies;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IDM_UltraV3Pro.Tests;

[TestClass]
public sealed class DependencyResolverTests
{
    [TestMethod]
    [DoNotParallelize]
    public void ToolStatusUsesLocalizedGuidanceWithoutChangingVersionChecks()
    {
        var item = new ViewModels.DependencyItemViewModel(CreateDescriptor());
        var current = DependencyVersion.Parse("0.8");
        var validation = new DependencyValidationResult(false, null, current, true, AuthenticodeStatus.NotSigned,
            [], "VERSION_TOO_OLD", "English diagnostic");
        var status = new DependencyStatus(item.Descriptor, DependencyStatusKind.Outdated, null, current,
            DependencyVersion.Parse("2.0"), DependencyResolutionSource.PathEnvironment, validation, validation.ErrorMessage);
        string previous = UiText.Current.Code;
        try
        {
            foreach (var language in UiText.Languages)
            {
                UiText.Current.Apply(language.Code);
                item.ApplyStatus(status);
                Assert.AreEqual(DependencyStatusKind.Outdated, item.Status);
                Assert.AreEqual("0.8", item.CurrentVersion);
                Assert.AreEqual(UiText.Format("ToolMinimumVersion", "0.8", "1.2.3"), item.Message, language.Code);
                StringAssert.Contains(item.Message, "0.8");
                StringAssert.Contains(item.Message, "1.2.3");
                item.ApplyStatus(status with { Status = DependencyStatusKind.Missing, CurrentVersion = null, Validation = null });
                Assert.AreEqual(UiText.Format("ToolFileMissing", "yt-dlp"), item.Message);
                item.ApplyStatus(status with { Status = DependencyStatusKind.Invalid, Validation = null, Message = "ERR_42" });
                Assert.AreEqual("ERR_42", item.Message);
            }
        }
        finally
        {
            UiText.Current.Apply(previous);
        }
    }

    [TestMethod]
    public async Task ResolverUsesConfiguredThenManagedThenPortablePriorityAsync()
    {
        using TestDirectory directory = new();
        TestApplicationPathService paths = new(directory.Root);
        await paths.InitializeAsync();
        string configured = directory.Combine("configured", "yt-dlp.exe");
        string managed = Path.Combine(paths.ToolsDirectory, "yt-dlp", "current", "yt-dlp.exe");
        string portable = Path.Combine(paths.ApplicationDirectory, "tools", "yt-dlp", "current", "yt-dlp.exe");
        CreateFile(configured);
        CreateFile(managed);
        CreateFile(portable);

        TestSettingsService settings = new(new AppSettings
        {
            DownloadPath = paths.DefaultDownloadDirectory,
            YtDlpPath = configured
        });
        DependencyResolver resolver = new(
            new TestManifestService(CreateDescriptor()),
            settings,
            paths);

        DependencyResolutionResult first = await resolver.ResolveAsync("yt-dlp");
        Assert.AreEqual(DependencyResolutionSource.UserConfigured, first.Source);
        Assert.AreEqual(Path.GetFullPath(configured), first.ExecutablePath);

        AppSettings managedSettings = settings.Current;
        managedSettings.YtDlpPath = string.Empty;
        await settings.SaveAsync(managedSettings);
        DependencyResolutionResult second = await resolver.ResolveAsync("yt-dlp");
        Assert.AreEqual(DependencyResolutionSource.ManagedTools, second.Source);
        Assert.AreEqual(Path.GetFullPath(managed), second.ExecutablePath);

        File.Delete(managed);
        resolver.Invalidate();
        DependencyResolutionResult third = await resolver.ResolveAsync("yt-dlp");
        Assert.AreEqual(DependencyResolutionSource.PortableTools, third.Source);
        Assert.AreEqual(Path.GetFullPath(portable), third.ExecutablePath);
        resolver.Dispose();
    }

    [TestMethod]
    public async Task MissingDependencyProducesAnExplicitNotFoundStatusAsync()
    {
        using TestDirectory directory = new();
        TestApplicationPathService paths = new(directory.Root);
        await paths.InitializeAsync();
        TestSettingsService settings = new(new AppSettings { DownloadPath = paths.DefaultDownloadDirectory });
        using DependencyResolver resolver = new(
            new TestManifestService(CreateDescriptor("definitely-not-present-idm-test.exe")),
            settings,
            paths);

        DependencyResolutionResult result = await resolver.ResolveAsync("yt-dlp");

        Assert.IsFalse(result.Found);
        Assert.AreEqual(DependencyResolutionSource.None, result.Source);
        Assert.IsNotNull(result.Message);
    }

    [TestMethod]
    public async Task StatusUsesVerifiedManagedToolWhenConfiguredOverrideIsInvalidAsync()
    {
        using TestDirectory directory = new();
        TestApplicationPathService paths = new(directory.Root);
        await paths.InitializeAsync();

        string invalidConfigured = directory.Combine("configured", "yt-dlp.exe");
        CreateFile(invalidConfigured);
        string managedDirectory = Path.Combine(paths.ToolsDirectory, "yt-dlp", "current");
        Directory.CreateDirectory(managedDirectory);
        string fakeToolDirectory = Path.Combine(AppContext.BaseDirectory, "FakeTool");
        foreach (string sourceFile in Directory.EnumerateFiles(fakeToolDirectory))
        {
            string destinationName = Path.GetFileName(sourceFile);
            if (string.Equals(destinationName, "IDM_UltraV3Pro.FakeTool.exe", StringComparison.OrdinalIgnoreCase))
            {
                destinationName = "yt-dlp.exe";
            }

            File.Copy(sourceFile, Path.Combine(managedDirectory, destinationName));
        }

        DependencyDescriptor descriptor = CreateDescriptor();
        TestManifestService manifest = new(descriptor);
        TestSettingsService settings = new(new AppSettings
        {
            DownloadPath = paths.DefaultDownloadDirectory,
            YtDlpPath = invalidConfigured
        });
        using DependencyResolver resolver = new(manifest, settings, paths);
        DependencyInstallerService installer = new(
            manifest,
            resolver,
            new DependencyVersionService(new ProcessRunner(), new AuthenticodeVerificationService()),
            null!,
            null!,
            null!,
            paths,
            new TestLoggingService());

        DependencyStatus status = await installer.GetStatusAsync("yt-dlp");

        Assert.AreEqual(DependencyStatusKind.Ready, status.Status, status.Message);
        Assert.AreEqual(DependencyResolutionSource.ManagedTools, status.ResolutionSource);
        Assert.AreEqual(Path.Combine(managedDirectory, "yt-dlp.exe"), status.ExecutablePath);
        Assert.AreEqual("1.2.3", status.CurrentVersion?.ToString());

        DependencyResolutionResult active = await resolver.ResolveAsync("yt-dlp");
        Assert.AreEqual(status.ExecutablePath, active.ExecutablePath);
        Assert.AreEqual(status.ResolutionSource, active.Source);
        Assert.AreEqual(invalidConfigured, settings.Current.YtDlpPath);

        AppSettings changed = settings.Current;
        changed.YtDlpPath = Path.Combine(fakeToolDirectory, "IDM_UltraV3Pro.FakeTool.exe");
        await settings.SaveAsync(changed);
        DependencyStatus restored = await installer.GetStatusAsync("yt-dlp");
        Assert.AreEqual(DependencyResolutionSource.UserConfigured, restored.ResolutionSource);
        Assert.AreEqual(changed.YtDlpPath, (await resolver.ResolveAsync("yt-dlp")).ExecutablePath);
    }

    [TestMethod]
    public async Task TruncatedHelperIsRejectedBeforeLaunchAndCanBeRevalidatedAfterRepair()
    {
        using TestDirectory directory = new();
        var tool = Path.Combine(AppContext.BaseDirectory, "FakeTool");
        var path = Path.Combine(tool, "IDM_UltraV3Pro.FakeTool.exe");
        var broken = directory.Combine("bad.exe");
        await File.WriteAllBytesAsync(broken, [0x4d, 0x5a]);
        var validator = new DependencyVersionService(new ProcessRunner(), new AuthenticodeVerificationService());
        var descriptor = CreateDescriptor();
        var invalid = await validator.ValidateAsync(descriptor, broken);
        Assert.IsFalse(invalid.IsValid);
        Assert.AreEqual("ARCHITECTURE_READ_FAILED", invalid.ErrorCode);
        var valid = await validator.ValidateAsync(descriptor, path);
        Assert.IsTrue(valid.IsValid, valid.ErrorMessage);
    }

    [TestMethod]
    public async Task FlatFfmpegPairUsesItsOwnCompanionAndNeverAnUnrelatedBinDirectoryAsync()
    {
        using TestDirectory directory = new();
        string tools = directory.Combine("portable tools");
        Directory.CreateDirectory(tools);
        foreach (string source in Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "FakeTool")))
        {
            File.Copy(source, Path.Combine(tools, Path.GetFileName(source)));
        }

        string primary = Path.Combine(tools, "ffmpeg.exe");
        string companion = Path.Combine(tools, "ffprobe.exe");
        File.Copy(Path.Combine(tools, "IDM_UltraV3Pro.FakeTool.exe"), primary);
        File.Copy(primary, companion);
        var descriptor = CreateDescriptor("bin/ffmpeg.exe", new DependencyExecutableDescriptor
        {
            Id = "ffprobe",
            RelativePath = "bin/ffprobe.exe",
            VersionPattern = @"(?m)^fake-tool (?<version>\d+(?:\.\d+)*)$"
        });
        var validator = new DependencyVersionService(new ProcessRunner(), new AuthenticodeVerificationService());
        var valid = await validator.ValidateAsync(descriptor, primary);
        Assert.IsTrue(valid.IsValid, valid.ErrorMessage);

        string unrelated = directory.Combine("bin");
        Directory.CreateDirectory(unrelated);
        File.Move(companion, Path.Combine(unrelated, "ffprobe.exe"));
        var missing = await validator.ValidateAsync(descriptor, primary);
        Assert.IsFalse(missing.IsValid);
        Assert.AreEqual("DEPENDENCY_INCOMPLETE", missing.ErrorCode);
        Assert.AreEqual("ffprobe", missing.MissingExecutables.Single());

        await File.WriteAllBytesAsync(companion, [0x4d, 0x5a]);
        var damaged = await validator.ValidateAsync(descriptor, primary);
        Assert.IsFalse(damaged.IsValid);
        Assert.AreEqual("ARCHITECTURE_READ_FAILED", damaged.ErrorCode);
    }

    private static DependencyDescriptor CreateDescriptor(string executable = "yt-dlp.exe", params DependencyExecutableDescriptor[] companions) => new()
    {
        Id = "yt-dlp",
        DisplayName = "yt-dlp",
        Version = "1.2.3",
        MinimumVersion = "1.2.3",
        Architecture = "x64",
        DownloadUri = new Uri("https://github.com/yt-dlp/yt-dlp/releases/download/2026.06.09/yt-dlp.exe"),
        FileName = executable,
        ArchiveType = DependencyArchiveType.None,
        ExecutableRelativePath = executable,
        AdditionalExecutables = companions,
        VersionArguments = new[] { "--version" },
        VersionPattern = @"(?m)^fake-tool (?<version>\d+(?:\.\d+)*)$",
        Sha256 = new string('0', 64),
        LicenseName = "Unlicense",
        LicenseUri = new Uri("https://github.com/yt-dlp/yt-dlp/blob/master/LICENSE"),
        SourceUri = new Uri("https://github.com/yt-dlp/yt-dlp"),
        Required = true,
        UpdateChannel = "stable"
    };

    private static void CreateFile(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "fake");
    }
}

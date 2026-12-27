using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using IDM_UltraV3Pro.Downloads;
using IDM_UltraV3Pro.Services.Dependencies;
using IDM_UltraV3Pro.Services.Paths;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IDM_UltraV3Pro.Tests;

[TestClass]
public sealed class ReleaseVersionConsistencyTests
{
    private const string ExpectedProductVersion = "3.1.0";
    private const string ExpectedAssemblyVersion = "3.1.0.0";

    [TestMethod]
    public void CandidateLabelAndInstallerLanguageArePackagedIndependentlyOfDeveloperMachine()
    {
        string root = FindProjectRoot();
        Assert.AreEqual(ExpectedProductVersion, Infrastructure.ApplicationVersion.Display);
        string script = File.ReadAllText(Path.Combine(root, "installer", "ytdlp-ui.iss"));
        Assert.AreEqual("AppVerName={#MyAppName} {#MyAppVersion}",
            script.Split('\n').Single(line => line.StartsWith("AppVerName=", StringComparison.Ordinal)).TrimEnd());
        StringAssert.Contains(script, "compiler:Default.isl,ChineseSimplified.isl");
        StringAssert.Contains(script, "SuppressibleMsgBox(");
        StringAssert.Contains(script, "MB_YESNO or MB_DEFBUTTON2");
        string messages = File.ReadAllText(Path.Combine(root, "installer", "ChineseSimplified.isl"));
        StringAssert.Contains(messages, "LanguageID=$0804");
        StringAssert.Contains(messages, "WizardReady=准备安装");
    }

    [TestMethod]
    public void SecondaryProcessExitsBeforeInitializingUserDataServices()
    {
        string startup = File.ReadAllText(Path.Combine(FindProjectRoot(), "App.xaml.cs"));
        int guard = startup.IndexOf("SingleInstanceGuard.Acquire()", StringComparison.Ordinal);
        int duplicate = startup.IndexOf("if (!_singleInstance.IsPrimaryInstance)", StringComparison.Ordinal);
        int exit = startup.IndexOf("Shutdown(0)", StringComparison.Ordinal);
        int services = startup.IndexOf("ApplicationServices.CreateAsync(", StringComparison.Ordinal);
        Assert.IsTrue(guard >= 0 && guard < duplicate && duplicate < exit && exit < services);
    }

    [TestMethod]
    public void ToolArchivesPinLengthAndAllowOnlyTheDesignatedFfmpegDistributor()
    {
        var policy = new TrustedDownloadSourcePolicy();
        using var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(FindProjectRoot(), "Resources", "dependencies.json")));
        Dictionary<string, long> sizes = new()
        {
            ["ffmpeg"] = 109728040,
            ["aria2"] = 2475379,
            ["deno"] = 42032643,
            ["yt-dlp"] = 23676803
        };
        foreach (var tool in json.RootElement.GetProperty("dependencies").EnumerateArray())
        {
            var id = tool.GetProperty("id").GetString()!;
            var uri = new Uri(tool.GetProperty("downloadUri").GetString()!);
            Assert.IsTrue(policy.IsAllowedInitialUri(uri));
            Assert.AreEqual(sizes[id], tool.GetProperty("expectedSizeBytes").GetInt64());
            Assert.IsTrue(sizes.Remove(id));
            if (id == "ffmpeg")
            {
                Assert.AreEqual("https://github.com/GyanD/codexffmpeg/releases/download/8.1.2/ffmpeg-8.1.2-essentials_build.zip", uri.AbsoluteUri);
                Assert.AreEqual("db580001caa24ac104c8cb856cd113a87b0a443f7bdf47d8c12b1d740584a2ec", tool.GetProperty("sha256").GetString());
                Assert.IsFalse(policy.IsAllowedInitialUri(new Uri(uri.AbsoluteUri.Replace("/GyanD/", "/other/"))));
            }
        }

        Assert.AreEqual(0, sizes.Count);
    }

    [TestMethod]
    public void ProjectAndAssemblyVersionsAre310()
    {
        string projectRoot = FindProjectRoot();
        XDocument project = XDocument.Load(Path.Combine(projectRoot, "ytdlp-ui.csproj"));

        Assert.AreEqual(ExpectedProductVersion, ReadSingleProjectProperty(project, "Version"));
        Assert.AreEqual(ExpectedAssemblyVersion, ReadSingleProjectProperty(project, "AssemblyVersion"));
        Assert.AreEqual(ExpectedAssemblyVersion, ReadSingleProjectProperty(project, "FileVersion"));
        Assert.AreEqual(
            ExpectedAssemblyVersion,
            typeof(FileDownloadService).Assembly.GetName().Version?.ToString());
    }

    [TestMethod]
    public void ManifestAndInstallerVersionsAre310()
    {
        string projectRoot = FindProjectRoot();
        XDocument manifest = XDocument.Load(Path.Combine(projectRoot, "app.manifest"));
        XElement assemblyIdentity = manifest
            .Descendants()
            .Single(element => element.Name.LocalName == "assemblyIdentity");
        string installer = File.ReadAllText(
            Path.Combine(projectRoot, "installer", "ytdlp-ui.iss"));

        Assert.AreEqual(ExpectedAssemblyVersion, assemblyIdentity.Attribute("version")?.Value);
        StringAssert.Contains(installer, "#define MyAppVersion \"3.1.0\"");
        StringAssert.Contains(installer, "OutputBaseFilename=ytdlp-ui-Setup-3.1.0");
    }

    [TestMethod]
    public void UpgradeDoesNotDeleteUnknownFilesOrPackagePrivateData()
    {
        string script = File.ReadAllText(Path.Combine(FindProjectRoot(), "installer", "ytdlp-ui.iss"));
        Assert.IsFalse(Regex.IsMatch(script, @"(?im)^\s*\[InstallDelete\]"));
        StringAssert.Contains(script, "PrivilegesRequired=lowest");
        StringAssert.Contains(script, "UsePreviousAppDir=yes");
        StringAssert.Contains(script, "CompareVersions(InstalledVersion, '{#MyAppVersion}') > 0");
        string exclusions = script.Split('\n').Single(line => line.StartsWith("Source:", StringComparison.Ordinal));
        foreach (string item in new[] { @"UserData\*", @"Logs\*", "settings.json", "cookies.txt", "statistics.json", "*.db", "*.part" })
        {
            StringAssert.Contains(exclusions, item);
        }
    }

    [TestMethod]
    public void InstallerOnlyRetiresThePreviousUninstallLinkAfterVerifyingItsReplacement()
    {
        string script = File.ReadAllText(Path.Combine(FindProjectRoot(), "installer", "ytdlp-ui.iss"));
        string icon = script.Split('\n').Single(line => line.Contains("Filename: \"{uninstallexe}\"", StringComparison.Ordinal));
        StringAssert.Contains(icon, "Check: CanCreateUninstallLink");
        StringAssert.Contains(script, @"{group}\卸载 {#MyAppName}.lnk");
        StringAssert.Contains(script, @"{group}\Uninstall {#MyAppName}.lnk");
        StringAssert.Contains(script, "RegQueryStringValue(HKCU, UninstallRegistryKey, 'UninstallString', PreviousUninstaller)");
        StringAssert.Contains(script, "SameText(RemoveQuotes(PreviousUninstaller), ExpandConstant('{uninstallexe}'))");
        StringAssert.Contains(script, "FILE_ATTRIBUTE_REPARSE_POINT");
        StringAssert.Contains(script, "TargetsFile(Path, ExpandConstant('{uninstallexe}'))");
        StringAssert.Contains(script, "SameText(Link.TargetPath, Target)");
        StringAssert.Contains(script, "Link.Arguments = ''");

        string cleanup = script[script.IndexOf("procedure CurStepChanged", StringComparison.Ordinal)..];
        int deletion = cleanup.IndexOf("RetireShortcut(Obsolete, ExpandConstant('{uninstallexe}'))", StringComparison.Ordinal);
        Assert.IsTrue(deletion > 0);
        string guards = cleanup[..deletion];
        StringAssert.Contains(guards, "CurStep <> ssPostInstall");
        StringAssert.Contains(guards, "IsOurUninstallLink(Selected)");
        StringAssert.Contains(guards, "IsOurUninstallLink(Obsolete)");
        StringAssert.Contains(script, "if TargetsFile(Obsolete, Target) then");
        CollectionAssert.AreEquivalent(new[] { "DeleteFile(Obsolete)", "DeleteFile(LegacyExe)" },
            Regex.Matches(script, @"(?i)\bDeleteFile\s*\([^)]*\)").Select(m => m.Value).ToArray());
    }

    [TestMethod]
    public void ProductAssemblyAndDistributionFilesShareTheNewName()
    {
        const string name = "ytdlp-ui";
        var assembly = typeof(FileDownloadService).Assembly;
        Assert.AreEqual(name, Infrastructure.ApplicationVersion.Name);
        Assert.AreEqual(name, assembly.GetCustomAttribute<AssemblyProductAttribute>()?.Product);
        string root = FindProjectRoot();
        string setup = File.ReadAllText(Path.Combine(root, "installer", "ytdlp-ui.iss"));
        StringAssert.Contains(setup, $"#define MyAppName \"{name}\"");
        StringAssert.Contains(setup, $"#define MyAppExeName \"{name}.exe\"");
        StringAssert.Contains(setup, @"DefaultDirName={localappdata}\Programs\{#MyAppName}");
        string file = $"{name}-Setup-{ExpectedProductVersion}";
        StringAssert.Contains(setup, $"OutputBaseFilename={file}");
        StringAssert.Contains(File.ReadAllText(Path.Combine(root, "scripts", "build-installer.ps1")), file + ".exe");
        StringAssert.Contains(File.ReadAllText(Path.Combine(root, ".github", "workflows", "windows-ci.yml")), file + ".exe");
        StringAssert.Contains(File.ReadAllText(Path.Combine(root, "scripts", "package-source.ps1")), name + "-$Version-source.zip");
    }

    [TestMethod]
    public void RenameKeepsExistingDataAndInstanceIdentity()
    {
        using var temp = new TestDirectory();
        var paths = new ApplicationPathService(temp.Root, temp.Combine("roaming"));
        string root = temp.Combine("IDM_UltraV3Pro");
        Assert.AreEqual(Path.Combine(root, "Config", "settings.json"), paths.SettingsFilePath);
        Assert.AreEqual(Path.Combine(root, "Data", "download-history.json"), paths.HistoryFilePath);
        Assert.AreEqual(Path.Combine(root, "Data", "statistics.json"), paths.StatisticsFilePath);
        Assert.AreEqual(Path.Combine(root, "Tools"), paths.ToolsDirectory);
        string setup = File.ReadAllText(Path.Combine(FindProjectRoot(), "installer", "ytdlp-ui.iss"));
        StringAssert.Contains(setup, "#define MyAppId \"{{2B03F5B3-65AE-4A39-A071-6649CF7D1358}\"");
        StringAssert.Contains(setup, @"AppMutex=Local\IDM_UltraV3Pro_2B03F5B3-65AE-4A39-A071-6649CF7D1358");
    }

    [TestMethod]
    public void UpgradeVerifiesPreviousIdentityAndNewShortcutsBeforeRetiringLegacyNames()
    {
        string setup = File.ReadAllText(Path.Combine(FindProjectRoot(), "installer", "ytdlp-ui.iss"));
        StringAssert.Contains(setup, "UsePreviousGroup=no");
        StringAssert.Contains(setup, "Check: CanCreateMenuLink");
        StringAssert.Contains(setup, "Check: CanCreateDesktopLink");
        StringAssert.Contains(setup, "SameText(RemoveQuotes(PreviousIcon), Path)");
        StringAssert.Contains(setup, "GetSHA256OfFile(Path)");
        Assert.AreEqual(3, Regex.Matches(setup, "SameText\\(Digest, '[0-9A-F]{64}'\\)").Count);
        string upgrade = setup[setup.IndexOf("procedure UpgradeLegacyName", StringComparison.Ordinal)..];
        int firstRemoval = upgrade.IndexOf("RetireShortcut(LegacyMenu, LegacyExe)", StringComparison.Ordinal);
        Assert.IsTrue(firstRemoval > 0);
        StringAssert.Contains(upgrade[..firstRemoval], "not KnownLegacyExe(LegacyExe)");
        StringAssert.Contains(upgrade[..firstRemoval], @"TargetsFile(ExpandConstant('{group}\{#MyAppName}.lnk'), NewExe)");
        StringAssert.Contains(upgrade, "not FileOrDirExists(LegacyMenu) and not FileOrDirExists(LegacyDesktop)");
        StringAssert.Contains(upgrade, "if IsOurUninstallLink(Selected) then");
        Assert.IsTrue(upgrade.IndexOf("DeleteFile(LegacyExe)", StringComparison.Ordinal) > firstRemoval);
    }

    [TestMethod]
    public void YtDlpUsesVerifiedWindowsReleaseAndMatchingNotice()
    {
        const string version = "2026.12.12";
        const string digest = "4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6";
        const string source = "https://github.com/yt-dlp/yt-dlp";
        string root = FindProjectRoot();
        using JsonDocument manifest = JsonDocument.Parse(
            File.ReadAllBytes(Path.Combine(root, "Resources", "dependencies.json")));
        JsonElement tool = manifest.RootElement.GetProperty("dependencies").EnumerateArray()
            .Single(item => item.GetProperty("id").GetString() == "yt-dlp");
        Assert.AreEqual(version, tool.GetProperty("version").GetString());
        Assert.AreEqual(version, tool.GetProperty("minimumVersion").GetString());
        Assert.AreEqual("stable", tool.GetProperty("updateChannel").GetString());
        Assert.IsFalse(tool.GetProperty("allowDowngrade").GetBoolean());
        Assert.AreEqual($"{source}/releases/download/{version}/yt-dlp.exe", tool.GetProperty("downloadUri").GetString());
        Assert.AreEqual($"{source}/releases/tag/{version}", tool.GetProperty("sourceUri").GetString());
        Assert.AreEqual(23676803L, tool.GetProperty("expectedSizeBytes").GetInt64());
        Assert.AreEqual(digest, tool.GetProperty("sha256").GetString());
        string notice = File.ReadLines(Path.Combine(root, "THIRD_PARTY_NOTICES.md"))
            .Single(line => line.StartsWith("| yt-dlp |", StringComparison.Ordinal));
        StringAssert.Contains(notice, version);
        StringAssert.Contains(notice, digest);
    }

    [TestMethod]
    public void RuntimeUserAgentsUseCurrentProductVersion()
    {
        using FileDownloadService dependencyDownloader = new(
            new TrustedDownloadSourcePolicy(),
            new TestLoggingService());
        using DirectHttpDownloadEngine directHttp = new();

        HttpClient dependencyClient = ReadPrivateHttpClient(dependencyDownloader, "_httpClient");
        HttpClient directClient = ReadPrivateHttpClient(directHttp, "_client");

        Assert.AreEqual(
            "ytdlp-ui/3.1.0",
            dependencyClient.DefaultRequestHeaders.UserAgent.ToString());
        Assert.AreEqual(
            "ytdlp-ui/3.1.0",
            directClient.DefaultRequestHeaders.UserAgent.ToString());
    }

    [TestMethod]
    public void ReleaseScriptsUse310AndGuardAgainstZeroDiscoveredTests()
    {
        string projectRoot = FindProjectRoot();
        string sourcePackaging = File.ReadAllText(
            Path.Combine(projectRoot, "scripts", "package-source.ps1"));
        string testScript = File.ReadAllText(Path.Combine(projectRoot, "scripts", "test.ps1"));

        StringAssert.Contains(sourcePackaging, "[string]$Version = '3.1.0'");
        StringAssert.Contains(testScript, "--minimum-expected-tests");
        Assert.IsFalse(
            testScript.Contains("dotnet test", StringComparison.OrdinalIgnoreCase),
            "The release test script must use the Microsoft Testing Platform executable directly.");

        foreach (string requiredExclusion in new[]
                 {
                     "baseline-audit.md",
                     ".broken-backup",
                     ".corrupted.",
                     ".bak",
                     ".7z"
                 })
        {
            StringAssert.Contains(sourcePackaging, requiredExclusion);
        }
    }

    [TestMethod]
    public void PublicReleaseFilesDoNotContainMachineSpecificAbsolutePaths()
    {
        string projectRoot = FindProjectRoot();
        string[] relativePaths =
        {
            "README.md",
            "README-SOFT-PAUSE.md",
            Path.Combine("docs", "architecture.md"),
            Path.Combine("docs", "build-and-release.md"),
            Path.Combine("docs", "manual-acceptance.md"),
            Path.Combine("docs", "final-verification.md"),
            Path.Combine("docs", "privacy.md"),
            Path.Combine("installer", "ytdlp-ui.iss"),
            Path.Combine("Services", "Settings", "SettingsService.cs")
        };

        foreach (string relativePath in relativePaths)
        {
            string content = File.ReadAllText(Path.Combine(projectRoot, relativePath));
            Assert.IsFalse(
                Regex.IsMatch(content, @"(?i)(?:^|[^A-Za-z])[A-Z]:\\(?:Users|Download)\\"),
                $"Machine-specific absolute path found in public release file: {relativePath}");
        }
    }

    private static string FindProjectRoot()
    {
        DirectoryInfo? current = new(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "ytdlp-ui.csproj")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate the ytdlp-ui project root.");
    }

    private static string ReadSingleProjectProperty(XDocument project, string propertyName) =>
        project
            .Descendants()
            .Single(element => element.Name.LocalName == propertyName)
            .Value;

    private static HttpClient ReadPrivateHttpClient(object instance, string fieldName)
    {
        FieldInfo? field = instance.GetType().GetField(
            fieldName,
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(field, $"Expected private HttpClient field '{fieldName}'.");
        HttpClient? client = field.GetValue(instance) as HttpClient;
        Assert.IsNotNull(client, $"Expected '{fieldName}' to contain an HttpClient.");
        return client;
    }
}

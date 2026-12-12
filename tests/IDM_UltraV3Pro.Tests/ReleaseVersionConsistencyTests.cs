using System.Net.Http;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using IDM_UltraV3Pro.Downloads;
using IDM_UltraV3Pro.Services.Dependencies;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IDM_UltraV3Pro.Tests;

[TestClass]
public sealed class ReleaseVersionConsistencyTests
{
    private const string ExpectedProductVersion = "3.0.3";
    private const string ExpectedAssemblyVersion = "3.0.3.0";

    [TestMethod]
    public void ProjectAndAssemblyVersionsAre303()
    {
        string projectRoot = FindProjectRoot();
        XDocument project = XDocument.Load(Path.Combine(projectRoot, "IDM_UltraV3Pro.csproj"));

        Assert.AreEqual(ExpectedProductVersion, ReadSingleProjectProperty(project, "Version"));
        Assert.AreEqual(ExpectedAssemblyVersion, ReadSingleProjectProperty(project, "AssemblyVersion"));
        Assert.AreEqual(ExpectedAssemblyVersion, ReadSingleProjectProperty(project, "FileVersion"));
        Assert.AreEqual(
            ExpectedAssemblyVersion,
            typeof(FileDownloadService).Assembly.GetName().Version?.ToString());
    }

    [TestMethod]
    public void ManifestAndInstallerVersionsAre303()
    {
        string projectRoot = FindProjectRoot();
        XDocument manifest = XDocument.Load(Path.Combine(projectRoot, "app.manifest"));
        XElement assemblyIdentity = manifest
            .Descendants()
            .Single(element => element.Name.LocalName == "assemblyIdentity");
        string installer = File.ReadAllText(
            Path.Combine(projectRoot, "installer", "IDM_UltraV3Pro.iss"));

        Assert.AreEqual(ExpectedAssemblyVersion, assemblyIdentity.Attribute("version")?.Value);
        StringAssert.Contains(installer, "#define MyAppVersion \"3.0.3\"");
        StringAssert.Contains(installer, "OutputBaseFilename=IDM_UltraV3Pro_Setup_3.0.3");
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
            "IDM-Ultra-V3-Pro/3.0.3",
            dependencyClient.DefaultRequestHeaders.UserAgent.ToString());
        Assert.AreEqual(
            "IDM-UltraV3Pro/3.0.3",
            directClient.DefaultRequestHeaders.UserAgent.ToString());
    }

    [TestMethod]
    public void ReleaseScriptsUse303AndGuardAgainstZeroDiscoveredTests()
    {
        string projectRoot = FindProjectRoot();
        string sourcePackaging = File.ReadAllText(
            Path.Combine(projectRoot, "scripts", "package-source.ps1"));
        string testScript = File.ReadAllText(Path.Combine(projectRoot, "scripts", "test.ps1"));

        StringAssert.Contains(sourcePackaging, "[string]$Version = '3.0.3'");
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
            Path.Combine("docs", "final-verification.md"),
            Path.Combine("docs", "privacy.md"),
            Path.Combine("installer", "IDM_UltraV3Pro.iss"),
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
            if (File.Exists(Path.Combine(current.FullName, "IDM_UltraV3Pro.csproj")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate the IDM_UltraV3Pro project root.");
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

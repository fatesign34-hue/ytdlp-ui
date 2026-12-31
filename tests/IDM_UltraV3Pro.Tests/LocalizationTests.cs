using System.Text.RegularExpressions;
using IDM_UltraV3Pro.Infrastructure;
using IDM_UltraV3Pro.Models;
using IDM_UltraV3Pro.Persistence;
using IDM_UltraV3Pro.Services.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IDM_UltraV3Pro.Tests;

[TestClass]
public sealed class LocalizationTests
{
    [TestMethod]
    public void ToolHintsExplainTemporaryStorageOnlyInAcceptanceMode()
    {
        foreach (var language in UiText.Languages)
        {
            var strings = UiText.Load(language.Code);
            foreach (string key in new[] { "InstallHint", "PathsHelp" })
            {
                StringAssert.Contains(strings[key], "LocalAppData");
                Assert.IsTrue(strings.TryGetValue("Isolated" + key, out var isolated), language.Code + "/" + key);
                Assert.IsFalse(isolated.Contains("LocalAppData", StringComparison.OrdinalIgnoreCase));
                StringAssert.Contains(isolated, "PATH");
            }
        }
    }

    [TestMethod]
    public void AllLanguagesIncludeStartupAndQualityLabels()
    {
        foreach (var language in UiText.Languages)
        {
            var strings = UiText.Load(language.Code);
            foreach (string key in new[] { "AlreadyRunning", "SwitchWindow", "StartupFailed", "OperationFailed", "Best", "Automatic" })
            {
                Assert.IsTrue(strings.ContainsKey(key), $"{language.Code}: {key}");
            }

            StringAssert.Contains(strings["SwitchWindow"], "{0}");
        }
    }

    [TestMethod]
    [DoNotParallelize]
    public void ValidationAndQualityUseCurrentLanguageWithoutChangingStoredCodes()
    {
        using TestDirectory directory = new();
        var service = new SettingsService(new TestApplicationPathService(directory.Root), new AtomicJsonStore());
        var settings = new AppSettings { DownloadPath = "", FragmentThreads = 33 };
        string previous = UiText.Current.Code;
        try
        {
            foreach (var language in UiText.Languages)
            {
                UiText.Current.Apply(language.Code);
                var errors = service.Validate(settings, false);
                Assert.AreEqual(UiText.Get("FolderRequired"), errors.Errors.Single(
                    e => e.PropertyName == nameof(settings.DownloadPath)).Message);
                StringAssert.Contains(errors.ToDisplayMessage(), UiText.Get("Fragments"));
                Assert.AreEqual(UiText.Get("Best"), UiText.EnumLabel(settings.PreferredResolution));
                Assert.AreEqual(UiText.Get("Automatic"), UiText.EnumLabel(settings.BrowserCookieSource));
                Assert.AreEqual("mp4", UiText.EnumLabel("mp4"));
            }

            Assert.AreEqual("best", settings.PreferredResolution);
            Assert.AreEqual("auto", settings.BrowserCookieSource);
        }
        finally
        {
            UiText.Current.Apply(previous);
        }
    }

    [TestMethod]
    public void LanguageSelectionHandlesSystemVariantsAndUnknownCodes()
    {
        Assert.AreEqual("zh-Hant", UiText.Resolve("system", "zh-HK"));
        Assert.AreEqual("zh-Hant", UiText.Resolve("system", "zh-Hant-TW"));
        Assert.AreEqual("zh-Hans", UiText.Resolve(null, "zh-CN"));
        Assert.AreEqual("en", UiText.Resolve("system", "en-GB"));
        Assert.AreEqual("pt-BR", UiText.Resolve("system", "pt-PT"));
        Assert.AreEqual("en", UiText.Resolve("system", "nl-NL"));
        Assert.AreEqual("fr", UiText.Resolve("FR", "zh-CN"));
        Assert.AreEqual("system", UiText.Normalize("../../file"));
    }

    [TestMethod]
    public void EveryCatalogHasTheSameKeysAndPlaceholders()
    {
        var reference = UiText.Load("zh-Hans");
        Assert.IsTrue(reference.Count >= 220);
        Assert.AreEqual(10, UiText.Languages.DistinctBy(item => item.Code).Count());
        foreach (var choice in UiText.Languages)
        {
            var catalog = UiText.Load(choice.Code);
            CollectionAssert.AreEquivalent(reference.Keys.ToArray(), catalog.Keys.ToArray(), choice.Code);
            foreach (var (key, value) in catalog)
            {
                string context = $"{choice.Code}/{key}";
                Assert.IsFalse(string.IsNullOrWhiteSpace(value), context);
                CollectionAssert.AreEquivalent(Parameters(reference[key]), Parameters(value), context);
                _ = System.Text.CompositeFormat.Parse(value);
            }
        }

        static string[] Parameters(string value) => Regex.Matches(value, @"\{\d+\}").Select(m => m.Value).ToArray();
    }
}

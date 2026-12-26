using System.Text.RegularExpressions;
using IDM_UltraV3Pro.Infrastructure;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IDM_UltraV3Pro.Tests;

[TestClass]
public sealed class LocalizationTests
{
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

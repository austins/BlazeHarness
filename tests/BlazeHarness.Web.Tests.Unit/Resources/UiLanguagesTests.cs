using BlazeHarness.Web.Resources;
using System.Globalization;

namespace BlazeHarness.Web.Tests.Unit.Resources;

internal sealed class UiLanguagesTests
{
    private readonly UiLanguages _sut = new([CultureInfo.GetCultureInfo("zh-Hans"), CultureInfo.GetCultureInfo("ru")]);

    [Test]
    public async Task All_TranslatedCultures_ListsEnglishFirstThenNativeNames()
    {
        // Act
        var all = _sut.All;

        // Assert
        await Assert.That(all.Select(language => language.Culture)).IsEquivalentTo(["en-US", "ru", "zh-Hans"], CollectionOrdering.Matching);
        await Assert.That(all[0].DisplayName).IsEqualTo("English");
        await Assert.That(all[1].DisplayName).StartsWith("Р");
    }

    [Test]
    [Arguments("en-GB", "en-US")]
    [Arguments("ru-RU", "ru")]
    [Arguments("ru", "ru")]
    [Arguments("zh-CN", "zh-Hans")]
    [Arguments("zh-Hans", "zh-Hans")]
    [Arguments("zh-TW", "en-US")]
    [Arguments("fr-FR", "en-US")]
    public async Task Resolve_RequestCulture_FindsTheTranslatedLanguageOrEnglish(string culture, string expected)
    {
        // Act
        var result = _sut.Resolve(CultureInfo.GetCultureInfo(culture));

        // Assert
        await Assert.That(result).IsEqualTo(expected);
    }

    [Test]
    public async Task SupportedCultures_TranslatedCultures_IncludesParentCultures()
    {
        // Act
        var cultures = _sut.SupportedCultures;

        // Assert
        await Assert.That(cultures).IsEquivalentTo(["en-US", "en", "ru", "zh-Hans", "zh"]);
    }
}

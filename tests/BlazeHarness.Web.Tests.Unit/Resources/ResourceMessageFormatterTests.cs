using BlazeHarness.Web.Resources;
using System.Globalization;
using System.Resources;

namespace BlazeHarness.Web.Tests.Unit.Resources;

internal sealed class ResourceMessageFormatterTests
{
    private readonly ResourceMessageFormatter _sut = new(
        new ResourceManager("BlazeHarness.Web.Tests.Unit.Resources.TestMessages", typeof(ResourceMessageFormatterTests).Assembly),
        CultureInfo.GetCultureInfo("en-US"));

    [Test]
    [Arguments("fr-FR", "TranslatedCount", 0, "0 article")]
    [Arguments("fr-CA", "TranslatedCount", 2, "2 articles")]
    [Arguments("fr-FR", "FallbackCount", 0, "0 items")]
    [Arguments("fr-CA", "FallbackCount", 1, "1 item")]
    [Arguments("en-US", "FallbackCount", 2, "2 items")]
    public async Task Format_TranslatedAndFallbackMessages_UsesTheLanguageOfTheResource(
        string culture, string key, int count, string expected)
    {
        // Arrange
        var arguments = new Dictionary<string, object?> { ["count"] = count };

        // Act
        var result = _sut.Format(key, arguments, CultureInfo.GetCultureInfo(culture));

        // Assert
        await Assert.That(result).IsEqualTo(expected);
    }

    [Test]
    public async Task FormatMarkup_TagsAndArguments_ConvertsOnlyKnownTagsAndEncodesTheRest()
    {
        // Arrange
        var arguments = new Dictionary<string, object?> { ["name"] = "<i>x</i>", ["file"] = "a&b.json" };

        // Act
        var result = _sut.FormatMarkup("Markup", arguments, CultureInfo.GetCultureInfo("en-US"));

        // Assert
        await Assert.That(result.Value).IsEqualTo("Removes <strong>&lt;i&gt;x&lt;/i&gt;</strong> from <code>a&amp;b.json</code> &amp; &lt;b&gt;[unknown]");
    }

    [Test]
    public async Task Format_MissingKey_ReportsTheMissingResource()
    {
        // Arrange
        var arguments = new Dictionary<string, object?>();

        // Act
        var act = () => _sut.Format("Missing", arguments, CultureInfo.GetCultureInfo("fr-FR"));

        // Assert
        await Assert.That(act).Throws<KeyNotFoundException>().WithMessageContaining("Missing", StringComparison.Ordinal);
    }

    [Test]
    public async Task Format_FallbackBeforeTranslation_KeepsTheTranslatedLanguage()
    {
        // Arrange
        var arguments = new Dictionary<string, object?> { ["count"] = 0 };
        var culture = CultureInfo.GetCultureInfo("fr-CA");

        // Act
        var fallback = _sut.Format("FallbackCount", arguments, culture);
        var translated = _sut.Format("TranslatedCount", arguments, culture);

        // Assert
        await Assert.That(fallback).IsEqualTo("0 items");
        await Assert.That(translated).IsEqualTo("0 article");
    }
}

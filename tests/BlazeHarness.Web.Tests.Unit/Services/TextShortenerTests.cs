using BlazeHarness.Web.Services;

namespace BlazeHarness.Web.Tests.Unit.Services;

internal sealed class TextShortenerTests
{
    [Test]
    public async Task Shorten_TextThatFits_ReturnsItUnchanged()
    {
        // Arrange
        const string text = "short";

        // Act
        var result = TextShortener.Shorten(text, 5);

        // Assert
        await Assert.That(result).IsEqualTo(text);
    }

    [Test]
    public async Task Shorten_LongText_CutsAndAddsEllipsis()
    {
        // Arrange
        const string text = "abcdefgh";

        // Act
        var result = TextShortener.Shorten(text, 3);

        // Assert
        await Assert.That(result).IsEqualTo("abc…");
    }

    [Test]
    public async Task Shorten_CutInsideSurrogatePair_DropsTheHalfPair()
    {
        // Arrange
        const string text = "ab😀cd";

        // Act
        var result = TextShortener.Shorten(text, 3);

        // Assert
        await Assert.That(result).IsEqualTo("ab…");
    }
}

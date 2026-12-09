using BlazeHarness.Web.Components.Conversation;
using System.Globalization;

namespace BlazeHarness.Web.Tests.Unit.Components.Conversation;

internal sealed class TokenFormatTests
{
    [Test]
    [Arguments(0, "0")]
    [Arguments(950, "950")]
    [Arguments(1000, "1k")]
    [Arguments(4200, "4.2k")]
    [Arguments(9999, "10k")]
    [Arguments(10_000, "10k")]
    [Arguments(128_000, "128k")]
    public async Task Of_ShortensLargeCounts(long tokens, string expected)
    {
        // Arrange
        using var _ = new InvariantCulture();

        // Act
        var text = TokenFormat.Of(tokens);

        // Assert
        await Assert.That(text).IsEqualTo(expected);
    }

    [Test]
    public async Task Elapsed_UnderAMinute_ShowsWholeSeconds()
    {
        // Arrange
        using var _ = new InvariantCulture();

        // Act
        var text = TokenFormat.Elapsed(TimeSpan.FromSeconds(7.9));

        // Assert
        await Assert.That(text).IsEqualTo("7 s");
    }

    [Test]
    public async Task Elapsed_AMinuteOrMore_UsesTheDurationFormat()
    {
        // Act
        var text = TokenFormat.Elapsed(TimeSpan.FromSeconds(90));

        // Assert
        await Assert.That(text).IsEqualTo(TokenFormat.Duration(TimeSpan.FromSeconds(90)));
    }

    private sealed class InvariantCulture : IDisposable
    {
        private readonly CultureInfo _previous = CultureInfo.CurrentCulture;

        public InvariantCulture()
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        }

        public void Dispose()
        {
            CultureInfo.CurrentCulture = _previous;
        }
    }
}

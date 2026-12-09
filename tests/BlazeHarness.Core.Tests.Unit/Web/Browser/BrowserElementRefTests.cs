using BlazeHarness.Core.Web.Browser;

namespace BlazeHarness.Core.Tests.Unit.Web.Browser;

internal sealed class BrowserElementRefTests
{
    [Test]
    public async Task Format_NodeId_PrefixesE()
    {
        // Act
        var result = BrowserElementRef.Format(42);

        // Assert
        await Assert.That(result).IsEqualTo("e42");
    }

    [Test]
    [Arguments("e42", 42)]
    [Arguments("e1", 1)]
    public async Task TryParse_Ref_ReturnsNodeId(string text, long expected)
    {
        // Act
        var parsed = BrowserElementRef.TryParse(text, out var id);

        // Assert
        await Assert.That(parsed).IsTrue();
        await Assert.That(id).IsEqualTo(expected);
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("e")]
    [Arguments("e0")]
    [Arguments("42")]
    [Arguments("e-3")]
    [Arguments("e4x")]
    [Arguments("button")]
    public async Task TryParse_NotARef_ReturnsFalse(string? text)
    {
        // Act
        var parsed = BrowserElementRef.TryParse(text, out _);

        // Assert
        await Assert.That(parsed).IsFalse();
    }
}

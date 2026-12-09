using BlazeHarness.Web.Hosting;

namespace BlazeHarness.Web.Tests.Integration.Hosting;

internal sealed class BrowserEndpointsTests
{
    [Test]
    public async Task StreamAddressOf_ChatId_IsRelativeAndMatchesTheRoute()
    {
        // Act
        var result = BrowserEndpoints.StreamAddressOf("0123abcd");

        // Assert
        await Assert.That(result).IsEqualTo("api/chats/0123abcd/browser/stream");
        await Assert.That(BrowserEndpoints.StreamRoute).IsEqualTo("/" + result.Replace("0123abcd", "{chatId}", StringComparison.Ordinal));
    }

    [Test]
    public async Task StreamAddressOf_ChatIdWithSlash_IsEscaped()
    {
        // Act
        var result = BrowserEndpoints.StreamAddressOf("a/b");

        // Assert
        await Assert.That(result).IsEqualTo("api/chats/a%2Fb/browser/stream");
    }

    [Test]
    public async Task ScreenshotAddressOf_ChatId_IsRelativeAndMatchesTheRoute()
    {
        // Act
        var result = BrowserEndpoints.ScreenshotAddressOf("0123abcd");

        // Assert
        await Assert.That(result).IsEqualTo("api/chats/0123abcd/browser/screenshot");
        await Assert.That(BrowserEndpoints.ScreenshotRoute).IsEqualTo("/" + result.Replace("0123abcd", "{chatId}", StringComparison.Ordinal));
    }
}

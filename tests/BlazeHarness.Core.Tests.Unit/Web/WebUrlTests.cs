using BlazeHarness.Core.Web;

namespace BlazeHarness.Core.Tests.Unit.Web;

internal sealed class WebUrlTests
{
    [Test]
    [Arguments("ftp://example.com/x")]
    [Arguments("file:///etc/passwd")]
    [Arguments("https://user:pw@example.com/")]
    [Arguments("example.com")]
    [Arguments("")]
    public async Task TryParse_Unsupported_False(string text)
    {
        // Act
        var ok = WebUrl.TryParse(text, out _, out var error);

        // Assert
        await Assert.That(ok).IsFalse();
        await Assert.That(error).IsNotEmpty();
    }

    [Test]
    public async Task SameSite_WwwDifference_True()
    {
        // Act
        var same = WebUrl.SameSite(new Uri("https://Example.com./a"), new Uri("http://example.com/b"));

        // Assert
        await Assert.That(same).IsTrue();
    }

    [Test]
    public async Task SameSite_Subdomain_False()
    {
        // Act
        var same = WebUrl.SameSite(new Uri("https://example.com"), new Uri("https://docs.example.com"));

        // Assert
        await Assert.That(same).IsFalse();
    }
}

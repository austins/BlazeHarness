using BlazeHarness.Core.Web;

namespace BlazeHarness.Core.Tests.Unit.Web;

internal sealed class UrlCanonicalizerTests
{
    [Test]
    public async Task Canonical_TrackingAndFragmentAndWww_Removed()
    {
        // Act
        var result = UrlCanonicalizer.Canonical("https://www.Example.com/a/?utm_source=x&id=2#top");

        // Assert
        await Assert.That(result).IsEqualTo(UrlCanonicalizer.Canonical("https://example.com/a?id=2"));
    }
}

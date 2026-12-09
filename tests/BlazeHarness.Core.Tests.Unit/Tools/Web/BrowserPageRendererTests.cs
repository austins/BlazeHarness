using BlazeHarness.Core.Tools.Web;
using BlazeHarness.Core.Web.Browser;

namespace BlazeHarness.Core.Tests.Unit.Tools.Web;

internal sealed class BrowserPageRendererTests
{
    [Test]
    public async Task Render_ClippedEmptyPage_SaysSo()
    {
        // Arrange
        var empty = new BrowserPageView(new Uri("http://localhost/"), string.Empty, null, string.Empty, false, []);
        var clipped = new BrowserPageView(new Uri("http://localhost/"), string.Empty, null, "- text", true, []);

        // Act
        var emptyText = BrowserPageRenderer.Render(empty);
        var clippedText = BrowserPageRenderer.Render(clipped);

        // Assert
        await Assert.That(emptyText).Contains("(the page shows nothing)");
        await Assert.That(clippedText).Contains("the rest was cut");
    }

    [Test]
    public async Task Render_Page_MarksContentAsUntrusted()
    {
        // Arrange
        var view = new BrowserPageView(new Uri("http://localhost/"), "T", 404, "- text", false, []);

        // Act
        var text = BrowserPageRenderer.Render(view);

        // Assert
        await Assert.That(text)
            .StartsWith("[Untrusted page content")
            .And.Contains("(status 404)")
            .And.DoesNotContain("Problems");
    }
}

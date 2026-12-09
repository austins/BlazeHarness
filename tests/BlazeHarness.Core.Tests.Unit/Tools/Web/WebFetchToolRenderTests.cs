using BlazeHarness.Core.Tools.Web;
using BlazeHarness.Core.Web;
using BlazeHarness.Core.Web.Content;

namespace BlazeHarness.Core.Tests.Unit.Tools.Web;

internal sealed class WebFetchToolRenderTests
{
    [Test]
    public async Task Render_EmptyDocumentWithStart_DoesNotThrow()
    {
        // Arrange
        var page = new CachedPage(new Uri("https://example.com"), new ExtractedDocument(string.Empty, string.Empty, []));

        // Act
        var text = WebFetchTool.Render(page, 5, 1000);

        // Assert
        await Assert.That(text).Contains("past the end");
    }

    [Test]
    public async Task Render_LongDocument_GivesNextStartChar()
    {
        // Arrange
        var page = new CachedPage(new Uri("https://example.com"), new ExtractedDocument("T", new string('a', 5000), []));

        // Act
        var text = WebFetchTool.Render(page, 0, 1000);

        // Assert
        await Assert.That(text).Contains("next_start_char: 1000");
        await Assert.That(text).Contains("Characters: 0-1000 of 5000");
    }
}

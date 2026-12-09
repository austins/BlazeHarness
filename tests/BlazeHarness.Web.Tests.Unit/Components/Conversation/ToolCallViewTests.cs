using BlazeHarness.Core.Agent;
using BlazeHarness.Core.Attachments;
using BlazeHarness.Core.Tools;
using BlazeHarness.Core.Tools.Files;
using BlazeHarness.Core.Tools.Web;
using BlazeHarness.Web.Components.Conversation;
using BlazeHarness.Web.Hosting;

namespace BlazeHarness.Web.Tests.Unit.Components.Conversation;

internal sealed class ToolCallViewTests
{
    [Test]
    public async Task FindImages_ReadFileWithKeptImage_ReturnsAttachmentAddress()
    {
        // Arrange
        var call = new ToolCallEntry("c1", ReadFileTool.ToolName, """{"path":"shots/live1.png"}""", "shots/live1.png")
        {
            Status = ToolCallStatus.Succeeded,
            Images = [new AttachmentInfo("img1", "read_file.png", "image/png", 1234, 0)],
        };

        // Act
        var images = ToolCallView.FindImages("chat1", call);

        // Assert
        await Assert.That(images).IsEquivalentTo([(AttachmentEndpoints.AddressOf("chat1", "img1"), "shots/live1.png")], CollectionOrdering.Matching);
    }

    [Test]
    public async Task FindImages_BrowserScreenshotWithoutPath_UsesKeptImageAndFallsBackToName()
    {
        // Arrange
        var call = new ToolCallEntry("c1", BrowserScreenshotTool.ToolName, "{}", string.Empty)
        {
            Status = ToolCallStatus.Succeeded,
            Images = [new AttachmentInfo("shot1", "browser_screenshot.png", "image/png", 2048, 0)],
        };

        // Act
        var images = ToolCallView.FindImages("chat1", call);

        // Assert
        await Assert.That(images).IsEquivalentTo([(AttachmentEndpoints.AddressOf("chat1", "shot1"), "browser_screenshot.png")], CollectionOrdering.Matching);
    }

    [Test]
    public async Task FindImages_ShowImageWithoutKeptCopy_FallsBackToFolderFileAddress()
    {
        // Arrange
        var call = new ToolCallEntry("c1", ShowImageTool.ToolName, """{"path":"out/pic.png"}""", "out/pic.png")
        {
            Status = ToolCallStatus.Succeeded,
        };

        // Act
        var images = ToolCallView.FindImages("chat1", call);

        // Assert
        await Assert.That(images).IsEquivalentTo([(AttachmentEndpoints.FileAddressOf("chat1", "out/pic.png"), "out/pic.png")], CollectionOrdering.Matching);
    }
}

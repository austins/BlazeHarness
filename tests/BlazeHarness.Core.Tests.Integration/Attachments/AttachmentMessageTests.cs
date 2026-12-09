using BlazeHarness.Core.Agent;
using BlazeHarness.Core.Attachments;
using BlazeHarness.Core.Tools;
using BlazeHarness.Tests.Shared;
using Microsoft.Extensions.AI;

namespace BlazeHarness.Core.Tests.Integration.Attachments;

internal sealed class AttachmentMessageTests : IDisposable
{
    private static readonly byte[] PngBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

    private readonly TempFolder _temp = new("bh-attachmsg-");
    private readonly ChatAttachments _store;

    public AttachmentMessageTests()
    {
        _store = new ChatAttachments(_temp.Root);
    }

    public void Dispose()
    {
        _temp.Dispose();
    }

    [Test]
    public async Task Build_NoAttachments_IsPlainText()
    {
        // Act
        var message = AttachmentMessage.Build("hello", [], _store);

        // Assert
        await Assert.That(message.Role).IsEqualTo(ChatRole.User);
        await Assert.That(message.Text).IsEqualTo("hello");
        await Assert.That(message.Contents).HasSingleItem();
    }

    [Test]
    public async Task Build_InlineText_AddsAFencedBlockNamingTheFile()
    {
        // Arrange
        var info = await _store.SaveAsync("a.cs", "int x;\n");

        // Act
        var message = AttachmentMessage.Build("look", [new SentAttachment(info, AttachmentDelivery.Inline)], _store);

        // Assert
        await Assert.That(message.Text).IsEqualTo("look\n\nAttached file a.cs:\n```\nint x;\n```");
    }

    [Test]
    public async Task Build_InlineTextWithBackticks_UsesALongerFence()
    {
        // Arrange
        var info = await _store.SaveAsync("doc.md", "```js\ncode\n```\n");

        // Act
        var message = AttachmentMessage.Build(string.Empty, [new SentAttachment(info, AttachmentDelivery.Inline)], _store);

        // Assert
        await Assert.That(message.Text).StartsWith("Attached file doc.md:\n````\n```js");
        await Assert.That(message.Text).EndsWith("```\n````");
    }

    [Test]
    public async Task Build_OnDemandText_NamesTheFileAndTheTool()
    {
        // Arrange
        var info = await _store.SaveAsync("big.log", string.Join('\n', Enumerable.Range(0, 300)));

        // Act
        var message = AttachmentMessage.Build("see", [new SentAttachment(info, AttachmentDelivery.OnDemand)], _store);

        // Assert
        await Assert.That(message.Text)
            .Contains($"id {info.Id}")
            .And.Contains("300 lines")
            .And.Contains("read_attachment")
            .And.StartsWith("see\n\n");

        // The id is random hex, so look for the line rather than the digits.
        await Assert.That(message.Text).DoesNotContain("\n299");
    }

    [Test]
    public async Task Build_Image_AddsImageContentAndANote()
    {
        // Arrange
        var info = await _store.SaveAsync("pic.png", PngBytes);

        // Act
        var message = AttachmentMessage.Build("what is this?", [new SentAttachment(info, AttachmentDelivery.Image)], _store);

        // Assert
        await Assert.That(message.Text).Contains($"[Attached image: pic.png, id {info.Id}, path {_store.Find(info.Id)!.Path}]");
        var image = await Assert.That(message.Contents.OfType<DataContent>()).HasSingleItem();
        await Assert.That(image.MediaType).IsEqualTo("image/png");
        await Assert.That(image.Data.ToArray()).IsEquivalentTo(PngBytes, CollectionOrdering.Matching);
    }

    [Test]
    public async Task Build_FileThatIsGone_SaysSo()
    {
        // Arrange
        var gone = new AttachmentInfo("0123abcd", "gone.txt", "text/plain", 3, 1);

        // Act
        var message = AttachmentMessage.Build("x", [new SentAttachment(gone, AttachmentDelivery.Inline)], _store);

        // Assert
        await Assert.That(message.Text).Contains("'gone.txt' is no longer available");
    }

    [Test]
    public async Task OmitImages_ReplacesImageContentWithANoteAndKeepsTheRest()
    {
        // Arrange
        var info = await _store.SaveAsync("pic.png", PngBytes);
        List<ChatMessage> messages =
        [
            new(ChatRole.System, "sys"),
            AttachmentMessage.Build("look", [new SentAttachment(info, AttachmentDelivery.Image)], _store),
        ];

        // Act
        AttachmentMessage.OmitImages(messages);

        // Assert
        await Assert.That(messages[0].Text).IsEqualTo("sys");
        await Assert.That(messages[1].Contents.OfType<DataContent>()).IsEmpty();
        await Assert.That(messages[1].Text).Contains("look");
        await Assert.That(messages[1].Text).Contains("this model can't view images");
    }

    [Test]
    public async Task ForToolImages_NoCallHasAnImage_ReturnsNull()
    {
        // Act
        var message = AttachmentMessage.ForToolImages([("read", "c1", [])]);

        // Assert
        await Assert.That(message).IsNull();
    }

    [Test]
    public async Task ForToolImages_PictureNoLongerSaved_SaysSo()
    {
        // Arrange
        var call = new ToolCallEntry("c1", "browser_screenshot", "{}", "x") { Images = [new AttachmentInfo("0123abcd", "browser_screenshot.png", "image/png", 3, 0)] };

        // Act
        var message = AttachmentMessage.ForToolImages([call], _store);

        // Assert
        await Assert.That(message!.Text).IsEqualTo("<tool_response>\n[Picture from browser_screenshot call c1, attachment 0123abcd is no longer available.]\n</tool_response>");
        await Assert.That(StepMessage.Is(message)).IsTrue();
        await Assert.That(message.Contents.OfType<DataContent>()).IsEmpty();
    }

    [Test]
    public async Task ForToolImages_PicturesPastTheCallBudget_NamesThemWithTheirIds()
    {
        // Arrange
        const long Size = 4L * 1024 * 1024;
        var pictures = Enumerable.Range(0, 6)
            .Select(i => new ToolImage(new DataContent(new byte[] { 1 }, "image/png"), new AttachmentInfo($"0000000{i}", "shot.png", "image/png", Size, 0)))
            .ToList();

        // Act
        var message = AttachmentMessage.ForToolImages([("shot", "c1", pictures)]);

        // Assert
        await Assert.That(message!.Contents.OfType<DataContent>()).Count().IsEqualTo(5);
        await Assert.That(message.Text).Contains("[Picture 1 of 6 from shot call c1, attachment 00000000:]");
        await Assert.That(message.Text).Contains("[Picture 6 of 6 from shot call c1, attachment 00000005 was not shown, to keep the pictures of one call under 20 MB. Read it with read_attachment and the id 00000005 if you need it.]");
    }

    [Test]
    public async Task ForToolImages_PictureTooLargeToView_IsNamedInstead()
    {
        // Arrange
        var info = new AttachmentInfo("0123abcd", "shot.png", "image/png", ImageFiles.MaxViewableBytes + 1, 0);

        // Act
        var message = AttachmentMessage.ForToolImages([("shot", "c1", [new ToolImage(new DataContent(new byte[] { 1 }, "image/png"), info)])]);

        // Assert
        await Assert.That(message!.Contents.OfType<DataContent>()).IsEmpty();
        await Assert.That(message.Text).Contains("[Picture from shot call c1, attachment 0123abcd was not shown:");
        await Assert.That(message.Text).Contains("larger than the 5 MB a picture can be.]");
    }

    [Test]
    public async Task WithoutToolImages_PictureWithoutAnAttachment_KeepsTheLabelInANote()
    {
        // Arrange
        var message = AttachmentMessage.ForToolImages([("shot", "c1", [new ToolImage(new DataContent(PngBytes, "image/png"))])])!;

        // Act
        var stripped = AttachmentMessage.WithoutToolImages(message);

        // Assert
        await Assert.That(stripped!.Contents.OfType<DataContent>()).IsEmpty();
        await Assert.That(stripped.Text).IsEqualTo("<tool_response>\n[Picture from shot call c1 was removed to save context.]\n</tool_response>");
        await Assert.That(StepMessage.Is(stripped)).IsTrue();
    }

    [Test]
    public async Task WithoutToolImages_UserMessage_ReturnsNull()
    {
        // Arrange
        var message = new ChatMessage(ChatRole.User, [new TextContent("look"), new DataContent(PngBytes, "image/png")]);

        // Act
        var stripped = AttachmentMessage.WithoutToolImages(message);

        // Assert
        await Assert.That(stripped).IsNull();
    }
}

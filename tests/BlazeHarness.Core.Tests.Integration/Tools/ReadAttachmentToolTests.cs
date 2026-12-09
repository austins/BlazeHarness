using BlazeHarness.Core.Attachments;
using BlazeHarness.Core.Tests.Integration.Attachments;
using BlazeHarness.Core.Tools;
using System.Text.Json;

namespace BlazeHarness.Core.Tests.Integration.Tools;

internal sealed class ReadAttachmentToolTests : IDisposable
{
    private readonly TempRoot _root = new();
    private readonly ChatAttachments _attachments;
    private readonly ReadAttachmentTool _sut;

    public ReadAttachmentToolTests()
    {
        _attachments = new ChatAttachments(Path.Combine(_root.Root, "attachments"));
        _sut = new ReadAttachmentTool(_attachments);
    }

    public void Dispose()
    {
        _root.Dispose();
    }

    [Test]
    public async Task ExecuteAsync_ById_ReadsTheFile(CancellationToken cancellationToken)
    {
        // Arrange
        var info = await _attachments.SaveAsync("a.txt", "one\ntwo\nthree");

        // Act
        var result = await RunAsync(new { id = info.Id }, cancellationToken);

        // Assert
        await Assert.That(result).IsEqualTo(ToolResult.Ok("one\ntwo\nthree"));
    }

    [Test]
    public async Task ExecuteAsync_WithOffsetAndLimit_ReadsAPiece(CancellationToken cancellationToken)
    {
        // Arrange
        var info = await _attachments.SaveAsync("a.txt", string.Join('\n', Enumerable.Range(1, 10).Select(i => "line" + i)));

        // Act
        var result = await RunAsync(new { id = info.Id, offset = 3, limit = 2 }, cancellationToken);

        // Assert
        await Assert.That(result.Output).StartsWith("line3\nline4").And.Contains("[Showing lines 3-4. Call again with offset=5 to continue.]");
    }

    [Test]
    public async Task ExecuteAsync_Image_ReturnsThePictureWithItsAttachment(CancellationToken cancellationToken)
    {
        // Arrange
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];
        var info = await _attachments.SaveAsync("pic.png", png);

        // Act
        var result = await RunAsync(new { id = info.Id }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(result.Output).Contains("pic.png").And.Contains("follows the tool results");
        var image = await Assert.That(result.Images).HasSingleItem();
        await Assert.That(image.Attachment!.Id).IsEqualTo(info.Id);
        await Assert.That(image.Content.MediaType).IsEqualTo("image/png");
        await Assert.That(image.Content.Data.ToArray()).IsEquivalentTo(png, CollectionOrdering.Matching);
    }

    [Test]
    [Arguments("0123abcd")]
    [Arguments("../../etc/passwd")]
    public async Task ExecuteAsync_UnknownOrMalformedId_IsAnError(string id, CancellationToken cancellationToken)
    {
        // Act
        var result = await RunAsync(new { id }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).Contains("no attachment");
    }

    [Test]
    public async Task Summarize_KnownId_ShowsTheFileName()
    {
        // Arrange
        var info = await _attachments.SaveAsync("report.txt", "x");
        using var document = JsonDocument.Parse($$"""{"id":"{{info.Id}}"}""");

        // Act
        var summary = _sut.Summarize(document.RootElement);

        // Assert
        await Assert.That(summary).IsEqualTo("report.txt");
    }

    [Test]
    public async Task Properties_Always_AreReadOnlyAndNeedNoApproval()
    {
        // Assert
        await Assert.That(_sut.IsReadOnly).IsTrue();
        await Assert.That(_sut.Name).IsEqualTo("read_attachment");
    }

    private Task<ToolResult> RunAsync(object args, CancellationToken cancellationToken)
    {
        return _sut.ExecuteAsync(TempRoot.Args(args), _root.Context, cancellationToken);
    }
}

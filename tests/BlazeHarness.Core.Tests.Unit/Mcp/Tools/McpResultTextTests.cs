using BlazeHarness.Core.Mcp.Tools;
using ModelContextProtocol.Protocol;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BlazeHarness.Core.Tests.Unit.Mcp.Tools;

internal sealed class McpResultTextTests
{
    [Test]
    public async Task Convert_TextBlocks_AreJoinedByNewlines()
    {
        // Arrange
        var result = new CallToolResult { Content = [new TextContentBlock { Text = "one" }, new TextContentBlock { Text = "two" }] };

        // Act
        var converted = McpResultText.Convert(result);

        // Assert
        await Assert.That(converted.Output).IsEqualTo("one\ntwo");
        await Assert.That(converted.IsError).IsFalse();
    }

    [Test]
    public async Task Convert_ServerError_IsAnErrorResult()
    {
        // Arrange
        var result = new CallToolResult { IsError = true, Content = [new TextContentBlock { Text = "no such file" }] };

        // Act
        var converted = McpResultText.Convert(result);

        // Assert
        await Assert.That(converted.IsError).IsTrue();
        await Assert.That(converted.Output).IsEqualTo("no such file");
    }

    [Test]
    public async Task Convert_Images_ArePassedOnWithTheSniffedType()
    {
        // Arrange
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];
        var result = new CallToolResult
        {
            Content = [ImageContentBlock.FromBytes(png, "image/jpeg"), new TextContentBlock { Text = "done" }, ImageContentBlock.FromBytes(png, "image/png")],
        };

        // Act
        var converted = McpResultText.Convert(result);

        // Assert
        await Assert.That(converted.Images).Count().IsEqualTo(2);
        await Assert.That(converted.Images).All(i => i.Content.MediaType == "image/png" && i.Attachment == null);
        await Assert.That(converted.Images[0].Content.Data.ToArray()).IsEquivalentTo(png, CollectionOrdering.Matching);
        await Assert.That(converted.Output).IsEqualTo("[Picture 1 of 2 (image/png, 12 bytes) follows the tool results.]\ndone\n[Picture 2 of 2 (image/png, 12 bytes) follows the tool results.]");
    }

    [Test]
    public async Task Convert_UnsupportedImage_IsNamedInstead()
    {
        // Arrange
        var result = new CallToolResult { Content = [ImageContentBlock.FromBytes(new byte[] { 1, 2, 3 }, "image/bmp")] };

        // Act
        var converted = McpResultText.Convert(result);

        // Assert
        await Assert.That(converted.Images).IsEmpty();
        await Assert.That(converted.Output).Contains("image/bmp");
        await Assert.That(converted.Output).Contains("can't be shown");
    }

    [Test]
    public async Task Convert_UndecodableImage_SaysSo()
    {
        // Arrange
        var result = new CallToolResult { Content = [new ImageContentBlock { Data = "not base64!"u8.ToArray(), MimeType = "image/png" }] };

        // Act
        var converted = McpResultText.Convert(result);

        // Assert
        await Assert.That(converted.Images).IsEmpty();
        await Assert.That(converted.Output).IsEqualTo("[A picture was returned that could not be decoded.]");
    }

    [Test]
    public async Task Convert_TextAndDifferentStructuredContent_AppendsTheJson()
    {
        // Arrange
        var result = new CallToolResult { Content = [new TextContentBlock { Text = "five" }], StructuredContent = JsonSerializer.SerializeToElement(new JsonObject { ["n"] = 5 }) };

        // Act
        var converted = McpResultText.Convert(result);

        // Assert
        await Assert.That(converted.Output).IsEqualTo("five\nStructured result:\n{\"n\":5}");
    }

    [Test]
    public async Task Convert_TextHoldsTheStructuredContent_LeavesItOut()
    {
        // Arrange
        var result = new CallToolResult { Content = [new TextContentBlock { Text = "{ \"n\": 5 }" }], StructuredContent = JsonSerializer.SerializeToElement(new JsonObject { ["n"] = 5 }) };

        // Act
        var converted = McpResultText.Convert(result);

        // Assert
        await Assert.That(converted.Output).IsEqualTo("{ \"n\": 5 }");
    }

    [Test]
    public async Task Convert_NoContentButStructuredContent_UsesTheJson()
    {
        // Arrange
        var result = new CallToolResult { Content = [], StructuredContent = JsonSerializer.SerializeToElement(new JsonObject { ["n"] = 5 }) };

        // Act
        var converted = McpResultText.Convert(result);

        // Assert
        await Assert.That(converted.Output).IsEqualTo("""{"n":5}""");
    }

    [Test]
    [Arguments(false, "The tool returned no output.")]
    [Arguments(true, "The tool failed without saying why.")]
    public async Task Convert_Nothing_SaysSo(bool isError, string expected)
    {
        // Arrange
        var result = new CallToolResult { Content = [], IsError = isError };

        // Act
        var converted = McpResultText.Convert(result);

        // Assert
        await Assert.That(converted.Output).IsEqualTo(expected);
        await Assert.That(converted.IsError).IsEqualTo(isError);
    }
}

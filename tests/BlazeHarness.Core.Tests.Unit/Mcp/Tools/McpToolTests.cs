using BlazeHarness.Core.Mcp;
using BlazeHarness.Core.Mcp.Tools;
using BlazeHarness.Core.Tools;
using System.Text.Json;

namespace BlazeHarness.Core.Tests.Unit.Mcp.Tools;

internal sealed class McpToolTests
{
    private readonly Mock<IMcpConnection> _connectionMock = IMcpConnection.Mock();
    private readonly IMcpConnection _connection;

    public McpToolTests()
    {
        _connection = _connectionMock.Object;
    }

    [Test]
    public async Task Constructor_FillsInTheToolFromTheServersDescription()
    {
        // Arrange
        var info = new McpToolInfo("read", "Reads a thing.", """{"type":"object","properties":{"id":{"type":"string"}}}""", ReadOnlyHint: true, DestructiveHint: false);

        // Act
        var sut = new McpTool("files__read", "files", info, _connection);

        // Assert
        await Assert.That(sut.Name).IsEqualTo("files__read");
        await Assert.That(sut.ServerName).IsEqualTo("files");
        await Assert.That(sut.RemoteName).IsEqualTo("read");
        await Assert.That(sut.Description).IsEqualTo("Reads a thing.");
        await Assert.That(sut.ReadOnlyHint).IsTrue();
        await Assert.That(sut.DestructiveHint).IsFalse();
        await Assert.That(sut.IsReadOnly).IsFalse().Because("a hint from the server is not proof");
        await Assert.That(((ITool)sut).RunsCommands).IsFalse();
        await Assert.That(sut.InputSchema).Contains("\"id\"");
    }

    [Test]
    public async Task TrimDescription_LongText_IsCollapsedAndCapped()
    {
        // Arrange
        var text = "One\n\n  two   " + new string('x', 600);

        // Act
        var trimmed = McpTool.TrimDescription(text);

        // Assert
        await Assert.That(trimmed).StartsWith("One two xxx");
        await Assert.That(trimmed.Length).IsEqualTo(McpTool.MaxDescriptionCharacters);
        await Assert.That(trimmed).EndsWith("…");
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("   \n ")]
    public async Task TrimDescription_Blank_IsEmpty(string? text)
    {
        // Act and assert
        await Assert.That(McpTool.TrimDescription(text)).IsEmpty();
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("not json")]
    [Arguments("[]")]
    [Arguments("5")]
    public async Task NormalizeSchema_MissingOrBroken_IsAnEmptyObjectSchema(string? schema)
    {
        // Act
        var normalized = McpTool.NormalizeSchema(schema);

        // Assert
        await Assert.That(normalized).IsEqualTo("""{"type":"object","properties":{}}""");
    }

    [Test]
    public async Task NormalizeSchema_ObjectWithoutProperties_GetsThem()
    {
        // Act
        var normalized = McpTool.NormalizeSchema("""{"type":"object"}""");

        // Assert
        await Assert.That(JsonElement.Parse(normalized).TryGetProperty("properties", out _)).IsTrue();
    }

    [Test]
    public async Task Summarize_Arguments_ListsThemShortly()
    {
        // Arrange
        var sut = new McpTool("s__t", "s", new McpToolInfo("t", string.Empty, "{}"), _connection);
        using var arguments = JsonDocument.Parse("""{"path":"a.txt","count":3,"text":"line one\nline two"}""");

        // Act
        var summary = sut.Summarize(arguments.RootElement);

        // Assert
        await Assert.That(summary).IsEqualTo("path=a.txt, count=3, text=line one line two");
    }

    [Test]
    public async Task Summarize_LongArguments_AreCut()
    {
        // Arrange
        var sut = new McpTool("s__t", "s", new McpToolInfo("t", string.Empty, "{}"), _connection);
        using var arguments = JsonDocument.Parse("{\"a\":\"" + new string('x', 500) + "\",\"b\":\"" + new string('y', 500) + "\",\"c\":\"" + new string('z', 500) + "\",\"d\":\"" + new string('w', 500) + "\"}");

        // Act
        var summary = sut.Summarize(arguments.RootElement);

        // Assert
        await Assert.That(summary.Length).IsLessThanOrEqualTo(121);
        await Assert.That(summary).Contains("…");
    }

    [Test]
    public async Task Summarize_NotAnObject_IsEmpty()
    {
        // Arrange
        var sut = new McpTool("s__t", "s", new McpToolInfo("t", string.Empty, "{}"), _connection);
        using var arguments = JsonDocument.Parse("[1]");

        // Act and assert
        await Assert.That(sut.Summarize(arguments.RootElement)).IsEmpty();
    }

    [Test]
    public async Task ExecuteAsync_CallsTheServerWithItsOwnNameAndTheArguments(CancellationToken cancellationToken)
    {
        // Arrange
        _connectionMock.CallToolAsync("read", Any<string>(), Any<CancellationToken>()).Returns(ToolResult.Ok("contents"));
        var sut = new McpTool("files__read", "files", new McpToolInfo("read", string.Empty, "{}"), _connection);
        var context = new ToolContext(Path.GetTempPath());

        // Act
        var result = await sut.ExecuteAsync(ToolArguments.Parse("""{"id":"7"}"""), context, cancellationToken);

        // Assert
        await Assert.That(result.Output).IsEqualTo("contents");
        _connectionMock.CallToolAsync("read", """{"id":"7"}""", Any<CancellationToken>()).WasCalled(Times.Once);
    }
}

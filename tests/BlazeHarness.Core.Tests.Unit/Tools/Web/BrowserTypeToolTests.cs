using BlazeHarness.Core.Tools;
using BlazeHarness.Core.Tools.Web;
using BlazeHarness.Core.Web.Browser;
using System.Text.Json;

namespace BlazeHarness.Core.Tests.Unit.Tools.Web;

internal sealed class BrowserTypeToolTests : IDisposable
{
    private const string Chat = "chat1";

    private readonly Mock<IBrowserEngine> _engine = IBrowserEngine.Mock();
    private readonly BrowserTypeTool _sut;

    public BrowserTypeToolTests()
    {
        _sut = new BrowserTypeTool(_engine.Object, Chat);
    }

    public void Dispose()
    {
        _engine.Object.Dispose();
    }

    [Test]
    public async Task Describe_Always_NeedsNoApprovalOfItsOwn()
    {
        // Arrange
        using var arguments = JsonDocument.Parse("""{"ref":"e1","text":"x"}""");

        // Act
        var result = _sut.Describe(arguments.RootElement);

        // Assert
        await Assert.That(result).IsNull();
    }

    [Test]
    [Arguments("""{"ref":"e7","text":"Ada"}""", false)]
    [Arguments("""{"ref":"e7","text":"Ada","submit":true}""", true)]
    public async Task ExecuteAsync_Arguments_PassTextAndSubmitToTheEngine(string json, bool submit, CancellationToken cancellationToken)
    {
        // Arrange
        var view = new BrowserPageView(new Uri("http://localhost:3000/x"), string.Empty, null, "- text: \"Hi Ada\"", false, []);
        _engine.TypeAsync(Chat, "e7", "Ada", submit, Any<CancellationToken>()).Returns(view);

        // Act
        var result = await _sut.ExecuteAsync(ToolArguments.Parse(json), new ToolContext(Path.GetTempPath()), cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(result.Output).Contains("Hi Ada");
    }

    [Test]
    public async Task ExecuteAsync_FieldRefused_ReturnsError(CancellationToken cancellationToken)
    {
        // Arrange
        _engine.TypeAsync(Chat, "e7", "x", false, Any<CancellationToken>()).Throws(new BrowserException("not a field"));

        // Act
        var result = await _sut.ExecuteAsync(ToolArguments.Parse("""{"ref":"e7","text":"x"}"""), new ToolContext(Path.GetTempPath()), cancellationToken);

        // Assert
        await Assert.That(result).IsEqualTo(ToolResult.Error("not a field"));
    }
}

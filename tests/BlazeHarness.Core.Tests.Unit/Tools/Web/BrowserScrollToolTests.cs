using BlazeHarness.Core.Tools;
using BlazeHarness.Core.Tools.Web;
using BlazeHarness.Core.Web.Browser;
using System.Text.Json;

namespace BlazeHarness.Core.Tests.Unit.Tools.Web;

internal sealed class BrowserScrollToolTests : IDisposable
{
    private const string Chat = "chat1";

    private readonly Mock<IBrowserEngine> _engine = IBrowserEngine.Mock();
    private readonly BrowserScrollTool _sut;

    public BrowserScrollToolTests()
    {
        _sut = new BrowserScrollTool(_engine.Object, Chat);
    }

    public void Dispose()
    {
        _engine.Object.Dispose();
    }

    [Test]
    public async Task Describe_Always_NeedsNoApprovalOfItsOwn()
    {
        // Arrange
        using var arguments = JsonDocument.Parse("""{"direction":"down"}""");

        // Act
        var result = _sut.Describe(arguments.RootElement);

        // Assert
        await Assert.That(result).IsNull();
    }

    [Test]
    [Arguments("down", "Down")]
    [Arguments("Up", "Up")]
    [Arguments(" top ", "Top")]
    [Arguments("BOTTOM", "Bottom")]
    public async Task ExecuteAsync_Direction_ScrollsAndRendersThePage(string direction, string expectedName, CancellationToken cancellationToken)
    {
        // Arrange
        var expected = Enum.Parse<BrowserScrollDirection>(expectedName);
        var view = new BrowserPageView(new Uri("http://localhost:3000/x"), "T", null, "- text: \"More items\"", false, []);
        _engine.ScrollAsync(Chat, expected, Any<CancellationToken>()).Returns(view);

        // Act
        var result = await _sut.ExecuteAsync(ToolArguments.Parse($$"""{"direction":"{{direction}}"}"""), new ToolContext(Path.GetTempPath()), cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(result.Output).Contains("More items");
    }

    [Test]
    [Arguments("sideways")]
    [Arguments("7")]
    public async Task ExecuteAsync_UnknownDirection_ReturnsErrorWithoutScrolling(string direction, CancellationToken cancellationToken)
    {
        // Act
        var result = await _sut.ExecuteAsync(ToolArguments.Parse($$"""{"direction":"{{direction}}"}"""), new ToolContext(Path.GetTempPath()), cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        _engine.ScrollAsync(Any<string>(), Any<BrowserScrollDirection>(), Any<CancellationToken>()).WasNeverCalled();
    }

    [Test]
    public async Task ExecuteAsync_NoPageOpen_ReturnsError(CancellationToken cancellationToken)
    {
        // Arrange
        _engine.ScrollAsync(Chat, BrowserScrollDirection.Down, Any<CancellationToken>()).Throws(new BrowserException("no page"));

        // Act
        var result = await _sut.ExecuteAsync(ToolArguments.Parse("""{"direction":"down"}"""), new ToolContext(Path.GetTempPath()), cancellationToken);

        // Assert
        await Assert.That(result).IsEqualTo(ToolResult.Error("no page"));
    }
}

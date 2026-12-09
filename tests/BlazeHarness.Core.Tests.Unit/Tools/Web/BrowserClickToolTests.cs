using BlazeHarness.Core.Tools;
using BlazeHarness.Core.Tools.Web;
using BlazeHarness.Core.Web.Browser;
using System.Text.Json;

namespace BlazeHarness.Core.Tests.Unit.Tools.Web;

internal sealed class BrowserClickToolTests : IDisposable
{
    private const string Chat = "chat1";

    private readonly Mock<IBrowserEngine> _engine = IBrowserEngine.Mock();
    private readonly BrowserClickTool _sut;

    public BrowserClickToolTests()
    {
        _sut = new BrowserClickTool(_engine.Object, Chat);
    }

    public void Dispose()
    {
        _engine.Object.Dispose();
    }

    [Test]
    public async Task Describe_Always_NeedsNoApprovalOfItsOwn()
    {
        // Arrange
        using var arguments = JsonDocument.Parse("""{"ref":"e1"}""");

        // Act
        var result = _sut.Describe(arguments.RootElement);

        // Assert
        await Assert.That(result).IsNull();
    }

    [Test]
    public async Task ExecuteAsync_Ref_ClicksAndRendersThePage(CancellationToken cancellationToken)
    {
        // Arrange
        var view = new BrowserPageView(new Uri("http://localhost:3000/x"), "T", null, "- text: \"Saved\"", false, []);
        _engine.ClickAsync(Chat, "e42", Any<CancellationToken>()).Returns(view);

        // Act
        var result = await _sut.ExecuteAsync(ToolArguments.Parse("""{"ref":"e42"}"""), new ToolContext(Path.GetTempPath()), cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(result.Output).Contains("Saved");
    }

    [Test]
    public async Task ExecuteAsync_ElementGone_ReturnsError(CancellationToken cancellationToken)
    {
        // Arrange
        _engine.ClickAsync(Chat, "e42", Any<CancellationToken>()).Throws(new BrowserException("gone"));

        // Act
        var result = await _sut.ExecuteAsync(ToolArguments.Parse("""{"ref":"e42"}"""), new ToolContext(Path.GetTempPath()), cancellationToken);

        // Assert
        await Assert.That(result).IsEqualTo(ToolResult.Error("gone"));
    }
}

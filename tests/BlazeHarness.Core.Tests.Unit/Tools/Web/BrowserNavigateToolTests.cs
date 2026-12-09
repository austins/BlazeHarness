using BlazeHarness.Core.Tools;
using BlazeHarness.Core.Tools.Web;
using BlazeHarness.Core.Web.Browser;
using System.Text.Json;

namespace BlazeHarness.Core.Tests.Unit.Tools.Web;

internal sealed class BrowserNavigateToolTests : IDisposable
{
    private const string Chat = "chat1";

    private readonly Mock<IBrowserEngine> _engine = IBrowserEngine.Mock();
    private readonly BrowserNavigateTool _sut;

    public BrowserNavigateToolTests()
    {
        _sut = new BrowserNavigateTool(_engine.Object, Chat, 5380);
    }

    public void Dispose()
    {
        _engine.Object.Dispose();
    }

    [Test]
    public async Task Describe_LocalPage_GrantsHostAndPort()
    {
        // Arrange
        using var arguments = JsonDocument.Parse("""{"url":"http://localhost:3000/a"}""");

        // Act
        var result = _sut.Describe(arguments.RootElement);

        // Assert
        await Assert.That(result).IsNotNull();
        await Assert.That(result!.Target).IsEqualTo("localhost");
        await Assert.That(result.GrantKey).IsEqualTo("browser:localhost:3000");
        await Assert.That(result.Reason).Contains("http://localhost:3000/a");
    }

    [Test]
    [Arguments("""{"url":"https://example.com/"}""")]
    [Arguments("""{"url":"http://localhost:5380/"}""")]
    [Arguments("""{"url":"not a url"}""")]
    [Arguments("{}")]
    public async Task Describe_RefusedOrMalformed_ReturnsNull(string json)
    {
        // Arrange
        using var arguments = JsonDocument.Parse(json);

        // Act
        var result = _sut.Describe(arguments.RootElement);

        // Assert
        await Assert.That(result).IsNull();
    }

    [Test]
    public async Task ExecuteAsync_Page_RendersIt(CancellationToken cancellationToken)
    {
        // Arrange
        var view = new BrowserPageView(new Uri("http://localhost:3000/"), "Home", 200, "- heading \"Hi\"", false, ["console error: boom"]);
        _engine.NavigateAsync(Chat, new Uri("http://localhost:3000/"), Any<CancellationToken>()).Returns(view);

        // Act
        var result = await _sut.ExecuteAsync(ToolArguments.Parse("""{"url":"http://localhost:3000/"}"""), new ToolContext(Path.GetTempPath()), cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(result.Output)
            .Contains("URL: http://localhost:3000/ (status 200)")
            .And.Contains("Title: Home")
            .And.Contains("console error: boom")
            .And.Contains("heading \"Hi\"");
    }

    [Test]
    public async Task ExecuteAsync_EngineRefuses_ReturnsErrorWithItsMessage(CancellationToken cancellationToken)
    {
        // Arrange
        _engine.NavigateAsync(Chat, Any<Uri>(), Any<CancellationToken>()).Throws(new BrowserException("nothing is listening"));

        // Act
        var result = await _sut.ExecuteAsync(ToolArguments.Parse("""{"url":"http://localhost:3000/"}"""), new ToolContext(Path.GetTempPath()), cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).IsEqualTo("nothing is listening");
    }

    [Test]
    public async Task ExecuteAsync_BadUrl_ReturnsErrorWithoutCallingEngine(CancellationToken cancellationToken)
    {
        // Act
        var result = await _sut.ExecuteAsync(ToolArguments.Parse("""{"url":"nope"}"""), new ToolContext(Path.GetTempPath()), cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        _engine.NavigateAsync(Any<string>(), Any<Uri>(), Any<CancellationToken>()).WasNeverCalled();
    }
}

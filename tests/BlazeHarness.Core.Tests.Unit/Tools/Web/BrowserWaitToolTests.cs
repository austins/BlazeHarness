using BlazeHarness.Core.Tools;
using BlazeHarness.Core.Tools.Web;
using BlazeHarness.Core.Web.Browser;
using System.Text.Json;

namespace BlazeHarness.Core.Tests.Unit.Tools.Web;

internal sealed class BrowserWaitToolTests : IDisposable
{
    private const string Chat = "chat1";

    private readonly Mock<IBrowserEngine> _engine = IBrowserEngine.Mock();
    private readonly BrowserWaitTool _sut;

    public BrowserWaitToolTests()
    {
        _sut = new BrowserWaitTool(_engine.Object, Chat);
    }

    public void Dispose()
    {
        _engine.Object.Dispose();
    }

    [Test]
    public async Task Describe_Always_NeedsNoApprovalOfItsOwn()
    {
        // Arrange
        using var arguments = JsonDocument.Parse("{}");

        // Act
        var result = _sut.Describe(arguments.RootElement);

        // Assert
        await Assert.That(result).IsNull();
    }

    [Test]
    public async Task ExecuteAsync_NoArguments_WaitsTheDefaultTimeWithoutText(CancellationToken cancellationToken)
    {
        // Arrange
        var view = new BrowserPageView(new Uri("http://localhost:3000/x"), "T", null, "- text: \"Built\"", false, []);
        _engine.WaitAsync(Chat, TimeSpan.FromSeconds(BrowserWaitTool.DefaultSeconds), null, Any<CancellationToken>()).Returns(view);

        // Act
        var result = await _sut.ExecuteAsync(ToolArguments.Parse("{}"), new ToolContext(Path.GetTempPath()), cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(result.Output).Contains("Built");
    }

    [Test]
    public async Task ExecuteAsync_SecondsAndText_PassesBothOn(CancellationToken cancellationToken)
    {
        // Arrange
        var view = new BrowserPageView(new Uri("http://localhost:3000/x"), "T", null, "- text: \"Ready\"", false, []);
        _engine.WaitAsync(Chat, TimeSpan.FromSeconds(12), "Ready", Any<CancellationToken>()).Returns(view);

        // Act
        var result = await _sut.ExecuteAsync(ToolArguments.Parse("""{"seconds":12,"text":"Ready"}"""), new ToolContext(Path.GetTempPath()), cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        _engine.WaitAsync(Chat, TimeSpan.FromSeconds(12), "Ready", Any<CancellationToken>()).WasCalled(Times.Once);
    }

    [Test]
    [Arguments("0")]
    [Arguments("31")]
    public async Task ExecuteAsync_SecondsOutOfRange_Throws(string seconds, CancellationToken cancellationToken)
    {
        // Act
        var act = async () => await _sut.ExecuteAsync(ToolArguments.Parse($$"""{"seconds":{{seconds}}}"""), new ToolContext(Path.GetTempPath()), cancellationToken);

        // Assert
        await Assert.That(act).Throws<ToolArgumentException>();
    }

    [Test]
    public async Task ExecuteAsync_NoPageOpen_ReturnsError(CancellationToken cancellationToken)
    {
        // Arrange
        _engine.WaitAsync(Chat, Any<TimeSpan>(), Any<string?>(), Any<CancellationToken>()).Throws(new BrowserException("no page"));

        // Act
        var result = await _sut.ExecuteAsync(ToolArguments.Parse("{}"), new ToolContext(Path.GetTempPath()), cancellationToken);

        // Assert
        await Assert.That(result).IsEqualTo(ToolResult.Error("no page"));
    }
}

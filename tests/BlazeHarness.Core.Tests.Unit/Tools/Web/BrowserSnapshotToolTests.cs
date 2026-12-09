using BlazeHarness.Core.Tools;
using BlazeHarness.Core.Tools.Web;
using BlazeHarness.Core.Web.Browser;

namespace BlazeHarness.Core.Tests.Unit.Tools.Web;

internal sealed class BrowserSnapshotToolTests : IDisposable
{
    private const string Chat = "chat1";

    private readonly Mock<IBrowserEngine> _engine = IBrowserEngine.Mock();
    private readonly BrowserSnapshotTool _sut;

    public BrowserSnapshotToolTests()
    {
        _sut = new BrowserSnapshotTool(_engine.Object, Chat);
    }

    public void Dispose()
    {
        _engine.Object.Dispose();
    }

    [Test]
    public async Task IsReadOnly_Always_IsTrue()
    {
        // Assert
        await Assert.That(_sut.IsReadOnly).IsTrue();
    }

    [Test]
    public async Task ExecuteAsync_PageOpen_RendersIt(CancellationToken cancellationToken)
    {
        // Arrange
        var view = new BrowserPageView(new Uri("http://localhost:3000/x"), string.Empty, null, "- button \"Save\"", false, []);
        _engine.SnapshotAsync(Chat, Any<CancellationToken>()).Returns(view);

        // Act
        var result = await _sut.ExecuteAsync(ToolArguments.Parse("{}"), new ToolContext(Path.GetTempPath()), cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(result.Output)
            .Contains("URL: http://localhost:3000/x")
            .And.DoesNotContain("status")
            .And.DoesNotContain("Title:")
            .And.Contains("button \"Save\"");
    }

    [Test]
    public async Task ExecuteAsync_NoPage_ReturnsError(CancellationToken cancellationToken)
    {
        // Arrange
        _engine.SnapshotAsync(Chat, Any<CancellationToken>()).Throws(new BrowserException("No page is open."));

        // Act
        var result = await _sut.ExecuteAsync(ToolArguments.Parse("{}"), new ToolContext(Path.GetTempPath()), cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).IsEqualTo("No page is open.");
    }
}

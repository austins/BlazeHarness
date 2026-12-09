using BlazeHarness.Core.Tools.Web;
using BlazeHarness.Core.Web;
using BlazeHarness.Core.Web.Browser;
using BlazeHarness.Tests.Shared;

namespace BlazeHarness.Core.Tests.Unit.Web;

internal sealed class WebServicesTests : IDisposable
{
    private readonly Mock<IBrowserEngine> _engine = IBrowserEngine.Mock();
    private readonly HttpClient _client = new();
    private readonly Mock<ILoggerFactory> _loggers = ILoggerFactory.Mock();

    public void Dispose()
    {
        _client.Dispose();
        _loggers.Object.Dispose();
        _engine.Object.Dispose();
    }

    [Test]
    public async Task ToolsFor_Defaults_IncludesBrowserTools()
    {
        // Arrange
        using var sut = Create();

        // Act
        var names = sut.ToolsFor("c1").Select(t => t.Name).ToList();

        // Assert
        await Assert.That(names).IsEquivalentTo(new[] { "web_search", "web_fetch", BrowserNavigateTool.ToolName, BrowserSnapshotTool.ToolName, BrowserClickTool.ToolName, BrowserTypeTool.ToolName, BrowserScrollTool.ToolName, BrowserWaitTool.ToolName, BrowserScreenshotTool.ToolName, BrowserDownloadTool.ToolName }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task ToolsFor_BrowserOff_LeavesBrowserToolsOut()
    {
        // Arrange
        using var sut = Create(new WebSettings { BrowserEnabled = false });

        // Act
        var names = sut.ToolsFor("c1").Select(t => t.Name).ToList();

        // Assert
        await Assert.That(names).IsEquivalentTo(["web_search", "web_fetch"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task ToolsFor_BrowserNotAllowed_LeavesBrowserToolsOut()
    {
        // Arrange
        using var sut = Create();

        // Act
        var names = sut.ToolsFor("c1", browserAllowed: false).Select(t => t.Name).ToList();

        // Assert
        await Assert.That(names).IsEquivalentTo(["web_search", "web_fetch"], CollectionOrdering.Matching);
    }

    [Test]
    public void CloseBrowser_Chat_ClosesItsBrowserPage()
    {
        // Arrange
        using var sut = Create();

        // Act
        sut.CloseBrowser("c1");

        // Assert
        _engine.Forget("c1").WasCalled(Times.Once);
    }

    [Test]
    public void Forget_Chat_ClosesItsBrowserPage()
    {
        // Arrange
        using var sut = Create();

        // Act
        sut.Forget("c1");

        // Assert
        _engine.Forget("c1").WasCalled(Times.Once);
    }

    [Test]
    public async Task IsBrowserInstalledAsync_Engine_ReportsItsAnswer(CancellationToken cancellationToken)
    {
        // Arrange
        _engine.IsInstalledAsync(Any<CancellationToken>()).Returns(true);
        using var sut = Create();

        // Act
        var result = await sut.IsBrowserInstalledAsync(cancellationToken);

        // Assert
        await Assert.That(result).IsTrue();
    }

    [Test]
    public void Dispose_Always_DisposesEngine()
    {
        // Arrange
        var sut = Create();

        // Act
#pragma warning disable IDISP017 // Disposing explicitly is the behavior under test.
        sut.Dispose();
#pragma warning restore IDISP017

        // Assert
        _engine.Dispose().WasCalled(Times.Once);
    }

    private WebServices Create(WebSettings? settings = null)
    {
        _loggers.CreateLogger(Any<string>()).Returns(Mock.Logger<WebServices>());
        var current = settings ?? new WebSettings();
        return new WebServices(() => current, _client, _loggers.Object, TimeProvider.System, 5380, _engine.Object);
    }
}

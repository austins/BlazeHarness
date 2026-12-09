using BlazeHarness.Core.Tools;
using BlazeHarness.Core.Tools.Web;
using BlazeHarness.Core.Web.Browser;

namespace BlazeHarness.Core.Tests.Integration.Tools.Web;

internal sealed class BrowserDownloadToolTests : IDisposable
{
    private const string Chat = "chat1";

    private readonly TempRoot _root = new();
    private readonly Mock<IBrowserEngine> _engine = IBrowserEngine.Mock();
    private readonly BrowserDownloadTool _sut;

    public BrowserDownloadToolTests()
    {
        _sut = new BrowserDownloadTool(_engine.Object, Chat);
    }

    public void Dispose()
    {
        _root.Dispose();
        _engine.Object.Dispose();
    }

    [Test]
    public async Task ExecuteAsync_Link_AsksTheEngineToSaveInsideTheFolder(CancellationToken cancellationToken)
    {
        // Arrange
        var expected = Path.Combine(_root.Root, "out", "r.txt");
        _engine.DownloadAsync(Chat, "e5", expected, Any<CancellationToken>()).Returns(new BrowserDownload("report.txt", 5));

        // Act
        var result = await Run(new { @ref = "e5", path = "out/r.txt" }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(result.Output).Contains("report.txt").And.Contains("out/r.txt");
    }

    [Test]
    public async Task ExecuteAsync_PathOutsideFolder_ReturnsError(CancellationToken cancellationToken)
    {
        // Act
        var result = await Run(new { @ref = "e5", path = "../r.txt" }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        _engine.DownloadAsync(Any<string>(), Any<string>(), Any<string>(), Any<CancellationToken>()).WasNeverCalled();
    }

    [Test]
    public async Task ExecuteAsync_DownloadFails_ReturnsEngineMessage(CancellationToken cancellationToken)
    {
        // Arrange
        _engine.DownloadAsync(Chat, "e5", Any<string>(), Any<CancellationToken>()).Throws(new BrowserException("Nothing was downloaded."));

        // Act
        var result = await Run(new { @ref = "e5", path = "r.txt" }, cancellationToken);

        // Assert
        await Assert.That(result).IsEqualTo(ToolResult.Error("Nothing was downloaded."));
    }

    private Task<ToolResult> Run(object args, CancellationToken cancellationToken)
    {
        return _sut.ExecuteAsync(TempRoot.Args(args), _root.Context, cancellationToken);
    }
}

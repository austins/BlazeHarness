using BlazeHarness.Core.Attachments;
using BlazeHarness.Core.Permissions;
using BlazeHarness.Core.Tools;
using BlazeHarness.Core.Tools.Web;
using BlazeHarness.Core.Web.Browser;

namespace BlazeHarness.Core.Tests.Integration.Tools.Web;

internal sealed class BrowserScreenshotToolTests : IDisposable
{
    private const string Chat = "chat1";

    private readonly TempRoot _root = new();
    private readonly Mock<IBrowserEngine> _engine = IBrowserEngine.Mock();
    private readonly BrowserScreenshotTool _sut;

    public BrowserScreenshotToolTests()
    {
        _sut = new BrowserScreenshotTool(_engine.Object, Chat);
    }

    public void Dispose()
    {
        _root.Dispose();
        _engine.Object.Dispose();
    }

    [Test]
    public async Task ExecuteAsync_Page_WritesThePngInsideTheFolder(CancellationToken cancellationToken)
    {
        // Arrange
        _engine.ScreenshotAsync(Chat, true, Any<CancellationToken>()).Returns(new byte[] { 1, 2, 3 });

        // Act
        var result = await Run(new { path = "shots/home.png", full_page = true }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(result.Output).Contains("shots/home.png");
        byte[] expected = [1, 2, 3];
        await Assert.That(await File.ReadAllBytesAsync(Path.Combine(_root.Root, "shots", "home.png"), cancellationToken)).IsEquivalentTo(expected, CollectionOrdering.Matching);
        var image = (await Assert.That(result.Images).HasSingleItem()).Content;
        await Assert.That(image.MediaType).IsEqualTo("image/png");
        await Assert.That(image.Data.ToArray()).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    [Test]
    public async Task ExecuteAsync_PictureTooLargeForTheModel_SavesItWithoutAnImage(CancellationToken cancellationToken)
    {
        // Arrange
        _engine.ScreenshotAsync(Chat, true, Any<CancellationToken>()).Returns(new byte[ImageFiles.MaxViewableBytes + 1]);

        // Act
        var result = await Run(new { path = "big.png", full_page = true }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(result.Images).IsEmpty();
        await Assert.That(result.Output).Contains("too large to show you");
        await Assert.That(File.Exists(Path.Combine(_root.Root, "big.png"))).IsTrue();
    }

    [Test]
    public async Task ExecuteAsync_NotPng_ReturnsError(CancellationToken cancellationToken)
    {
        // Act
        var result = await Run(new { path = "home.jpg" }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).Contains(".png");
        _engine.ScreenshotAsync(Any<string>(), Any<bool>(), Any<CancellationToken>()).WasNeverCalled();
    }

    [Test]
    public async Task ExecuteAsync_PathOutsideFolder_ReturnsError(CancellationToken cancellationToken)
    {
        // Act
        var result = await Run(new { path = "../home.png" }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        _engine.ScreenshotAsync(Any<string>(), Any<bool>(), Any<CancellationToken>()).WasNeverCalled();
    }

    [Test]
    public async Task ExecuteAsync_NoPage_ReturnsEngineMessage(CancellationToken cancellationToken)
    {
        // Arrange
        _engine.ScreenshotAsync(Chat, false, Any<CancellationToken>()).Throws(new BrowserException("No page is open."));

        // Act
        var result = await Run(new { path = "home.png" }, cancellationToken);

        // Assert
        await Assert.That(result).IsEqualTo(ToolResult.Error("No page is open."));
    }

    [Test]
    public async Task ExecuteAsync_NoPath_ReturnsImageWithoutWritingFile(CancellationToken cancellationToken)
    {
        // Arrange
        _engine.ScreenshotAsync(Chat, false, Any<CancellationToken>()).Returns(new byte[] { 4, 5, 6 });

        // Act
        var result = await Run(new { }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(Directory.GetFiles(_root.Root)).IsEmpty();
        var image = (await Assert.That(result.Images).HasSingleItem()).Content;
        await Assert.That(image.MediaType).IsEqualTo("image/png");
        byte[] expected = [4, 5, 6];
        await Assert.That(image.Data.ToArray()).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    [Test]
    public async Task ExecuteAsync_NoPathAndTooLarge_ReturnsTextWithoutImage(CancellationToken cancellationToken)
    {
        // Arrange
        _engine.ScreenshotAsync(Chat, true, Any<CancellationToken>()).Returns(new byte[ImageFiles.MaxViewableBytes + 1]);

        // Act
        var result = await Run(new { full_page = true }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(result.Images).IsEmpty();
        await Assert.That(result.Output).Contains("too large");
        await Assert.That(Directory.GetFiles(_root.Root)).IsEmpty();
    }

    [Test]
    public async Task Evaluate_NoPathInReadOnlyChat_IsAllowedWhilePathIsDenied()
    {
        // Arrange
        var permissions = new PermissionEngine { Settings = new PermissionSettings(AccessLevel.ReadOnly, ApprovalMode.AskFirst) };

        // Act
        var withoutPath = permissions.Evaluate(_sut, "{}", _root.Context);
        var withPath = permissions.Evaluate(_sut, """{"path":"shot.png"}""", _root.Context);

        // Assert
        await Assert.That(withoutPath.Verdict).IsEqualTo(PermissionVerdict.Allow);
        await Assert.That(withPath.Verdict).IsEqualTo(PermissionVerdict.Deny);
    }

    private Task<ToolResult> Run(object args, CancellationToken cancellationToken)
    {
        return _sut.ExecuteAsync(TempRoot.Args(args), _root.Context, cancellationToken);
    }
}

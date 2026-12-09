using BlazeHarness.Core.Tools;

namespace BlazeHarness.Core.Tests.Integration.Tools;

internal sealed class ShowImageToolTests : IDisposable
{
    private static readonly byte[] PngBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

    private readonly TempRoot _root = new();
    private readonly ShowImageTool _sut = new();

    public void Dispose()
    {
        _root.Dispose();
    }

    [Test]
    public async Task ExecuteAsync_PngInTheFolder_ConfirmsItIsShown(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write("out/chart.png", PngBytes);

        // Act
        var result = await RunAsync("out/chart.png", cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(result.Output).Contains("out/chart.png").And.Contains("image/png");
    }

    [Test]
    public async Task ExecuteAsync_Svg_IsShown(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write("logo.svg", "<?xml version=\"1.0\"?><svg xmlns=\"http://www.w3.org/2000/svg\"/>");

        // Act
        var result = await RunAsync("logo.svg", cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(result.Output).Contains("image/svg+xml");
    }

    [Test]
    public async Task ExecuteAsync_Avif_IsShown(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write("photo.avif", [0, 0, 0, 0x1C, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'a', (byte)'v', (byte)'i', (byte)'f', 0, 0, 0, 0]);

        // Act
        var result = await RunAsync("photo.avif", cancellationToken);

        // Assert
        await Assert.That(result.Output).Contains("image/avif");
    }

    [Test]
    [Arguments("notes.txt")]
    [Arguments("fake.svg")]
    [Arguments("missing.png")]
    public async Task ExecuteAsync_NotAnImageOrMissing_IsAnError(string path, CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write("notes.txt", "just text");
        _root.Write("fake.svg", "just text, no element");

        // Act
        var result = await RunAsync(path, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
    }

    [Test]
    public async Task ExecuteAsync_PathOutsideTheFolder_IsAnError(CancellationToken cancellationToken)
    {
        // Act
        var result = await RunAsync("../outside.png", cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
    }

    [Test]
    public async Task ExecuteAsync_ImageOverTheSizeCap_IsAnError(CancellationToken cancellationToken)
    {
        // Arrange
        var big = new byte[(10 * 1024 * 1024) + 1];
        PngBytes.CopyTo(big, 0);
        _root.Write("big.png", big);

        // Act
        var result = await RunAsync("big.png", cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).Contains("larger than");
    }

    [Test]
    public async Task Properties_Always_AreReadOnly()
    {
        // Assert
        await Assert.That(_sut.IsReadOnly).IsTrue();
        await Assert.That(_sut.Name).IsEqualTo("show_image");
    }

    private Task<ToolResult> RunAsync(string path, CancellationToken cancellationToken)
    {
        return _sut.ExecuteAsync(TempRoot.Args(new { path }), _root.Context, cancellationToken);
    }
}

using BlazeHarness.Core.Attachments;
using BlazeHarness.Core.Tools;
using BlazeHarness.Core.Tools.Files;
using BlazeHarness.Tests.Shared;

namespace BlazeHarness.Core.Tests.Integration.Tools.Files;

internal sealed class ReadFileToolTests : IDisposable
{
    private readonly TempRoot _root = new();
    private readonly ReadFileTool _sut = new();

    public void Dispose()
    {
        _root.Dispose();
    }

    [Test]
    public async Task ExecuteAsync_SmallFile_ReturnsContentUnchanged(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write("a.txt", "one\ntwo\nthree");

        // Act
        var result = await RunAsync(new { path = "a.txt" }, cancellationToken);

        // Assert
        await Assert.That(result).IsEqualTo(ToolResult.Ok("one\ntwo\nthree"));
    }

    [Test]
    public async Task ExecuteAsync_OffsetAndLimit_ReturnsThatRangeWithAContinueHint(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write("a.txt", string.Join('\n', Enumerable.Range(1, 10).Select(i => "line" + i)));

        // Act
        var result = await RunAsync(new { path = "a.txt", offset = 3, limit = 2 }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(result.Output).IsEqualTo("line3\nline4\n[Showing lines 3-4. Call again with offset=5 to continue.]");
    }

    [Test]
    public async Task ExecuteAsync_RangeReachingTheEnd_ReportsTheRangeWithoutContinueHint(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write("a.txt", "a\nb\nc\nd");

        // Act
        var result = await RunAsync(new { path = "a.txt", offset = 3 }, cancellationToken);

        // Assert
        await Assert.That(result.Output).IsEqualTo("c\nd\n[Showing lines 3-4 of 4.]");
    }

    [Test]
    public async Task ExecuteAsync_FileOverTheDefaultLimit_StopsAndSaysWhere(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write("big.txt", string.Join('\n', Enumerable.Range(1, 2500).Select(i => "x" + i)));

        // Act
        var result = await RunAsync(new { path = "big.txt" }, cancellationToken);

        // Assert
        await Assert.That(result.Output).EndsWith("[Showing lines 1-2000. Call again with offset=2001 to continue.]");
    }

    [Test]
    public async Task ExecuteAsync_ManyLongLines_StaysWithinTheOutputBudget(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write("wide.txt", string.Join('\n', Enumerable.Range(1, 100).Select(_ => new string('w', 1500))));

        // Act
        var result = await RunAsync(new { path = "wide.txt" }, cancellationToken);

        // Assert
        await Assert.That(result.Output.Length).IsLessThan(ToolSet.MaxOutputCharacters);
        await Assert.That(result.Output).Contains("Call again with offset=");
    }

    [Test]
    public async Task ExecuteAsync_VeryLongLine_IsCut(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write("a.txt", new string('z', 5000));

        // Act
        var result = await RunAsync(new { path = "a.txt" }, cancellationToken);

        // Assert
        await Assert.That(result.Output).EndsWith("[line cut]");
        await Assert.That(result.Output.Length).IsLessThan(2100);
    }

    [Test]
    public async Task ExecuteAsync_EmptyFile_SaysSo(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write("empty.txt", string.Empty);

        // Act
        var result = await RunAsync(new { path = "empty.txt" }, cancellationToken);

        // Assert
        await Assert.That(result).IsEqualTo(ToolResult.Ok("[empty.txt is empty.]"));
    }

    [Test]
    public async Task ExecuteAsync_OffsetPastTheEnd_IsAnError(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write("a.txt", "a\nb");

        // Act
        var result = await RunAsync(new { path = "a.txt", offset = 9 }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).Contains("past the end").And.Contains("2 lines");
    }

    [Test]
    public async Task ExecuteAsync_BinaryFile_IsRefused(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write("data.bin", new byte[] { 1, 2, 0, 3 });

        // Act
        var result = await RunAsync(new { path = "data.bin" }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).Contains("binary");
    }

    [Test]
    public async Task ExecuteAsync_PngFile_ReturnsThePicture(CancellationToken cancellationToken)
    {
        // Arrange
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 1, 2, 3];
        _root.Write("shot.png", png);

        // Act
        var result = await RunAsync(new { path = "shot.png" }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(result.Output).Contains("shot.png").And.Contains("image/png");
        var image = (await Assert.That(result.Images).HasSingleItem()).Content;
        await Assert.That(image.MediaType).IsEqualTo("image/png");
        await Assert.That(image.Data.ToArray()).IsEquivalentTo(png, CollectionOrdering.Matching);
    }

    [Test]
    public async Task ExecuteAsync_ImageTooLarge_IsRefused(CancellationToken cancellationToken)
    {
        // Arrange
        var big = new byte[ImageFiles.MaxViewableBytes + 1];
        "GIF89a"u8.CopyTo(big);
        _root.Write("big.gif", big);

        // Act
        var result = await RunAsync(new { path = "big.gif" }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Images).IsEmpty();
        await Assert.That(result.Output).Contains("big.gif");
    }

    [Test]
    public async Task ExecuteAsync_Utf16FileWithBom_IsDecoded(CancellationToken cancellationToken)
    {
        // Arrange
        var path = Path.Combine(_root.Root, "u16.txt");
        await File.WriteAllTextAsync(path, "héllo\nwörld", System.Text.Encoding.Unicode, cancellationToken);

        // Act
        var result = await RunAsync(new { path = "u16.txt" }, cancellationToken);

        // Assert
        await Assert.That(result.Output).IsEqualTo("héllo\nwörld");
    }

    [Test]
    public async Task ExecuteAsync_WindowsLineEndings_AreReturnedAsLines(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write("crlf.txt", "a\r\nb\r\n");

        // Act
        var result = await RunAsync(new { path = "crlf.txt" }, cancellationToken);

        // Assert
        await Assert.That(result.Output).IsEqualTo("a\nb");
    }

    [Test]
    public async Task ExecuteAsync_HugeSingleLine_IsCutInsteadOfBufferedWhole(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write("one-line.txt", new string('x', 3 * 1024 * 1024));

        // Act
        var result = await RunAsync(new { path = "one-line.txt" }, cancellationToken);

        // Assert
        await Assert.That(result.Output).IsEqualTo(new string('x', 2000) + " [line cut]");
    }

    [Test]
    [SkipUnless("Named pipes are a Unix feature.", nameof(TempRoot.CanMakeFifo), typeof(TempRoot))]
    public async Task ExecuteAsync_NamedPipe_IsNotOpened(CancellationToken cancellationToken)
    {
        // Arrange
        _root.MakeFifo("pipe");

        // Act
        var result = await RunAsync(new { path = "pipe" }, cancellationToken).WaitAsync(TestTimeouts.Default, cancellationToken);

        // Assert
        await Assert.That(result).IsEqualTo(ToolResult.Ok("[pipe is empty.]"));
    }

    [Test]
    [Arguments("missing.txt", "does not exist")]
    [Arguments("sub", "is a folder")]
    [Arguments("../x.txt", "outside the working folder")]
    public async Task ExecuteAsync_BadPath_IsAnError(string path, string message, CancellationToken cancellationToken)
    {
        // Arrange
        Directory.CreateDirectory(Path.Combine(_root.Root, "sub"));

        // Act
        var result = await RunAsync(new { path }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).Contains(message);
    }

    private Task<ToolResult> RunAsync(object args, CancellationToken cancellationToken)
    {
        return _sut.ExecuteAsync(TempRoot.Args(args), _root.Context, cancellationToken);
    }
}

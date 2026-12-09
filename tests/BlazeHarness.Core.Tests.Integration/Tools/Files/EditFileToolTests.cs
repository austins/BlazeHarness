using BlazeHarness.Core.Tools;
using BlazeHarness.Core.Tools.Files;
using BlazeHarness.Tests.Shared;

namespace BlazeHarness.Core.Tests.Integration.Tools.Files;

internal sealed class EditFileToolTests : IDisposable
{
    private readonly TempRoot _root = new();
    private readonly EditFileTool _sut = new();

    public void Dispose()
    {
        _root.Dispose();
    }

    [Test]
    public async Task ExecuteAsync_UniqueMatch_ReplacesIt(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write("a.txt", "alpha\nbeta\ngamma\n");

        // Act
        var result = await RunAsync(new { path = "a.txt", old_string = "beta", new_string = "BETA" }, cancellationToken);

        // Assert
        await Assert.That(result).IsEqualTo(ToolResult.Ok("Edited a.txt: replaced 1 occurrence."));
        await Assert.That(_root.Read("a.txt")).IsEqualTo("alpha\nBETA\ngamma\n");
    }

    [Test]
    public async Task ExecuteAsync_MultipleMatchesWithoutReplaceAll_ChangesNothing(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write("a.txt", "x x x");

        // Act
        var result = await RunAsync(new { path = "a.txt", old_string = "x", new_string = "y" }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).Contains("3 times").And.Contains("replace_all");
        await Assert.That(_root.Read("a.txt")).IsEqualTo("x x x");
    }

    [Test]
    public async Task ExecuteAsync_ReplaceAll_ReplacesEveryOccurrence(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write("a.txt", "x x x");

        // Act
        var result = await RunAsync(new { path = "a.txt", old_string = "x", new_string = "yy", replace_all = true }, cancellationToken);

        // Assert
        await Assert.That(result.Output).IsEqualTo("Edited a.txt: replaced 3 occurrences.");
        await Assert.That(_root.Read("a.txt")).IsEqualTo("yy yy yy");
    }

    [Test]
    public async Task ExecuteAsync_NoMatch_IsAnErrorAndChangesNothing(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write("a.txt", "abc");

        // Act
        var result = await RunAsync(new { path = "a.txt", old_string = "zzz", new_string = "y" }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).Contains("not found");
        await Assert.That(_root.Read("a.txt")).IsEqualTo("abc");
    }

    [Test]
    public async Task ExecuteAsync_CrlfFileAndLfOldString_MatchesAndKeepsCrlf(CancellationToken cancellationToken)
    {
        // Arrange
        var path = _root.Write("crlf.txt", "one\r\ntwo\r\nthree\r\n");

        // Act
        var result = await RunAsync(new { path = "crlf.txt", old_string = "one\ntwo", new_string = "1\n2\n2b" }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(await File.ReadAllTextAsync(path, cancellationToken)).IsEqualTo("1\r\n2\r\n2b\r\nthree\r\n");
    }

    [Test]
    public async Task ExecuteAsync_LfFileAndCrlfOldString_StillMatchesAndStaysLf(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write("lf.txt", "one\ntwo\n");

        // Act
        var result = await RunAsync(new { path = "lf.txt", old_string = "one\r\ntwo", new_string = "x" }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(_root.Read("lf.txt")).IsEqualTo("x\n");
    }

    [Test]
    public async Task ExecuteAsync_FileWithBom_KeepsTheBom(CancellationToken cancellationToken)
    {
        // Arrange
        var path = Path.Combine(_root.Root, "bom.txt");
        await File.WriteAllBytesAsync(path, [0xEF, 0xBB, 0xBF, .. "hello"u8.ToArray()], cancellationToken);

        // Act
        await RunAsync(new { path = "bom.txt", old_string = "hello", new_string = "bye" }, cancellationToken);

        // Assert
        byte[] expected = [0xEF, 0xBB, 0xBF, .. "bye"u8];
        await Assert.That(await File.ReadAllBytesAsync(path, cancellationToken)).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    [Test]
    [Arguments("", "x", "empty")]
    [Arguments("same", "same", "the same")]
    public async Task ExecuteAsync_UselessEdit_IsAnError(string oldText, string newText, string message, CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write("a.txt", "same");

        // Act
        var result = await RunAsync(new { path = "a.txt", old_string = oldText, new_string = newText }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).Contains(message);
    }

    [Test]
    public async Task ExecuteAsync_InvalidUtf8_IsRefusedAndLeftAlone(CancellationToken cancellationToken)
    {
        // Arrange
        var path = _root.Write("bad.txt", new byte[] { (byte)'a', 0xC3, 0x28, (byte)'b' });

        // Act
        var result = await RunAsync(new { path = "bad.txt", old_string = "a", new_string = "c" }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).Contains("not valid UTF-8");
        byte[] expected = [(byte)'a', 0xC3, 0x28, (byte)'b'];
        await Assert.That(await File.ReadAllBytesAsync(path, cancellationToken)).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    [Test]
    [Arguments("missing.txt", "does not exist")]
    [Arguments("../x.txt", "outside the working folder")]
    public async Task ExecuteAsync_BadPath_IsAnError(string path, string message, CancellationToken cancellationToken)
    {
        // Act
        var result = await RunAsync(new { path, old_string = "a", new_string = "b" }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).Contains(message);
    }

    [Test]
    public async Task ExecuteAsync_SameTextExceptLineEndings_IsAnError(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write("a.txt", "a\nb\n");

        // Act
        var result = await RunAsync(new { path = "a.txt", old_string = "a\r\nb", new_string = "a\nb" }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).Contains("the same");
    }

    [Test]
    public async Task ExecuteAsync_MixedLineEndings_KeepsTheOtherLinesAsTheyWere(CancellationToken cancellationToken)
    {
        // Arrange
        var path = _root.Write("mixed.txt", "one\r\ntwo\nthree\r\n");

        // Act
        var result = await RunAsync(new { path = "mixed.txt", old_string = "two", new_string = "2" }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(await File.ReadAllTextAsync(path, cancellationToken)).IsEqualTo("one\r\n2\nthree\r\n");
    }

    [Test]
    public async Task ExecuteAsync_FileOverTheSizeLimit_IsRefusedAndLeftAlone(CancellationToken cancellationToken)
    {
        // Arrange
        var path = _root.Write("big.txt", new string('a', (10 * 1024 * 1024) + 1));

        // Act
        var result = await RunAsync(new { path = "big.txt", old_string = "a", new_string = "b" }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).Contains("larger than 10 MiB");
        await Assert.That(new FileInfo(path).Length).IsEqualTo((10 * 1024 * 1024) + 1);
    }

    [Test]
    [SkipUnless("Named pipes are a Unix feature.", nameof(TempRoot.CanMakeFifo), typeof(TempRoot))]
    public async Task ExecuteAsync_NamedPipe_IsRefusedWithoutBlocking(CancellationToken cancellationToken)
    {
        // Arrange
        _root.MakeFifo("pipe");

        // Act
        var result = await RunAsync(new { path = "pipe", old_string = "a", new_string = "b" }, cancellationToken).WaitAsync(TestTimeouts.Default, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).Contains("is empty");
    }

    private Task<ToolResult> RunAsync(object args, CancellationToken cancellationToken)
    {
        return _sut.ExecuteAsync(TempRoot.Args(args), _root.Context, cancellationToken);
    }
}

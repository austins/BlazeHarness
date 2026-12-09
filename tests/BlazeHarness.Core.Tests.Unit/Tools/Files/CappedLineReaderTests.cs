using BlazeHarness.Core.Tools.Files;

namespace BlazeHarness.Core.Tests.Unit.Tools.Files;

internal sealed class CappedLineReaderTests
{
    [Test]
    public async Task ReadLine_MixedLineEndings_SplitsLikeAStreamReader()
    {
        // Arrange
        var sut = new CappedLineReader(new StringReader("a\nb\r\nc\rd\n\ne"), 100);

        // Act
        var lines = ReadAll(sut);

        // Assert
        await Assert.That(lines).IsEquivalentTo(new[] { "a", "b", "c", "d", string.Empty, "e" }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task ReadLine_TrailingLineEnding_DoesNotAddAnEmptyLine()
    {
        // Arrange
        var sut = new CappedLineReader(new StringReader("a\n"), 100);

        // Act
        var lines = ReadAll(sut);

        // Assert
        await Assert.That(lines).IsEquivalentTo(["a"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task ReadLine_EmptyText_ReturnsNull(CancellationToken cancellationToken)
    {
        // Arrange
        var sut = new CappedLineReader(new StringReader(string.Empty), 100);

        // Act
        var line = await sut.ReadLineAsync(cancellationToken);

        // Assert
        await Assert.That(line).IsNull();
    }

    [Test]
    public async Task ReadLine_LineLongerThanTheCap_KeepsTheStartAndCountsWhatWasDropped(CancellationToken cancellationToken)
    {
        // Arrange
        var sut = new CappedLineReader(new StringReader(new string('x', 10_000) + "\nnext\n"), 100);

        // Act
        var first = await sut.ReadLineAsync(cancellationToken);
        var dropped = sut.DroppedCharacters;
        var second = await sut.ReadLineAsync(cancellationToken);

        // Assert
        await Assert.That(first).IsEqualTo(new string('x', 100));
        await Assert.That(dropped).IsEqualTo(9_900);
        await Assert.That(second).IsEqualTo("next");
        await Assert.That(sut.DroppedCharacters).IsEqualTo(0);
    }

    [Test]
    public async Task ReadLine_CarriageReturnAndLineFeedSplitAcrossReads_IsOneLineEnd()
    {
        // Arrange
        var sut = new CappedLineReader(new OneCharacterAtATimeReader("a\r\nb"), 100);

        // Act
        var lines = ReadAll(sut);

        // Assert
        await Assert.That(lines).IsEquivalentTo(["a", "b"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task ReadLineAsync_MixedLineEndingsAndALongLine_MatchesTheSyncReader(CancellationToken cancellationToken)
    {
        // Arrange
        var sut = new CappedLineReader(new StringReader("a\r\n" + new string('y', 5_000) + "\r\nlast"), 10);

        // Act
        var first = await sut.ReadLineAsync(cancellationToken);
        var second = await sut.ReadLineAsync(cancellationToken);
        var secondDropped = sut.DroppedCharacters;
        var third = await sut.ReadLineAsync(cancellationToken);
        var end = await sut.ReadLineAsync(cancellationToken);

        // Assert
        await Assert.That(first).IsEqualTo("a");
        await Assert.That(second).IsEqualTo(new string('y', 10));
        await Assert.That(secondDropped).IsEqualTo(4_990);
        await Assert.That(third).IsEqualTo("last");
        await Assert.That(end).IsNull();
    }

    private static List<string> ReadAll(CappedLineReader reader)
    {
        List<string> lines = [];
        while (reader.ReadLine() is { } line)
        {
            lines.Add(line);
        }

        return lines;
    }

    private sealed class OneCharacterAtATimeReader(string text) : TextReader
    {
        private int _position;

        public override int Read(char[] buffer, int index, int count)
        {
            if (_position >= text.Length)
            {
                return 0;
            }

            buffer[index] = text[_position++];
            return 1;
        }
    }
}

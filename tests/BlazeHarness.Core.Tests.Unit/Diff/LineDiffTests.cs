using BlazeHarness.Core.Diff;

namespace BlazeHarness.Core.Tests.Unit.Diff;

internal sealed class LineDiffTests
{
    [Test]
    public async Task Compare_SameText_ReturnsOnlySharedLines()
    {
        // Act
        var lines = LineDiff.Compare("a\nb", "a\nb");

        // Assert
        await Assert.That(Render(lines)).IsEqualTo(" a| b");
    }

    [Test]
    public async Task Compare_AfterALargerDiff_IsNotAffectedByLeftoverState()
    {
        // Arrange
        LineDiff.Compare("a\nb\nc\nd\ne\nf", "f\ne\nd\nc\nb\na");

        // Act
        var lines = LineDiff.Compare("a\nb\nc", "a\nB\nc");

        // Assert
        await Assert.That(Render(lines)).IsEqualTo(" a|-b|+B| c");
    }

    [Test]
    public async Task Compare_ChangedMiddleLine_MarksOneRemovedAndOneAdded()
    {
        // Act
        var lines = LineDiff.Compare("a\nb\nc", "a\nB\nc");

        // Assert
        await Assert.That(Render(lines)).IsEqualTo(" a|-b|+B| c");
    }

    [Test]
    public async Task Compare_InsertedLines_MarksThemAdded()
    {
        // Act
        var lines = LineDiff.Compare("a\nd", "a\nb\nc\nd");

        // Assert
        await Assert.That(Render(lines)).IsEqualTo(" a|+b|+c| d");
    }

    [Test]
    public async Task Compare_DeletedLines_MarksThemRemoved()
    {
        // Act
        var lines = LineDiff.Compare("a\nb\nc\nd", "a\nd");

        // Assert
        await Assert.That(Render(lines)).IsEqualTo(" a|-b|-c| d");
    }

    [Test]
    public async Task Compare_InterleavedChanges_KeepsTheSharedLinesBetween()
    {
        // Act
        var lines = LineDiff.Compare("a\nx\nb\ny\nc", "a\nb\nz\nc");

        // Assert
        await Assert.That(Render(lines)).IsEqualTo(" a|-x| b|-y|+z| c");
    }

    [Test]
    public async Task Compare_EmptyOldText_MarksEverythingAdded()
    {
        // Act
        var lines = LineDiff.Compare(string.Empty, "a\nb");

        // Assert
        await Assert.That(Render(lines)).IsEqualTo("+a|+b");
    }

    [Test]
    public async Task Compare_EmptyNewText_MarksEverythingRemoved()
    {
        // Act
        var lines = LineDiff.Compare("a\nb", string.Empty);

        // Assert
        await Assert.That(Render(lines)).IsEqualTo("-a|-b");
    }

    [Test]
    public async Task Compare_CrlfAgainstLf_TreatsLinesAsEqual()
    {
        // Act
        var lines = LineDiff.Compare("a\r\nb", "a\nb");

        // Assert
        await Assert.That(Render(lines)).IsEqualTo(" a| b");
    }

    [Test]
    public async Task Compare_VeryLargeChange_FallsBackToRemovedThenAdded()
    {
        // Arrange
        var before = string.Join('\n', Enumerable.Range(0, 2500).Select(i => "old" + i));
        var after = string.Join('\n', Enumerable.Range(0, 2500).Select(i => "new" + i));

        // Act
        var lines = LineDiff.Compare(before, after);

        // Assert
        await Assert.That(lines).Count().IsEqualTo(5000);
        await Assert.That(lines.Take(2500)).All(l => l.Kind == DiffKind.Removed);
        await Assert.That(lines.Skip(2500)).All(l => l.Kind == DiffKind.Added);
    }

    private static string Render(IReadOnlyList<DiffLine> lines)
    {
        return string.Join('|', lines.Select(l => Sign(l.Kind) + l.Text));
    }

    private static string Sign(DiffKind kind)
    {
        return kind switch
        {
            DiffKind.Added => "+",
            DiffKind.Removed => "-",
            _ => " ",
        };
    }
}

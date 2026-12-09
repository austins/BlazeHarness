using BlazeHarness.Core.Diff;
using BlazeHarness.Core.Git;
using BlazeHarness.Web.Services;

namespace BlazeHarness.Web.Tests.Unit.Services;

internal sealed class DiffCommentTests
{
    [Test]
    public async Task ToMessage_AddedLine_QuotesFileLineCodeAndText()
    {
        // Arrange
        var sut = new DiffComment("src/a.cs", [new GitDiffLine(DiffKind.Added, null, 12, "var x = 1;")], "Use a constant.");

        // Act
        var text = sut.ToMessage();

        // Assert
        await Assert.That(text).IsEqualTo("`src/a.cs`, line 12:\n> var x = 1;\n\nUse a constant.");
    }

    [Test]
    public async Task ToMessage_RemovedLine_NumbersTheOldVersion()
    {
        // Arrange
        var sut = new DiffComment("src/b.cs", [new GitDiffLine(DiffKind.Removed, 3, null, "old();")], "Why was this removed?");

        // Act
        var text = sut.ToMessage();

        // Assert
        await Assert.That(text).IsEqualTo("`src/b.cs`, removed line 3:\n> old();\n\nWhy was this removed?");
    }

    [Test]
    public async Task ToMessage_RangeOfOneKind_QuotesEveryLine()
    {
        // Arrange
        var sut = new DiffComment(
            "a.md",
            [new GitDiffLine(DiffKind.Added, null, 15, "## Title"), new GitDiffLine(DiffKind.Added, null, 16, "Text")],
            "Shorter?");

        // Act
        var text = sut.ToMessage();

        // Assert
        await Assert.That(text).IsEqualTo("`a.md`, lines 15–16:\n> ## Title\n> Text\n\nShorter?");
    }

    [Test]
    public async Task ToMessage_MixedRange_MarksEachLineAndNumbersTheNewVersion()
    {
        // Arrange
        var sut = new DiffComment(
            "a.md",
            [
                new GitDiffLine(DiffKind.Same, 23, 29, "---"),
                new GitDiffLine(DiffKind.Removed, 24, null, "Thank you"),
                new GitDiffLine(DiffKind.Added, null, 30, "Thanks"),
            ],
            "Keep it?");

        // Act
        var text = sut.ToMessage();

        // Assert
        await Assert.That(text).IsEqualTo("`a.md`, lines 29–30:\n>   ---\n> - Thank you\n> + Thanks\n\nKeep it?");
    }

    [Test]
    public async Task ToMessage_MoreLinesThanItQuotes_QuotesTheFirstAndKeepsTheWholeRange()
    {
        // Arrange
        var lines = Enumerable.Range(10, DiffComment.MaxQuotedLines + 2)
            .Select(n => new GitDiffLine(DiffKind.Added, null, n, $"line {n}"))
            .ToList();
        var sut = new DiffComment("a.cs", lines, "Split this.");

        // Act
        var text = sut.ToMessage();

        // Assert
        await Assert.That(text).IsEqualTo($"`a.cs`, lines 10–{lines[^1].NewNumber}:\n> line 10\n> line 11\n> line 12\n> …\n\nSplit this.");
    }
}

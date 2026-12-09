using BlazeHarness.Core.Diff;

namespace BlazeHarness.Core.Tests.Unit.Diff;

internal sealed class WordDiffTests
{
    [Test]
    public async Task Compare_SingleWordChanged_MarksThatWordOnBothSides()
    {
        // Act
        var (removed, added) = WordDiff.Compare("let total = count + 1;", "let total = amount + 1;");

        // Assert
        await Assert.That(removed).IsEquivalentTo(new[] { new TextRange(12, 5) }, CollectionOrdering.Matching);
        await Assert.That(added).IsEquivalentTo(new[] { new TextRange(12, 6) }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task Compare_InsertedWord_MarksItOnlyInTheNewText()
    {
        // Act
        var (removed, added) = WordDiff.Compare("call(first, second)", "call(first, middle, second)");

        // Assert
        await Assert.That(removed).IsEmpty();
        await Assert.That(added).IsEquivalentTo(new[] { new TextRange(12, 8) }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task Compare_IdenticalLines_ReturnsNoRanges()
    {
        // Act
        var (removed, added) = WordDiff.Compare("same line", "same line");

        // Assert
        await Assert.That(removed).IsEmpty();
        await Assert.That(added).IsEmpty();
    }

    [Test]
    public async Task Compare_TotallyDifferentLines_ReturnsNoRanges()
    {
        // Act
        var (removed, added) = WordDiff.Compare("alpha beta", "gamma delta");

        // Assert
        await Assert.That(removed).IsEmpty();
        await Assert.That(added).IsEmpty();
    }

    [Test]
    public async Task Compare_EmptyOldText_ReturnsNoRanges()
    {
        // Act
        var (removed, added) = WordDiff.Compare(string.Empty, "something new");

        // Assert
        await Assert.That(removed).IsEmpty();
        await Assert.That(added).IsEmpty();
    }

    [Test]
    public async Task Compare_WhitespaceOnlyChange_MarksTheWhitespace()
    {
        // Act
        var (removed, added) = WordDiff.Compare("if (a  &&  b) { run(); }", "if (a && b) { run(); }");

        // Assert
        await Assert.That(removed).IsEquivalentTo(new[] { new TextRange(5, 2), new TextRange(9, 2) }, CollectionOrdering.Matching);
        await Assert.That(added).IsEquivalentTo(new[] { new TextRange(5, 1), new TextRange(8, 1) }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task Compare_NeighbouringChangedTokens_AreMergedIntoOneRange()
    {
        // Act
        var (removed, added) = WordDiff.Compare("keep one_two() keep keep keep", "keep three_four[] keep keep keep");

        // Assert
        await Assert.That(removed).IsEquivalentTo(new[] { new TextRange(5, 9) }, CollectionOrdering.Matching);
        await Assert.That(added).IsEquivalentTo(new[] { new TextRange(5, 12) }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task Compare_RangesOfSeveralChanges_AreAscendingAndDoNotOverlap()
    {
        // Act
        var (removed, added) = WordDiff.Compare("aaa bbb ccc ddd eee fff ggg hhh", "aaa BBB ccc ddd EEE fff ggg HHH");

        // Assert
        await Assert.That(removed).IsEquivalentTo(new[] { new TextRange(4, 3), new TextRange(16, 3), new TextRange(28, 3) }, CollectionOrdering.Matching);
        await Assert.That(added).IsEquivalentTo(new[] { new TextRange(4, 3), new TextRange(16, 3), new TextRange(28, 3) }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task Compare_MostlyChangedLines_ReturnsNoRanges()
    {
        // Act
        var (removed, added) = WordDiff.Compare("aaaaaa b cccccc", "xxxxxx b yyyyyy");

        // Assert
        await Assert.That(removed).IsEmpty();
        await Assert.That(added).IsEmpty();
    }

    [Test]
    public async Task Compare_TextLongerThanTheLimit_ReturnsNoRanges()
    {
        // Arrange
        var common = new string('x', 2000);

        // Act
        var (removed, added) = WordDiff.Compare(common + " a", common + " b");

        // Assert
        await Assert.That(removed).IsEmpty();
        await Assert.That(added).IsEmpty();
    }

    [Test]
    public async Task Compare_TooManyTokens_ReturnsNoRanges()
    {
        // Arrange
        var oldText = new string('+', 1000) + "x";
        var newText = new string('+', 1000) + "y";

        // Act
        var (removed, added) = WordDiff.Compare(oldText, newText);

        // Assert
        await Assert.That(removed).IsEmpty();
        await Assert.That(added).IsEmpty();
    }

    [Test]
    public async Task Compare_SurrogatePairChanged_KeepsThePairWhole()
    {
        // Act
        var (removed, added) = WordDiff.Compare("say \U0001F600 now please ok", "say \U0001F601 now please ok");

        // Assert
        await Assert.That(removed).IsEquivalentTo(new[] { new TextRange(4, 2) }, CollectionOrdering.Matching);
        await Assert.That(added).IsEquivalentTo(new[] { new TextRange(4, 2) }, CollectionOrdering.Matching);
    }
}

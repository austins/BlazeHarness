using BlazeHarness.Core.Git;

namespace BlazeHarness.Core.Tests.Unit.Git;

internal sealed class GitStatusParserTests
{
    [Test]
    public async Task Parse_MixedEntries_ReadsPathAndBothLetters()
    {
        // Arrange
        var output = " M a.txt\0A  b/c.cs\0AM d.txt\0?? e f.txt\0";

        // Act
        var result = GitStatusParser.Parse(output);

        // Assert
        await Assert.That(result).IsEquivalentTo(
            [
                new GitStatusEntry("a.txt", ' ', 'M'),
                new GitStatusEntry("b/c.cs", 'A', ' '),
                new GitStatusEntry("d.txt", 'A', 'M'),
                new GitStatusEntry("e f.txt", '?', '?'),
            ],
            CollectionOrdering.Matching);
    }

    [Test]
    public async Task Parse_IgnoredAndMalformedEntries_AreSkipped()
    {
        // Act
        var result = GitStatusParser.Parse("!! ignored.log\0xx\0 M ok.txt\0");

        // Assert
        var entry = await Assert.That(result).HasSingleItem();
        await Assert.That(entry.Path).IsEqualTo("ok.txt");
    }

    [Test]
    [Arguments(' ', 'M', false, true, false)]
    [Arguments('M', ' ', true, false, false)]
    [Arguments('M', 'M', true, true, false)]
    [Arguments('?', '?', false, true, false)]
    [Arguments('U', 'U', false, true, true)]
    [Arguments('A', 'A', false, true, true)]
    [Arguments('D', 'D', false, true, true)]
    public async Task Entry_Letters_SetScopeFlags(char index, char workTree, bool staged, bool unstaged, bool conflicted)
    {
        // Act
        var entry = new GitStatusEntry("x", index, workTree);

        // Assert
        await Assert.That(entry.IsStaged).IsEqualTo(staged);
        await Assert.That(entry.IsUnstaged).IsEqualTo(unstaged);
        await Assert.That(entry.IsConflicted).IsEqualTo(conflicted);
    }
}

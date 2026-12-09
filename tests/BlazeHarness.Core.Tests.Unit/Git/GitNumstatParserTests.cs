using BlazeHarness.Core.Git;

namespace BlazeHarness.Core.Tests.Unit.Git;

internal sealed class GitNumstatParserTests
{
    [Test]
    public async Task Parse_TextAndBinaryFiles_ReadsCounts()
    {
        // Act
        var result = GitNumstatParser.Parse("3\t1\tsrc/a.cs\0-\t-\timg.png\0");

        // Assert
        await Assert.That(result["src/a.cs"]).IsEqualTo((3, 1));
        await Assert.That(result["img.png"]).IsEqualTo((null, null));
    }

    [Test]
    public async Task Parse_Empty_ReturnsNothing()
    {
        // Act
        var result = GitNumstatParser.Parse(string.Empty);

        // Assert
        await Assert.That(result).IsEmpty();
    }
}

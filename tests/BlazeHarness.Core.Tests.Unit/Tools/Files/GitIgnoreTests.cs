using BlazeHarness.Core.Tools.Files;

namespace BlazeHarness.Core.Tests.Unit.Tools.Files;

internal sealed class GitIgnoreTests
{
    [Test]
    [Arguments("bin/", "bin", true, true)]
    [Arguments("bin/", "bin", false, null)]
    [Arguments("bin/", "src/bin", true, true)]
    [Arguments("*.log", "a/b/run.log", false, true)]
    [Arguments("/build", "build", true, true)]
    [Arguments("/build", "src/build", true, null)]
    [Arguments("docs/*.md", "docs/a.md", false, true)]
    [Arguments("docs/*.md", "other/docs/a.md", false, null)]
    [Arguments("# comment", "# comment", false, null)]
    [Arguments("\\#file", "#file", false, true)]
    public async Task Check_SingleRule_GivesTheVerdict(string rule, string path, bool isDirectory, bool? expected)
    {
        // Arrange
        var sut = GitIgnore.Parse(rule);

        // Act
        var result = sut.Check(path, isDirectory);

        // Assert
        await Assert.That(result).IsEqualTo(expected);
    }

    [Test]
    public async Task Check_LaterNegation_BringsTheFileBack()
    {
        // Arrange
        var sut = GitIgnore.Parse("*.log\n!keep.log\n");

        // Act
        var ignored = sut.Check("a.log", false);
        var kept = sut.Check("keep.log", false);

        // Assert
        await Assert.That(ignored).IsTrue();
        await Assert.That(kept).IsFalse();
    }

    [Test]
    public async Task Parse_RuleWithAReversedRange_IsSkippedAndTheOthersStillApply()
    {
        // Arrange
        var sut = GitIgnore.Parse("[z-a]x\n*.log\n");

        // Act
        var bad = sut.Check("qx", false);
        var good = sut.Check("a.log", false);

        // Assert
        await Assert.That(bad).IsNull();
        await Assert.That(good).IsTrue();
    }

    [Test]
    public async Task Check_ManyRepeatedDoubleStars_StaysFastAndMatches()
    {
        // Arrange
        var sut = GitIgnore.Parse(string.Concat(Enumerable.Repeat("**/", 40)) + "x.log\n");
        var path = string.Join('/', Enumerable.Repeat("dir", 200)) + "/y.log";

        // Act
        var other = sut.Check(path, false);
        var match = sut.Check(path.Replace("y.log", "x.log", StringComparison.Ordinal), false);

        // Assert
        await Assert.That(other).IsNull();
        await Assert.That(match).IsTrue();
    }

    [Test]
    public async Task Parse_WindowsLineEndingsAndBlankLines_AreHandled()
    {
        // Arrange
        var sut = GitIgnore.Parse("\r\n*.tmp  \r\n\r\n");

        // Act
        var result = sut.Check("x.tmp", false);

        // Assert
        await Assert.That(result).IsTrue();
    }
}

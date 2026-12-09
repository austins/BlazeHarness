using BlazeHarness.Core.Tools.Files;

namespace BlazeHarness.Core.Tests.Unit.Tools.Files;

internal sealed class GlobTests
{
    [Test]
    [Arguments("*.cs", "Program.cs", true)]
    [Arguments("*.cs", "src/app/Program.cs", true)]
    [Arguments("*.cs", "Program.csproj", false)]
    [Arguments("src/*.cs", "src/Program.cs", true)]
    [Arguments("src/*.cs", "src/app/Program.cs", false)]
    [Arguments("src/**/*.cs", "src/Program.cs", true)]
    [Arguments("src/**/*.cs", "src/a/b/Program.cs", true)]
    [Arguments("src/**", "src/a/b.txt", true)]
    [Arguments("**/test", "a/b/test", true)]
    [Arguments("file?.txt", "file1.txt", true)]
    [Arguments("file?.txt", "file12.txt", false)]
    [Arguments("[ab].txt", "a.txt", true)]
    [Arguments("[!ab].txt", "a.txt", false)]
    [Arguments("[!ab].txt", "c.txt", true)]
    [Arguments("a+b.txt", "a+b.txt", true)]
    [Arguments("./src/*.cs", "src/Program.cs", true)]
    public async Task ForTool_Pattern_MatchesAsExpected(string pattern, string path, bool expected)
    {
        // Act
        var result = Glob.ForTool(pattern).IsMatch(path);

        // Assert
        await Assert.That(result).IsEqualTo(expected);
    }

    [Test]
    public async Task ForTool_UnclosedSet_MatchesTheBracketLiterally()
    {
        // Act
        var result = Glob.ForTool("a[b").IsMatch("a[b");

        // Assert
        await Assert.That(result).IsTrue();
    }
}

using McpToolNames = BlazeHarness.Core.Mcp.Tools.McpToolNames;

namespace BlazeHarness.Core.Tests.Unit.Mcp.Tools;

internal sealed class McpToolNamesTests
{
    [Test]
    public async Task Build_ServerAndTool_JoinsThemWithTheSeparator()
    {
        // Act
        var name = McpToolNames.Build("files", "read", new HashSet<string>());

        // Assert
        await Assert.That(name).IsEqualTo("files__read");
    }

    [Test]
    [Arguments("search docs", "^files__search_docs_[0-9A-F]{6}$")]
    [Arguments("a.b/c", "^files__a_b_c_[0-9A-F]{6}$")]
    [Arguments("naïve", "^files__na_ve_[0-9A-F]{6}$")]
    public async Task Build_UnsafeCharacters_AreReplacedAndHashed(string tool, string expected)
    {
        // Act
        var name = McpToolNames.Build("files", tool, new HashSet<string>());

        // Assert
        await Assert.That(name).Matches(expected);
    }

    [Test]
    public async Task Build_TooLong_IsShortenedWithAHashAndStaysUnique()
    {
        // Arrange
        var taken = new HashSet<string>();
        var first = new string('a', 80) + "1";
        var second = new string('a', 80) + "2";

        // Act
        var one = McpToolNames.Build("files", first, taken);
        var two = McpToolNames.Build("files", second, taken);

        // Assert
        await Assert.That(one.Length).IsEqualTo(McpToolNames.MaxLength);
        await Assert.That(two.Length).IsEqualTo(McpToolNames.MaxLength);
        await Assert.That(one).IsNotEqualTo(two);
        await Assert.That(one).Matches("^[A-Za-z0-9_-]+$");
    }

    [Test]
    public async Task Build_SameNameAfterCleaning_IsDistinctWhateverTheOrder()
    {
        // Act
        var forward = new HashSet<string>();
        var one = McpToolNames.Build("files", "a b", forward);
        var two = McpToolNames.Build("files", "a.b", forward);
        var backward = new HashSet<string>();
        var twoAgain = McpToolNames.Build("files", "a.b", backward);
        var oneAgain = McpToolNames.Build("files", "a b", backward);

        // Assert
        await Assert.That(one).IsNotEqualTo(two);
        await Assert.That(oneAgain).IsEqualTo(one);
        await Assert.That(twoAgain).IsEqualTo(two);
    }

    [Test]
    public async Task Build_NameThatNeedsNoCleaning_IsKeptAsItIs()
    {
        // Act
        var name = McpToolNames.Build("files", "a_b", new HashSet<string>());

        // Assert
        await Assert.That(name).IsEqualTo("files__a_b");
    }

    [Test]
    public async Task Build_LongNameWithAServerAtTheLimit_KeepsTheSeparator()
    {
        // Arrange
        var server = new string('s', McpToolNames.MaxServerLength);

        // Act
        var name = McpToolNames.Build(server, new string('t', 100), new HashSet<string>());

        // Assert
        await Assert.That(McpToolNames.TrySplit(name, out var found, out _)).IsTrue();
        await Assert.That(found).IsEqualTo(server);
    }

    [Test]
    public async Task Build_SuffixOnALongName_StaysWithinTheLimit()
    {
        // Arrange
        var taken = new HashSet<string>();
        var tool = new string('x', 100);
        McpToolNames.Build("files", tool, taken);

        // Act
        var again = McpToolNames.Build("files", tool, taken);

        // Assert
        await Assert.That(again.Length).IsLessThanOrEqualTo(McpToolNames.MaxLength);
        await Assert.That(taken).Count().IsEqualTo(2);
    }

    [Test]
    [Arguments("files__read", "files", "read")]
    [Arguments("files__read__more", "files", "read__more")]
    [Arguments("my_server__x", "my_server", "x")]
    [Arguments("files___x", "files", "_x")]
    public async Task TrySplit_NamespacedName_FindsTheServer(string name, string server, string tool)
    {
        // Act
        var split = McpToolNames.TrySplit(name, out var foundServer, out var foundTool);

        // Assert
        await Assert.That(split).IsTrue();
        await Assert.That(foundServer).IsEqualTo(server);
        await Assert.That(foundTool).IsEqualTo(tool);
    }

    [Test]
    [Arguments("read_file")]
    [Arguments("__x")]
    [Arguments("files__")]
    [Arguments("")]
    public async Task TrySplit_BuiltInName_HasNoServer(string name)
    {
        // Act
        var split = McpToolNames.TrySplit(name, out var server, out var tool);

        // Assert
        await Assert.That(split).IsFalse();
        await Assert.That(server).IsEmpty();
        await Assert.That(tool).IsEqualTo(name);
    }
}

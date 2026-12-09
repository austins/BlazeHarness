using BlazeHarness.Core.Mcp.Tools;

namespace BlazeHarness.Core.Tests.Unit.Mcp.Tools;

internal sealed class McpToolPatternsTests
{
    [Test]
    [Arguments("*", "anything", true)]
    [Arguments("get_*", "get_thread", true)]
    [Arguments("get_*", "set_thread", false)]
    [Arguments("ping", "ping", true)]
    [Arguments("ping", "pings", false)]
    [Arguments("PING", "ping", false)]
    public async Task Matches_OnePattern_FollowsTheWildcardRules(string pattern, string tool, bool expected)
    {
        // Act
        var matches = McpToolPatterns.Matches([pattern], tool);

        // Assert
        await Assert.That(matches).IsEqualTo(expected);
    }

    [Test]
    public async Task Matches_NoPatterns_MatchesNothing()
    {
        // Act
        var matches = McpToolPatterns.Matches([], "ping");

        // Assert
        await Assert.That(matches).IsFalse();
    }
}

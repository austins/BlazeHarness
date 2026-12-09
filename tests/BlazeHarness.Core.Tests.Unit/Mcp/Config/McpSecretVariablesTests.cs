using BlazeHarness.Core.Mcp;
using McpSecretVariables = BlazeHarness.Core.Mcp.Config.McpSecretVariables;

namespace BlazeHarness.Core.Tests.Unit.Mcp.Config;

internal sealed class McpSecretVariablesTests
{
    [Test]
    [Arguments("github", "token", "MCP_GITHUB_TOKEN")]
    [Arguments("my-server", "api.key", "MCP_MY_SERVER_API_KEY")]
    public async Task NameFor_ServerAndKey_GivesAnUppercaseVariable(string server, string key, string expected)
    {
        // Act
        var name = McpSecretVariables.NameFor(server, key);

        // Assert
        await Assert.That(name).IsEqualTo(expected);
    }

    [Test]
    [Arguments("${MCP_A_B}", true, "MCP_A_B")]
    [Arguments("${OTHER}", false, "")]
    [Arguments("Bearer ${MCP_A_B}", false, "")]
    [Arguments("${MCP_A_B:-x}", false, "")]
    [Arguments(null, false, "")]
    public async Task TryParseReference_Value_AcceptsOnlyAWholeSecretReference(string? value, bool expected, string variable)
    {
        // Act
        var parsed = McpSecretVariables.TryParseReference(value, out var found);

        // Assert
        await Assert.That(parsed).IsEqualTo(expected);
        await Assert.That(found).IsEqualTo(variable);
    }

    [Test]
    public async Task Referenced_Server_ReturnsOnlyItsOwnVariables()
    {
        // Arrange
        var server = new McpServerConfig(
            "a",
            McpTransport.Stdio,
            "x",
            [],
            new Dictionary<string, string> { ["TOKEN"] = "${MCP_A_TOKEN}", ["STEAL"] = "${MCP_B_TOKEN}", ["PLAIN"] = "v" },
            null,
            null,
            new Dictionary<string, string> { ["Key"] = "${MCP_A_KEY}" },
            false);

        // Act
        var variables = McpSecretVariables.Referenced(server);

        // Assert
        await Assert.That(variables).IsEquivalentTo(["MCP_A_TOKEN", "MCP_A_KEY"]);
    }
}

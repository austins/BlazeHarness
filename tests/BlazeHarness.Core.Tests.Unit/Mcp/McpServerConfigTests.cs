using McpConfigParser = BlazeHarness.Core.Mcp.Config.McpConfigParser;

namespace BlazeHarness.Core.Tests.Unit.Mcp;

internal sealed class McpServerConfigTests
{
    [Test]
    public async Task TryExpand_ReplacesEveryFieldThatCanHoldAReference()
    {
        // Arrange
        var parsed = McpConfigParser.Parse("""
            {"mcpServers": {
              "s": {"command": "${BIN}", "args": ["--root", "${ROOT}"], "env": {"KEY": "${SECRET}"}, "cwd": "${ROOT}/w"},
              "r": {"url": "${HOST}/mcp", "headers": {"Authorization": "Bearer ${SECRET}"}}
            }}
            """);
        var values = new Dictionary<string, string> { ["BIN"] = "tool", ["ROOT"] = "/r", ["SECRET"] = "s3", ["HOST"] = "https://h.test" };

        // Act
        var stdio = parsed.Servers[0].TryExpand(values.GetValueOrDefault, out var local, out var localError);
        var remote = parsed.Servers[1].TryExpand(values.GetValueOrDefault, out var web, out var webError);

        // Assert
        await Assert.That(stdio).IsTrue().Because(localError ?? string.Empty);
        await Assert.That(local.Command).IsEqualTo("tool");
        await Assert.That(local.Args).IsEquivalentTo(["--root", "/r"], CollectionOrdering.Matching);
        await Assert.That(local.Env["KEY"]).IsEqualTo("s3");
        await Assert.That(local.Cwd).IsEqualTo("/r/w");
        await Assert.That(remote).IsTrue().Because(webError ?? string.Empty);
        await Assert.That(web.Url).IsEqualTo("https://h.test/mcp");
        await Assert.That(web.Headers["Authorization"]).IsEqualTo("Bearer s3");
    }

    [Test]
    public async Task TryExpand_AVariableIsMissing_FailsAndNamesIt()
    {
        // Arrange
        var server = McpConfigParser.Parse("""{"mcpServers": {"s": {"command": "x", "env": {"K": "${NOPE}"}}}}""").Servers.Single();

        // Act
        var ok = server.TryExpand(_ => null, out var expanded, out var error);

        // Assert
        await Assert.That(ok).IsFalse();
        await Assert.That(error).Contains("NOPE");
        await Assert.That(expanded).IsSameReferenceAs(server);
    }

    [Test]
    [Arguments("own", false)]
    [Arguments("old_x", true)]
    [Arguments("pinned", true)]
    [Arguments("other", false)]
    public async Task IsExcludedByPattern_OnlyAWildcardCounts_NotTheToolsOwnName(string tool, bool expected)
    {
        // Arrange
        var server = McpConfigParser.Parse("""{"mcpServers": {"s": {"command": "x", "excludeTools": ["own", "old_*", "pinned", "pin*"]}}}""").Servers.Single();

        // Act
        var result = server.IsExcludedByPattern(tool);

        // Assert
        await Assert.That(result).IsEqualTo(expected);
    }

    [Test]
    public async Task TryExpand_DoesNotChangeTheOriginal()
    {
        // Arrange
        var server = McpConfigParser.Parse("""{"mcpServers": {"s": {"command": "${BIN}"}}}""").Servers.Single();

        // Act
        server.TryExpand(_ => "x", out var expanded, out _);

        // Assert
        await Assert.That(server.Command).IsEqualTo("${BIN}");
        await Assert.That(expanded.Command).IsEqualTo("x");
    }
}

using BlazeHarness.Core.Mcp;
using BlazeHarness.Core.Mcp.Config;
using System.Text.Json.Nodes;
using McpConfigParser = BlazeHarness.Core.Mcp.Config.McpConfigParser;

namespace BlazeHarness.Core.Tests.Unit.Mcp.Config;

internal sealed class McpConfigEditorTests
{
    private const string Original = """
        {"note": "keep", "mcpServers": {"a": {"command": "x", "extra": {"deep": [1, 2]}, "disabled": true}, "b": {"url": "https://x.test", "x-other": 3}}}
        """;

    [Test]
    public async Task SetDisabled_False_RemovesTheFieldAndKeepsEverythingElse()
    {
        // Act
        var text = McpConfigEditor.SetDisabled(Original, "a", disabled: false);

        // Assert
        var root = JsonNode.Parse(text!)!;
        await Assert.That(root["note"]!.GetValue<string>()).IsEqualTo("keep");
        await Assert.That(root["mcpServers"]!["a"]!.AsObject().ContainsKey("disabled")).IsFalse();
        await Assert.That(root["mcpServers"]!["a"]!["extra"]!["deep"]!.ToJsonString()).IsEqualTo("[1,2]");
        await Assert.That(root["mcpServers"]!["b"]!["x-other"]!.GetValue<int>()).IsEqualTo(3);
        await Assert.That(McpConfigParser.Parse(text!).Servers.Select(s => s.Disabled)).IsEquivalentTo([false, false], CollectionOrdering.Matching);
    }

    [Test]
    public async Task SetDisabled_True_AddsTheField()
    {
        // Act
        var text = McpConfigEditor.SetDisabled(Original, "b", disabled: true);

        // Assert
        await Assert.That(McpConfigParser.Parse(text!).Servers.Select(s => s.Disabled)).IsEquivalentTo([true, true], CollectionOrdering.Matching);
    }

    [Test]
    public async Task SetDisabled_KeepsTheOrderOfServersAndFields()
    {
        // Act
        var text = McpConfigEditor.SetDisabled(Original, "b", disabled: true)!;

        // Assert
        await Assert.That(text.IndexOf("\"note\"", StringComparison.Ordinal)).IsLessThan(text.IndexOf("\"mcpServers\"", StringComparison.Ordinal));
        await Assert.That(text.IndexOf("\"a\"", StringComparison.Ordinal)).IsLessThan(text.IndexOf("\"b\"", StringComparison.Ordinal));
    }

    [Test]
    public async Task SetDisabled_TheServersKey_IsEditedInPlace()
    {
        // Act
        var text = McpConfigEditor.SetDisabled("""{"servers": {"a": {"command": "x"}}}""", "a", disabled: true);

        // Assert
        await Assert.That(text).Contains("\"servers\"");
        await Assert.That(text).DoesNotContain("mcpServers");
    }

    [Test]
    [Arguments("{", "a")]
    [Arguments("[]", "a")]
    [Arguments("""{"mcpServers": {"a": {}}}""", "missing")]
    [Arguments("""{"mcpServers": {"a": 1}}""", "a")]
    [Arguments("{}", "a")]
    public async Task SetDisabled_NothingToChange_ReturnsNull(string json, string server)
    {
        // Act
        var text = McpConfigEditor.SetDisabled(json, server, disabled: true);

        // Assert
        await Assert.That(text).IsNull();
    }

    [Test]
    public async Task SetToolExcluded_True_AddsTheNameAndKeepsTheRest()
    {
        // Arrange
        const string json = """{"note": "keep", "mcpServers": {"a": {"command": "x", "excludeTools": ["old_*"], "extra": 1}}}""";

        // Act
        var text = McpConfigEditor.SetToolExcluded(json, "a", "get_thread", excluded: true);

        // Assert
        var root = JsonNode.Parse(text!)!;
        await Assert.That(root["note"]!.GetValue<string>()).IsEqualTo("keep");
        await Assert.That(root["mcpServers"]!["a"]!["extra"]!.GetValue<int>()).IsEqualTo(1);
        await Assert.That(McpConfigParser.Parse(text!).Servers.Single().ExcludeTools).IsEquivalentTo(["old_*", "get_thread"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task SetToolExcluded_AlreadyExcluded_DoesNotListItTwice()
    {
        // Arrange
        const string json = """{"mcpServers": {"a": {"command": "x", "excludeTools": ["get_thread"]}}}""";

        // Act
        var text = McpConfigEditor.SetToolExcluded(json, "a", "get_thread", excluded: true);

        // Assert
        await Assert.That(McpConfigParser.Parse(text!).Servers.Single().ExcludeTools).IsEquivalentTo(["get_thread"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task SetToolExcluded_False_RemovesOnlyTheExactNameAndDropsAnEmptyList()
    {
        // Arrange
        const string json = """{"mcpServers": {"a": {"command": "x", "excludeTools": ["get_thread", "old_*"]}, "b": {"command": "y", "excludeTools": ["get_thread"]}}}""";

        // Act
        var kept = McpConfigEditor.SetToolExcluded(json, "a", "get_thread", excluded: false);
        var emptied = McpConfigEditor.SetToolExcluded(json, "b", "get_thread", excluded: false);

        // Assert
        await Assert.That(McpConfigParser.Parse(kept!).Servers[0].ExcludeTools).IsEquivalentTo(["old_*"], CollectionOrdering.Matching);
        await Assert.That(JsonNode.Parse(emptied!)!["mcpServers"]!["b"]!.AsObject().ContainsKey("excludeTools")).IsFalse();
    }

    [Test]
    [Arguments("{", "a")]
    [Arguments("[]", "a")]
    [Arguments("""{"mcpServers": {"a": {}}}""", "missing")]
    [Arguments("""{"mcpServers": {"a": {"excludeTools": "get_thread"}}}""", "a")]
    [Arguments("""{"mcpServers": {"a": {"excludeTools": [1]}}}""", "a")]
    public async Task SetToolExcluded_NothingToChange_ReturnsNull(string json, string server)
    {
        // Act
        var text = McpConfigEditor.SetToolExcluded(json, server, "get_thread", excluded: true);

        // Assert
        await Assert.That(text).IsNull();
    }

    [Test]
    public async Task Upsert_NewServer_IsAddedAndTheRestIsKept()
    {
        // Arrange
        var server = new McpServerConfig("c", McpTransport.Stdio, "npx", ["-y", "pkg"], new Dictionary<string, string> { ["K"] = "v" }, "/work", null, new Dictionary<string, string>(), false);

        // Act
        var result = McpConfigEditor.Upsert(Original, server);

        // Assert
        await Assert.That(result.Error).IsNull();
        await Assert.That(result.Added).IsEquivalentTo(["c"], CollectionOrdering.Matching);
        await Assert.That(result.Replaced).IsEmpty();
        var root = JsonNode.Parse(result.Text!)!;
        await Assert.That(root["note"]!.GetValue<string>()).IsEqualTo("keep");
        await Assert.That(root["mcpServers"]!["a"]!["extra"]!["deep"]!.ToJsonString()).IsEqualTo("[1,2]");
        var servers = McpConfigParser.Parse(result.Text!).Servers;
        await Assert.That(servers.Select(s => s.Name)).IsEquivalentTo(["a", "b", "c"], CollectionOrdering.Matching);
        var c = servers[2];
        await Assert.That(c.Command).IsEqualTo("npx");
        await Assert.That(c.Cwd).IsEqualTo("/work");
        await Assert.That(c.Args).IsEquivalentTo(["-y", "pkg"], CollectionOrdering.Matching);
        await Assert.That(c.Env["K"]).IsEqualTo("v");
    }

    [Test]
    public async Task Upsert_ExistingServer_KeepsUnknownFieldsAndDisabled()
    {
        // Arrange
        var server = new McpServerConfig("a", McpTransport.Stdio, "other", [], new Dictionary<string, string>(), null, null, new Dictionary<string, string>(), false);

        // Act
        var result = McpConfigEditor.Upsert(Original, server);

        // Assert
        await Assert.That(result.Replaced).IsEquivalentTo(["a"], CollectionOrdering.Matching);
        await Assert.That(result.Added).IsEmpty();
        var a = JsonNode.Parse(result.Text!)!["mcpServers"]!["a"]!.AsObject();
        await Assert.That(a["command"]!.GetValue<string>()).IsEqualTo("other");
        await Assert.That(a["extra"]!["deep"]!.ToJsonString()).IsEqualTo("[1,2]");
        await Assert.That(a["disabled"]!.GetValue<bool>()).IsTrue();
    }

    [Test]
    public async Task Upsert_SwitchingToARemoteServer_DropsTheLocalFields()
    {
        // Arrange
        var server = new McpServerConfig("a", McpTransport.Sse, null, [], new Dictionary<string, string>(), null, "https://x.test/sse", new Dictionary<string, string> { ["Authorization"] = "Bearer x" }, false);

        // Act
        var result = McpConfigEditor.Upsert(Original, server);

        // Assert
        var a = JsonNode.Parse(result.Text!)!["mcpServers"]!["a"]!.AsObject();
        await Assert.That(a.ContainsKey("command")).IsFalse();
        await Assert.That(a["type"]!.GetValue<string>()).IsEqualTo("sse");
        var parsed = McpConfigParser.Parse(result.Text!).Servers.Single(s => s.Name == "a");
        await Assert.That(parsed.Transport).IsEqualTo(McpTransport.Sse);
        await Assert.That(parsed.Headers["Authorization"]).IsEqualTo("Bearer x");
    }

    [Test]
    public async Task Upsert_FileWithoutAServerMap_CreatesOne()
    {
        // Arrange
        var server = new McpServerConfig("c", McpTransport.Http, null, [], new Dictionary<string, string>(), null, "https://x.test", new Dictionary<string, string>(), false);

        // Act
        var result = McpConfigEditor.Upsert("""{"note": 1}""", server);

        // Assert
        await Assert.That(JsonNode.Parse(result.Text!)!["mcpServers"]!["c"]).IsNotNull();
        await Assert.That(JsonNode.Parse(result.Text!)!["note"]!.GetValue<int>()).IsEqualTo(1);
    }

    [Test]
    public async Task Upsert_FileThatIsNotJson_ReportsAnErrorInsteadOfOverwritingIt()
    {
        // Arrange
        var server = new McpServerConfig("c", McpTransport.Stdio, "y", [], new Dictionary<string, string>(), null, null, new Dictionary<string, string>(), false);

        // Act
        var result = McpConfigEditor.Upsert("{ broken", server);

        // Assert
        await Assert.That(result.Text).IsNull();
        await Assert.That(result.Error).Contains("Fix the file first");
    }

    [Test]
    public async Task Remove_ExistingServer_TakesItOutAndKeepsTheRest()
    {
        // Act
        var text = McpConfigEditor.Remove(Original, "a");

        // Assert
        await Assert.That(McpConfigParser.Parse(text!).Servers.Select(s => s.Name)).IsEquivalentTo(["b"], CollectionOrdering.Matching);
        await Assert.That(JsonNode.Parse(text!)!["note"]!.GetValue<string>()).IsEqualTo("keep");
    }

    [Test]
    [Arguments("{ broken", "a")]
    [Arguments("""{"mcpServers": {"a": {"command": "x"}}}""", "missing")]
    public async Task Remove_NoSuchServerOrBadFile_ReturnsNull(string json, string server)
    {
        // Act
        var text = McpConfigEditor.Remove(json, server);

        // Assert
        await Assert.That(text).IsNull();
    }

    [Test]
    public async Task Format_ValidJson_IndentsItAndKeepsTheContent()
    {
        // Act
        var text = McpConfigEditor.Format("""{"mcpServers":{"a":{"command":"x","args":["1"]}}}""");

        // Assert
        await Assert.That(text).Contains("\n");
        await Assert.That(text).Contains("  \"mcpServers\"");
        await Assert.That(JsonNode.DeepEquals(JsonNode.Parse(text!), JsonNode.Parse("""{"mcpServers":{"a":{"command":"x","args":["1"]}}}"""))).IsTrue();
    }

    [Test]
    [Arguments("")]
    [Arguments("   ")]
    [Arguments("{")]
    [Arguments("""{"a": 1,}""")]
    public async Task Format_BlankOrInvalid_ReturnsNull(string json)
    {
        // Act
        var text = McpConfigEditor.Format(json);

        // Assert
        await Assert.That(text).IsNull();
    }

    [Test]
    [Arguments(new string[0], false)]
    [Arguments(new[] { "*" }, true)]
    [Arguments(new[] { "get_*", "ping" }, true)]
    public async Task Upsert_AlwaysLoad_IsWrittenAndReadBack(string[] patterns, bool written)
    {
        // Arrange
        var server = new McpServerConfig("c", McpTransport.Stdio, "npx", [], new Dictionary<string, string>(), null, null, new Dictionary<string, string>(), false) { AlwaysLoad = patterns };

        // Act
        var result = McpConfigEditor.Upsert(Original, server);

        // Assert
        var entry = JsonNode.Parse(result.Text!)!["mcpServers"]!["c"]!.AsObject();
        await Assert.That(entry.ContainsKey("alwaysLoad")).IsEqualTo(written);
        await Assert.That(McpConfigParser.Parse(result.Text!).Servers.Single(s => s.Name == "c").AlwaysLoad).IsEquivalentTo(patterns, CollectionOrdering.Matching);
    }

    [Test]
    public async Task Upsert_NoPatterns_RemovesAnEarlierAlwaysLoad()
    {
        // Arrange
        const string before = """{"mcpServers": {"a": {"command": "x", "alwaysLoad": true}}}""";
        var server = new McpServerConfig("a", McpTransport.Stdio, "x", [], new Dictionary<string, string>(), null, null, new Dictionary<string, string>(), false);

        // Act
        var result = McpConfigEditor.Upsert(before, server);

        // Assert
        await Assert.That(result.Text).DoesNotContain("alwaysLoad");
    }
}

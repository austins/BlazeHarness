using BlazeHarness.Core.Mcp;
using McpConfigParser = BlazeHarness.Core.Mcp.Config.McpConfigParser;

namespace BlazeHarness.Core.Tests.Unit.Mcp.Config;

internal sealed class McpConfigParserTests
{
    [Test]
    public async Task Parse_StdioServer_ReadsEveryField()
    {
        // Arrange
        const string json = """
            {"mcpServers": {"files": {"command": "npx", "args": ["-y", "server"], "env": {"A": "1"}, "cwd": "/work", "disabled": true}}}
            """;

        // Act
        var result = McpConfigParser.Parse(json);

        // Assert
        await Assert.That(result.Errors).IsEmpty();
        var server = await Assert.That(result.Servers).HasSingleItem();
        await Assert.That(server.Name).IsEqualTo("files");
        await Assert.That(server.Transport).IsEqualTo(McpTransport.Stdio);
        await Assert.That(server.Command).IsEqualTo("npx");
        await Assert.That(server.Args).IsEquivalentTo(["-y", "server"], CollectionOrdering.Matching);
        await Assert.That(server.Env.Count).IsEqualTo(1);
        await Assert.That(server.Env["A"]).IsEqualTo("1");
        await Assert.That(server.Cwd).IsEqualTo("/work");
        await Assert.That(server.Disabled).IsTrue();
    }

    [Test]
    [Arguments("""{"mcpServers": {"s": {"url": "https://x.test/mcp"}}}""", McpTransport.Http)]
    [Arguments("""{"mcpServers": {"s": {"url": "https://x.test/mcp", "type": "http"}}}""", McpTransport.Http)]
    [Arguments("""{"mcpServers": {"s": {"url": "https://x.test/mcp", "type": "streamable-http"}}}""", McpTransport.Http)]
    [Arguments("""{"mcpServers": {"s": {"url": "https://x.test/sse", "type": "SSE"}}}""", McpTransport.Sse)]
    [Arguments("""{"mcpServers": {"s": {"command": "run", "type": "stdio"}}}""", McpTransport.Stdio)]
    public async Task Parse_Transport_IsTakenFromTheTypeOrInferred(string json, McpTransport expected)
    {
        // Act
        var result = McpConfigParser.Parse(json);

        // Assert
        await Assert.That(result.Errors).IsEmpty();
        await Assert.That(result.Servers.Single().Transport).IsEqualTo(expected);
    }

    [Test]
    public async Task Parse_RemoteServerHeaders_AreCaseInsensitive()
    {
        // Act
        var result = McpConfigParser.Parse("""{"mcpServers": {"s": {"url": "https://x.test", "headers": {"Authorization": "Bearer ${TOKEN}"}}}}""");

        // Assert
        await Assert.That(result.Servers.Single().Headers["authorization"]).IsEqualTo("Bearer ${TOKEN}");
    }

    [Test]
    public async Task Parse_TheServersKey_IsAcceptedToo()
    {
        // Act
        var result = McpConfigParser.Parse("""{"servers": {"s": {"command": "run"}}}""");

        // Assert
        var server = await Assert.That(result.Servers).HasSingleItem();
        await Assert.That(server.Name).IsEqualTo("s");
    }

    [Test]
    [Arguments("")]
    [Arguments("   \n")]
    [Arguments("{}")]
    [Arguments("""{"mcpServers": {}}""")]
    public async Task Parse_NothingConfigured_IsEmptyWithoutErrors(string json)
    {
        // Act
        var result = McpConfigParser.Parse(json);

        // Assert
        await Assert.That(result.Servers).IsEmpty();
        await Assert.That(result.Errors).IsEmpty();
    }

    [Test]
    public async Task Parse_ServerPlacedBesideMcpServers_ReportsItAsOutside()
    {
        // Act
        var result = McpConfigParser.Parse("""{"mcpServers": {"a": {"command": "x"}}, "b": {"command": "y"}, "note": {"text": "z"}}""");

        // Assert
        var server = await Assert.That(result.Servers).HasSingleItem();
        await Assert.That(server.Name).IsEqualTo("a");
        var error = await Assert.That(result.Errors).HasSingleItem();
        await Assert.That(error).Contains("\"b\"");
        await Assert.That(error).Contains("outside");
    }

    [Test]
    public async Task Parse_InvalidJson_NamesTheLineAndColumn()
    {
        // Act
        var result = McpConfigParser.Parse("{\n  \"mcpServers\": {,}\n}");

        // Assert
        var error = await Assert.That(result.Errors).HasSingleItem();
        await Assert.That(error).Contains("line 2, column");
    }

    [Test]
    [Arguments("{", "not valid JSON")]
    [Arguments("[]", "must be a JSON object")]
    [Arguments("""{"other": 1}""", "no \"mcpServers\"")]
    [Arguments("""{"mcpServers": []}""", "must be an object")]
    [Arguments("""{"mcpServers": {"s": {}}}""", "needs a \"command\"")]
    [Arguments("""{"mcpServers": {"s": {"type": "http"}}}""", "needs a \"url\"")]
    [Arguments("""{"mcpServers": {"s": {"url": "ftp://x"}}}""", "http or https")]
    [Arguments("""{"mcpServers": {"s": {"url": "not a url"}}}""", "http or https")]
    [Arguments("""{"mcpServers": {"s": {"command": "x", "type": "grpc"}}}""", "not supported")]
    [Arguments("""{"mcpServers": {"s": {"command": 1}}}""", "\"command\" must be a string")]
    [Arguments("""{"mcpServers": {"s": {"command": "x", "args": "a"}}}""", "\"args\" must be a list")]
    [Arguments("""{"mcpServers": {"s": {"command": "x", "args": [1]}}}""", "\"args\" must be a list")]
    [Arguments("""{"mcpServers": {"s": {"command": "x", "env": {"A": 1}}}}""", "\"A\" is not a string")]
    [Arguments("""{"mcpServers": {"s": {"command": "x", "disabled": "yes"}}}""", "true or false")]
    [Arguments("""{"mcpServers": {"s": 5}}""", "must be an object")]
    [Arguments("""{"mcpServers": {"bad name": {"command": "x"}}}""", "letters, digits")]
    [Arguments("""{"mcpServers": {"a/b": {"command": "x"}}}""", "letters, digits")]
    [Arguments("""{"mcpServers": {"a__b": {"command": "x"}}}""", "letters, digits")]
    [Arguments("""{"mcpServers": {"a_": {"command": "x"}}}""", "letters, digits")]
    [Arguments("""{"mcpServers": {"aaaaaaaaaabbbbbbbbbbccccccccccddd": {"command": "x"}}}""", "up to 32")]
    public async Task Parse_BadInput_ReportsOneErrorAndNoServers(string json, string message)
    {
        // Act
        var result = McpConfigParser.Parse(json);

        // Assert
        await Assert.That(result.Servers).IsEmpty();
        var error = await Assert.That(result.Errors).HasSingleItem();
        await Assert.That(error).Contains(message);
    }

    [Test]
    public async Task Parse_InvalidJson_NamesTheLine()
    {
        // Act
        var result = McpConfigParser.Parse("{\n\"mcpServers\": {\n\"a\": nope\n}}");

        // Assert
        var error = await Assert.That(result.Errors).HasSingleItem();
        await Assert.That(error).Contains("line 3");
    }

    [Test]
    public async Task Parse_OneBadServer_DoesNotHideTheOthers()
    {
        // Act
        var result = McpConfigParser.Parse("""{"mcpServers": {"good": {"command": "x"}, "bad": {}, "also": {"url": "https://x.test"}}}""");

        // Assert
        await Assert.That(result.Servers.Select(s => s.Name)).IsEquivalentTo(["good", "also"], CollectionOrdering.Matching);
        var error = await Assert.That(result.Errors).HasSingleItem();
        await Assert.That(error).StartsWith("Server \"bad\"");
    }

    [Test]
    public async Task Parse_UrlWithAVariable_IsAcceptedBeforeExpansion()
    {
        // Act
        var result = McpConfigParser.Parse("""{"mcpServers": {"s": {"url": "${BASE:-https://x.test}/mcp"}}}""");

        // Assert
        await Assert.That(result.Errors).IsEmpty();
        await Assert.That(result.Servers.Single().Url).IsEqualTo("${BASE:-https://x.test}/mcp");
    }

    [Test]
    [Arguments("""{"mcpServers": {"s": {"command": "x"}}}""", new string[0])]
    [Arguments("""{"mcpServers": {"s": {"command": "x", "alwaysLoad": false}}}""", new string[0])]
    [Arguments("""{"mcpServers": {"s": {"command": "x", "alwaysLoad": true}}}""", new[] { "*" })]
    [Arguments("""{"mcpServers": {"s": {"command": "x", "alwaysLoad": ["get_*", "ping"]}}}""", new[] { "get_*", "ping" })]
    public async Task Parse_AlwaysLoad_IsOffUnlessAskedFor(string json, string[] expected)
    {
        // Act
        var result = McpConfigParser.Parse(json);

        // Assert
        await Assert.That(result.Errors).IsEmpty();
        await Assert.That(result.Servers.Single().AlwaysLoad).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    [Test]
    public async Task Parse_AlwaysLoadOfTheWrongType_IsReported()
    {
        // Act
        var result = McpConfigParser.Parse("""{"mcpServers": {"s": {"command": "x", "alwaysLoad": "yes"}}}""");

        // Assert
        await Assert.That(result.Servers).IsEmpty();
        var error = await Assert.That(result.Errors).HasSingleItem();
        await Assert.That(error).Contains("alwaysLoad");
    }

    [Test]
    public async Task Parse_ExcludeTools_AreMatchedByPattern()
    {
        // Act
        var result = McpConfigParser.Parse("""{"mcpServers": {"s": {"command": "x", "excludeTools": ["get_thread", "old_*"]}}}""");

        // Assert
        await Assert.That(result.Errors).IsEmpty();
        var server = result.Servers.Single();
        await Assert.That(server.IsExcluded("get_thread")).IsTrue();
        await Assert.That(server.IsExcluded("old_name")).IsTrue();
        await Assert.That(server.IsExcluded("search")).IsFalse();
    }

    [Test]
    public async Task Parse_ExcludeToolsThatIsNotAList_IsReported()
    {
        // Act
        var result = McpConfigParser.Parse("""{"mcpServers": {"s": {"command": "x", "excludeTools": "get_thread"}}}""");

        // Assert
        var error = await Assert.That(result.Errors).HasSingleItem();
        await Assert.That(error).Contains("excludeTools");
    }
}

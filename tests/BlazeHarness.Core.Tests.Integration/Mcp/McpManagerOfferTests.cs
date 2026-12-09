using BlazeHarness.Core.Mcp;
using BlazeHarness.Core.Mcp.Tools;
using BlazeHarness.Core.Tools;
using BlazeHarness.Tests.Shared;
using Microsoft.Extensions.Logging.Abstractions;
using McpConfigFile = BlazeHarness.Core.Mcp.Config.McpConfigFile;

namespace BlazeHarness.Core.Tests.Integration.Mcp;

internal sealed class McpManagerOfferTests : IAsyncDisposable
{
    private const string Config = """
        {"mcpServers": {
          "small": {"command": "s", "alwaysLoad": true},
          "big": {"command": "b", "alwaysLoad": ["ping"], "excludeTools": ["secret"]},
          "lazy": {"command": "l"}
        }}
        """;

    private readonly TempFolder _temp = new("bh-mcpoffer-");
    private readonly Mock<IMcpConnector> _connector = IMcpConnector.Mock();
    private readonly McpConfigFile _file;
    private readonly McpToolCache _cache;
    private readonly McpManager _sut;

    public McpManagerOfferTests()
    {
        Directory.CreateDirectory(_temp.Root);
        _file = new McpConfigFile(Path.Combine(_temp.Root, "mcp.json"), Mock.Logger<McpConfigFile>(), TimeProvider.System, watch: false);
        _cache = new McpToolCache(new AppPaths(_temp.Root, _temp.Root), NullLoggerFactory.Instance, TimeProvider.System);
        _sut = new McpManager(_file, _connector.Object, Mock.Logger<McpManager>(), TimeProvider.System, toolCache: _cache);
    }

    [Before(Test)]
    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await _file.SaveAsync(Config, cancellationToken);
        Serve("s", Tool("only"));
        Serve("b", Tool("ping"), Tool("secret"), Tool("create_report", "Builds a quarterly report."));
        Serve("l", Tool("send_email", "Sends an email message."), Tool("list_inbox", "Lists the inbox."));
    }

    public async ValueTask DisposeAsync()
    {
        await _sut.DisposeAsync();
        _cache.Dispose();
        _file.Dispose();
        _temp.Dispose();
    }

    [Test]
    public async Task OfferAsync_Mixed_DeclaresAlwaysLoadedToolsAndTheSearchPair(CancellationToken cancellationToken)
    {
        // Act
        var tools = await _sut.OfferAsync(["small", "big", "lazy"], cancellationToken);

        // Assert
        string[] expected = ["big__ping", "small__only", "find_tools", "use_tool"];
        await Assert.That(tools.Select(t => t.Name)).IsEquivalentTo(expected, CollectionOrdering.Matching);
        _connector.ConnectAsync(Is<McpServerConfig>(c => c.Name == "lazy"), Any<CancellationToken>()).WasNeverCalled();
    }

    [Test]
    public async Task OfferAsync_EveryServerAlwaysLoaded_HasNoSearchTools(CancellationToken cancellationToken)
    {
        // Act
        var tools = await _sut.OfferAsync(["small"], cancellationToken);

        // Assert
        string[] expected = ["small__only"];
        await Assert.That(tools.Select(t => t.Name)).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    [Test]
    public async Task ListAsync_ServerWithPatternsAndExcludeTools_LeavesOutWhatIsAlreadyOfferedOrExcluded(CancellationToken cancellationToken)
    {
        // Act
        var listing = await _sut.ListAsync("big", connect: true, cancellationToken);

        // Assert
        await Assert.That(listing.Known).IsTrue();
        string[] expected = ["big__create_report"];
        await Assert.That(listing.Tools.Select(t => t.Name)).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    [Test]
    public async Task ListAsync_NotConnectedAndNeverCached_IsUnknownAndDoesNotConnect(CancellationToken cancellationToken)
    {
        // Act
        var listing = await _sut.ListAsync("lazy", connect: false, cancellationToken);

        // Assert
        await Assert.That(listing.Known).IsFalse();
        _connector.ConnectAsync(Any<McpServerConfig>(), Any<CancellationToken>()).WasNeverCalled();
    }

    [Test]
    public async Task ListAsync_AfterAnEarlierRun_UsesTheCacheWithoutConnecting(CancellationToken cancellationToken)
    {
        // Arrange
        await _sut.ListAsync("lazy", connect: true, cancellationToken);
        _connector.ClearCalls();
        await using var second = new McpManager(_file, _connector.Object, Mock.Logger<McpManager>(), TimeProvider.System, toolCache: _cache);

        // Act
        var listing = await second.ListAsync("lazy", connect: false, cancellationToken);

        // Assert
        await Assert.That(listing.Known).IsTrue();
        string[] expected = ["lazy__list_inbox", "lazy__send_email"];
        await Assert.That(listing.Tools.Select(t => t.Name)).IsEquivalentTo(expected, CollectionOrdering.Matching);
        _connector.ConnectAsync(Any<McpServerConfig>(), Any<CancellationToken>()).WasNeverCalled();
    }

    [Test]
    public async Task ListAsync_UnknownServer_ReportsIt(CancellationToken cancellationToken)
    {
        // Act
        var listing = await _sut.ListAsync("nope", connect: true, cancellationToken);

        // Assert
        await Assert.That(listing.Known).IsFalse();
        await Assert.That(listing.Error).IsNotNull();
    }

    [Test]
    public async Task FindToolAsync_ServerOutsideTheChat_IsRefused(CancellationToken cancellationToken)
    {
        // Act
        var lookup = await _sut.FindToolAsync("lazy__send_email", ["small"], cancellationToken);

        // Assert
        await Assert.That(lookup.Tool).IsNull();
        await Assert.That(lookup.Problem).Contains("find_tools");
        _connector.ConnectAsync(Is<McpServerConfig>(c => c.Name == "lazy"), Any<CancellationToken>()).WasNeverCalled();
    }

    [Test]
    public async Task FindToolAsync_ToolOfAChatServer_ConnectsAndReturnsIt(CancellationToken cancellationToken)
    {
        // Act
        var lookup = await _sut.FindToolAsync("lazy__send_email", ["lazy"], cancellationToken);

        // Assert
        await Assert.That(lookup.Problem).IsNull();
        await Assert.That(lookup.Tool!.Name).IsEqualTo("lazy__send_email");
    }

    [Test]
    public async Task FindToolAsync_ExcludedTool_IsNotReachable(CancellationToken cancellationToken)
    {
        // Act
        var lookup = await _sut.FindToolAsync("big__secret", ["big"], cancellationToken);

        // Assert
        await Assert.That(lookup.Tool).IsNull();
        await Assert.That(lookup.Problem).IsNotNull();
    }

    [Test]
    public async Task FindTools_NoArguments_ListsServersWithoutConnecting(CancellationToken cancellationToken)
    {
        // Arrange
        var find = new FindToolsTool(_sut, ["lazy"]);

        // Act
        var result = await find.ExecuteAsync(Args("{}"), new ToolContext(_temp.Root), cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(result.Output).Contains("lazy");
        _connector.ConnectAsync(Any<McpServerConfig>(), Any<CancellationToken>()).WasNeverCalled();
    }

    [Test]
    public async Task FindTools_Query_ReturnsTheMatchWithItsSchema(CancellationToken cancellationToken)
    {
        // Arrange
        var find = new FindToolsTool(_sut, ["lazy"]);

        // Act
        var result = await find.ExecuteAsync(Args("""{"query": "send an email"}"""), new ToolContext(_temp.Root), cancellationToken);

        // Assert
        await Assert.That(result.Output)
            .Contains("## lazy__send_email")
            .And.Contains("Input schema:")
            .And.DoesNotContain("## lazy__list_inbox");
    }

    [Test]
    public async Task FindTools_QueryWithNoMatch_ListsTheToolsInstead(CancellationToken cancellationToken)
    {
        // Arrange
        var find = new FindToolsTool(_sut, ["lazy"]);

        // Act
        var result = await find.ExecuteAsync(Args("""{"query": "quantum entanglement"}"""), new ToolContext(_temp.Root), cancellationToken);

        // Assert
        await Assert.That(result.Output)
            .Contains("No tool matches")
            .And.Contains("- lazy__send_email")
            .And.Contains("- lazy__list_inbox");
    }

    [Test]
    public async Task FindTools_ServerListWithALimit_PagesThroughEveryTool(CancellationToken cancellationToken)
    {
        // Arrange
        var find = new FindToolsTool(_sut, ["lazy"]);

        // Act
        var first = await find.ExecuteAsync(Args("""{"server": "lazy", "limit": 1}"""), new ToolContext(_temp.Root), cancellationToken);
        var second = await find.ExecuteAsync(Args("""{"server": "lazy", "limit": 1, "offset": 1}"""), new ToolContext(_temp.Root), cancellationToken);

        // Assert
        await Assert.That(first.Output)
            .Contains("- lazy__list_inbox")
            .And.DoesNotContain("lazy__send_email")
            .And.Contains("Showing 1-1 of 2")
            .And.Contains("offset 1");
        await Assert.That(second.Output)
            .Contains("- lazy__send_email")
            .And.DoesNotContain("lazy__list_inbox")
            .And.DoesNotContain("Showing");
    }

    [Test]
    public async Task FindTools_OffsetPastTheEnd_SaysSo(CancellationToken cancellationToken)
    {
        // Arrange
        var find = new FindToolsTool(_sut, ["lazy"]);

        // Act
        var result = await find.ExecuteAsync(Args("""{"server": "lazy", "offset": 5}"""), new ToolContext(_temp.Root), cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(result.Output).Contains("only 2 tools");
    }

    [Test]
    public async Task FindTools_SearchWithALargeLimit_IsCappedAtTwenty(CancellationToken cancellationToken)
    {
        // Arrange
        var find = new FindToolsTool(_sut, ["lazy"]);

        // Act
        var result = await find.ExecuteAsync(Args("""{"query": "inbox email", "limit": 100}"""), new ToolContext(_temp.Root), cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(result.Output).Contains("## lazy__");
    }

    [Test]
    public async Task FindTools_UnknownServer_IsAnErrorNamingTheServers(CancellationToken cancellationToken)
    {
        // Arrange
        var find = new FindToolsTool(_sut, ["lazy"]);

        // Act
        var result = await find.ExecuteAsync(Args("""{"server": "zzz"}"""), new ToolContext(_temp.Root), cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).Contains("lazy");
    }

    [Test]
    [Arguments("""{"name": "lazy__send_email", "arguments": {"to": "a@b.test"}}""", """{"to": "a@b.test"}""")]
    [Arguments("""{"name": "lazy__send_email", "arguments": "{\"to\": \"a@b.test\"}"}""", """{"to": "a@b.test"}""")]
    [Arguments("""{"name": "lazy__send_email"}""", "{}")]
    public async Task UseTool_ResolveAsync_AcceptsArgumentsAsObjectTextOrNothing(string call, string expected, CancellationToken cancellationToken)
    {
        // Arrange
        var use = new UseToolTool(_sut, ["lazy"]);

        // Act
        var forwarded = await use.ResolveAsync(Args(call), cancellationToken);

        // Assert
        await Assert.That(forwarded.Problem).IsNull();
        await Assert.That(forwarded.Name).IsEqualTo("lazy__send_email");
        await Assert.That(forwarded.ArgumentsJson).IsEqualTo(expected);
    }

    private static ToolArguments Args(string json)
    {
        return ToolArguments.Parse(json);
    }

    private static McpToolInfo Tool(string name, string description = "Does it.")
    {
        return new(name, description, """{"type":"object","properties":{}}""");
    }

    private void Serve(string command, params McpToolInfo[] tools)
    {
        var connection = IMcpConnection.Mock();
        connection.Closed.Returns(new TaskCompletionSource().Task);
        connection.ListToolsAsync(Any<CancellationToken>()).Returns(tools);
        _connector.ConnectAsync(Is<McpServerConfig>(c => c.Command == command), Any<CancellationToken>()).Returns(connection.Object);
    }
}

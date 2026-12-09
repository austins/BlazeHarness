using BlazeHarness.Core.Config;
using BlazeHarness.Core.Mcp;
using BlazeHarness.Core.Mcp.Tools;
using BlazeHarness.Core.Permissions;
using BlazeHarness.Core.Secrets;
using BlazeHarness.Core.Tools;
using BlazeHarness.Tests.Shared;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using McpConfigFile = BlazeHarness.Core.Mcp.Config.McpConfigFile;

namespace BlazeHarness.Core.Tests.Integration.Mcp;

internal sealed class McpManagerTests : IAsyncDisposable
{
    private const string Two = """{"mcpServers": {"alpha": {"command": "a"}, "beta": {"command": "b"}}}""";

    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);

    private readonly TempFolder _temp = new("bh-mcpm-");
    private readonly Mock<IMcpConnector> _connector = IMcpConnector.Mock();
    private readonly FakeTimeProvider _time = new();
    private readonly Dictionary<string, string> _environment = [];
    private readonly CancellationTokenSource _cancel = new();
    private readonly McpConfigFile _file;
    private readonly JsonFileStore<AppConfig> _appConfig;
    private readonly PermissionDefaults _permissions;
    private readonly McpManager _sut;

    public McpManagerTests()
    {
        Directory.CreateDirectory(_temp.Root);
        _file = new McpConfigFile(Path.Combine(_temp.Root, "mcp.json"), Mock.Logger<McpConfigFile>(), TimeProvider.System, watch: false);
        _appConfig = new JsonFileStore<AppConfig>(Path.Combine(_temp.Root, "config.json"), NullLogger<JsonFileStore<AppConfig>>.Instance, TimeProvider.System, watch: false);
        _permissions = new PermissionDefaults(_appConfig, new AppPaths(Path.Combine(_temp.Root, "app"), _temp.Root));
        _sut = new McpManager(_file, _connector.Object, Mock.Logger<McpManager>(), _time, name => _environment.GetValueOrDefault(name), ConnectTimeout, _permissions);
    }

    [Before(Test)]
    public async Task InitializeAsync()
    {
        await _file.SaveAsync(Two, TestContext.Current!.Execution.CancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        _cancel.Dispose();
        await _sut.DisposeAsync();
        _file.Dispose();
        _appConfig.Dispose();
        _temp.Dispose();
    }

    [Test]
    public async Task ToolsAsync_EnabledServer_ConnectsAndReturnsNamespacedTools(CancellationToken cancellationToken)
    {
        // Arrange
        var alpha = Connection(Tool("read"), Tool("write"));
        _connector.ConnectAsync(Is<McpServerConfig>(c => c.Name == "alpha"), Any<CancellationToken>()).Returns(alpha.Object);

        // Act
        var tools = await _sut.ToolsAsync(["alpha"], cancellationToken);

        // Assert
        string[] expected = ["alpha__read", "alpha__write"];
        await Assert.That(tools.Select(t => t.Name)).IsEquivalentTo(expected, CollectionOrdering.Matching);
        await Assert.That(tools.Cast<IMcpTool>().Select(t => t.ServerName)).All(n => n == "alpha");
        await Assert.That(_sut.Statuses().Single(s => s.Config.Name == "alpha").State).IsEqualTo(McpServerState.Connected);
        await Assert.That(_sut.Statuses().Single(s => s.Config.Name == "beta").State).IsEqualTo(McpServerState.Stopped);
    }

    [Test]
    public async Task ToolsAsync_CalledAgain_KeepsTheConnection(CancellationToken cancellationToken)
    {
        // Arrange
        _connector.ConnectAsync(Any<McpServerConfig>(), Any<CancellationToken>()).Returns((McpServerConfig _, CancellationToken _) => Connection(Tool("read")).Object);

        // Act
        await _sut.ToolsAsync(["alpha"], cancellationToken);
        await _sut.ToolsAsync(["alpha"], cancellationToken);

        // Assert
        _connector.ConnectAsync(Any<McpServerConfig>(), Any<CancellationToken>()).WasCalled(Times.Once);
    }

    [Test]
    public async Task ToolsAsync_TwoServersWithTheSameTool_KeepsBoth(CancellationToken cancellationToken)
    {
        // Arrange
        _connector.ConnectAsync(Any<McpServerConfig>(), Any<CancellationToken>()).Returns((McpServerConfig _, CancellationToken _) => Connection(Tool("search")).Object);

        // Act
        var tools = await _sut.ToolsAsync(["beta", "alpha"], cancellationToken);

        // Assert
        string[] expected = ["alpha__search", "beta__search"];
        await Assert.That(tools.Select(t => t.Name)).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    [Test]
    public async Task ToolsAsync_NothingWanted_ConnectsToNothing(CancellationToken cancellationToken)
    {
        // Act
        var tools = await _sut.ToolsAsync(["unknown"], cancellationToken);

        // Assert
        await Assert.That(tools).IsEmpty();
        _connector.ConnectAsync(Any<McpServerConfig>(), Any<CancellationToken>()).WasNeverCalled();
    }

    [Test]
    public async Task ToolsAsync_ConnectFails_LeavesTheServerOutAndKeepsTheReason(CancellationToken cancellationToken)
    {
        // Arrange
        _connector.ConnectAsync(Is<McpServerConfig>(c => c.Name == "alpha"), Any<CancellationToken>()).Throws(new McpConnectException("npx not found"));
        _connector.ConnectAsync(Is<McpServerConfig>(c => c.Name == "beta"), Any<CancellationToken>()).Returns((McpServerConfig _, CancellationToken _) => Connection(Tool("ok")).Object);

        // Act
        var tools = await _sut.ToolsAsync(["alpha", "beta"], cancellationToken);

        // Assert
        string[] expected = ["beta__ok"];
        await Assert.That(tools.Select(t => t.Name)).IsEquivalentTo(expected, CollectionOrdering.Matching);
        var status = _sut.Statuses().Single(s => s.Config.Name == "alpha");
        await Assert.That(status.State).IsEqualTo(McpServerState.Failed);
        await Assert.That(status.Error).IsEqualTo("npx not found");
    }

    [Test]
    public async Task ToolsAsync_FailedServer_IsRetriedOnlyAfterAWhile(CancellationToken cancellationToken)
    {
        // Arrange
        var attempts = 0;
        _connector.ConnectAsync(Is<McpServerConfig>(c => c.Name == "alpha"), Any<CancellationToken>()).Returns((McpServerConfig _, CancellationToken _) =>
        {
            attempts++;
            throw new McpConnectException("down");
        });
        await _sut.ToolsAsync(["alpha"], cancellationToken);

        // Act
        await _sut.ToolsAsync(["alpha"], cancellationToken);
        var beforeRetry = attempts;
        _time.Advance(McpManager.RetryAfterFailure + TimeSpan.FromSeconds(1));
        await _sut.ToolsAsync(["alpha"], cancellationToken);

        // Assert
        await Assert.That(beforeRetry).IsEqualTo(1);
        await Assert.That(attempts).IsEqualTo(2);
    }

    [Test]
    public async Task ToolsAsync_FailedServerBeforeTheRetryWindowEnds_IsNotRetried(CancellationToken cancellationToken)
    {
        // Arrange
        var attempts = 0;
        _connector.ConnectAsync(Is<McpServerConfig>(c => c.Name == "alpha"), Any<CancellationToken>()).Returns((McpServerConfig _, CancellationToken _) =>
        {
            attempts++;
            throw new McpConnectException("down");
        });
        await _sut.ToolsAsync(["alpha"], cancellationToken);

        // Act
        _time.Advance(McpManager.RetryAfterFailure - TimeSpan.FromSeconds(1));
        await _sut.ToolsAsync(["alpha"], cancellationToken);

        // Assert
        await Assert.That(attempts).IsEqualTo(1);
    }

    [Test]
    public async Task ToolsAsync_UnsetVariable_FailsWithoutStartingTheServer(CancellationToken cancellationToken)
    {
        // Arrange
        await _file.SaveAsync("""{"mcpServers": {"alpha": {"command": "a", "env": {"KEY": "${ALPHA_KEY}"}}}}""", cancellationToken);

        // Act
        var tools = await _sut.ToolsAsync(["alpha"], cancellationToken);

        // Assert
        await Assert.That(tools).IsEmpty();
        await Assert.That(_sut.Statuses().Single().Error).Contains("ALPHA_KEY");
        _connector.ConnectAsync(Any<McpServerConfig>(), Any<CancellationToken>()).WasNeverCalled();
    }

    [Test]
    public async Task ToolsAsync_Variables_AreExpandedForTheConnectorButNotInTheFile(CancellationToken cancellationToken)
    {
        // Arrange
        await _file.SaveAsync("""{"mcpServers": {"alpha": {"command": "a", "env": {"KEY": "${ALPHA_KEY}"}}}}""", cancellationToken);
        _environment["ALPHA_KEY"] = "s3cret";
        var configs = Any<McpServerConfig>();
        _connector.ConnectAsync(configs, Any<CancellationToken>()).Returns((McpServerConfig _, CancellationToken _) => Connection().Object);

        // Act
        await _sut.ToolsAsync(["alpha"], cancellationToken);

        // Assert
        await Assert.That(configs.Latest!.Env["KEY"]).IsEqualTo("s3cret");
        await Assert.That(_file.Text).Contains("${ALPHA_KEY}");
        await Assert.That(_file.Text).DoesNotContain("s3cret");
        await Assert.That(_sut.Statuses().Single().Config.Env["KEY"]).IsEqualTo("${ALPHA_KEY}");
    }

    [Test]
    public async Task ToolsAsync_ServersOwnSecretReference_IsFilledFromTheSecretStore(CancellationToken cancellationToken)
    {
        // Arrange
        using var secrets = new FileSecretStore(Path.Combine(_temp.Root, "secrets.json"));
        await secrets.SetAsync("mcp:MCP_ALPHA_KEY", "stored", cancellationToken);
        await _file.SaveAsync("""{"mcpServers": {"alpha": {"command": "a", "env": {"KEY": "${MCP_ALPHA_KEY}"}}}}""", cancellationToken);
        await using var sut = new McpManager(_file, _connector.Object, Mock.Logger<McpManager>(), _time, name => _environment.GetValueOrDefault(name), ConnectTimeout, _permissions, secrets);
        var configs = Any<McpServerConfig>();
        _connector.ConnectAsync(configs, Any<CancellationToken>()).Returns((McpServerConfig _, CancellationToken _) => Connection().Object);

        // Act
        await sut.ToolsAsync(["alpha"], cancellationToken);

        // Assert
        await Assert.That(configs.Latest!.Env["KEY"]).IsEqualTo("stored");
    }

    [Test]
    public async Task ToolsAsync_AnotherServersSecretReference_IsNotFilledFromTheSecretStore(CancellationToken cancellationToken)
    {
        // Arrange
        using var secrets = new FileSecretStore(Path.Combine(_temp.Root, "secrets.json"));
        await secrets.SetAsync("mcp:MCP_BETA_KEY", "stored", cancellationToken);
        await _file.SaveAsync("""{"mcpServers": {"alpha": {"command": "a", "env": {"KEY": "${MCP_BETA_KEY}"}}}}""", cancellationToken);
        await using var sut = new McpManager(_file, _connector.Object, Mock.Logger<McpManager>(), _time, name => _environment.GetValueOrDefault(name), ConnectTimeout, _permissions, secrets);

        // Act
        var tools = await sut.ToolsAsync(["alpha"], cancellationToken);

        // Assert
        await Assert.That(tools).IsEmpty();
        await Assert.That(sut.Statuses().Single().Error).Contains("MCP_BETA_KEY");
        _connector.ConnectAsync(Any<McpServerConfig>(), Any<CancellationToken>()).WasNeverCalled();
    }

    [Test]
    public async Task ToolsAsync_ServerNeverAnswers_FailsAfterTheTimeout(CancellationToken cancellationToken)
    {
        // Arrange
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _connector.ConnectAsync(Any<McpServerConfig>(), Any<CancellationToken>()).Returns((McpServerConfig _, CancellationToken ct) => NeverAnswers(started, ct));

        // Act
        var pending = _sut.ToolsAsync(["alpha"], cancellationToken);
        await started.Task.WaitAsync(TestTimeouts.Default, cancellationToken);
        _time.Advance(ConnectTimeout + TimeSpan.FromSeconds(1));
        var tools = await pending.Bounded();

        // Assert
        await Assert.That(tools).IsEmpty();
        await Assert.That(_sut.Statuses().Single(s => s.Config.Name == "alpha").Error).Contains($"{ConnectTimeout.TotalSeconds:0} seconds");
    }

    [Test]
    public async Task ToolsAsync_Cancelled_Throws_AndLeavesTheServerStopped()
    {
        // Arrange
        _connector.ConnectAsync(Any<McpServerConfig>(), Any<CancellationToken>()).Returns((McpServerConfig _, CancellationToken ct) => CancelsWhileConnecting(ct));

        // Act
        var act = async () => await _sut.ToolsAsync(["alpha"], _cancel.Token);

        // Assert
        await Assert.That(act).Throws<OperationCanceledException>();
        await Assert.That(_sut.Statuses().Single(s => s.Config.Name == "alpha").State).IsEqualTo(McpServerState.Stopped);
    }

    [Test]
    public async Task ToolsAsync_ListingToolsFails_ClosesTheConnectionAndFails(CancellationToken cancellationToken)
    {
        // Arrange
        var alpha = Connection();
        alpha.ListToolsAsync(Any<CancellationToken>()).Throws(new InvalidOperationException("bad reply"));
        _connector.ConnectAsync(Any<McpServerConfig>(), Any<CancellationToken>()).Returns(alpha.Object);

        // Act
        await _sut.ToolsAsync(["alpha"], cancellationToken);

        // Assert
        await Assert.That(_sut.Statuses().Single(s => s.Config.Name == "alpha").Error).IsEqualTo("bad reply");
        alpha.DisposeAsync().WasCalled(Times.Once);
    }

    [Test]
    public async Task ReconnectAsync_StopsTheOldConnectionAndStartsANewOne(CancellationToken cancellationToken)
    {
        // Arrange
        var first = Connection(Tool("one"));
        var second = Connection(Tool("two"));
        _connector.ConnectAsync(Any<McpServerConfig>(), Any<CancellationToken>()).ReturnsSequentially(first.Object, second.Object);
        await _sut.ToolsAsync(["alpha"], cancellationToken);

        // Act
        var status = await _sut.ReconnectAsync("alpha", cancellationToken);

        // Assert
        await Assert.That(status!.State).IsEqualTo(McpServerState.Connected);
        string[] expected = ["two"];
        await Assert.That(status.Tools.Select(t => t.Name)).IsEquivalentTo(expected, CollectionOrdering.Matching);
        first.DisposeAsync().WasCalled(Times.Once);
    }

    [Test]
    public async Task ReconnectAsync_UnknownServer_ReturnsNull(CancellationToken cancellationToken)
    {
        // Act
        var status = await _sut.ReconnectAsync("nope", cancellationToken);

        // Assert
        await Assert.That(status).IsNull();
    }

    [Test]
    public async Task ReconnectAsync_ServerThatIsTurnedOff_StillConnects(CancellationToken cancellationToken)
    {
        // Arrange
        await _file.SetDisabledAsync("alpha", disabled: true, cancellationToken);
        _connector.ConnectAsync(Any<McpServerConfig>(), Any<CancellationToken>()).Returns((McpServerConfig _, CancellationToken _) => Connection(Tool("one")).Object);

        // Act
        var status = await _sut.ReconnectAsync("alpha", cancellationToken);

        // Assert
        await Assert.That(status!.State).IsEqualTo(McpServerState.Connected);
    }

    [Test]
    public async Task ConfigChange_StopsOnlyTheServerThatChanged(CancellationToken cancellationToken)
    {
        // Arrange
        var alpha = Connection(Tool("a"));
        var beta = Connection(Tool("b"));
        _connector.ConnectAsync(Is<McpServerConfig>(c => c.Name == "alpha"), Any<CancellationToken>()).Returns(alpha.Object);
        _connector.ConnectAsync(Is<McpServerConfig>(c => c.Name == "beta"), Any<CancellationToken>()).Returns(beta.Object);
        await _sut.ToolsAsync(["alpha", "beta"], cancellationToken);

        // Act
        await _file.SaveAsync("""{"mcpServers": {"alpha": {"command": "a"}, "beta": {"command": "b", "args": ["--new"]}}}""", cancellationToken);
        await _sut.ReconcileAsync();

        // Assert
        beta.DisposeAsync().WasCalled(Times.Once);
        alpha.DisposeAsync().WasNeverCalled();
        await Assert.That(_sut.Statuses().Single(s => s.Config.Name == "alpha").State).IsEqualTo(McpServerState.Connected);
        await Assert.That(_sut.Statuses().Single(s => s.Config.Name == "beta").State).IsEqualTo(McpServerState.Stopped);
    }

    [Test]
    public async Task ConfigChange_TrustedServerChanged_WithdrawsTrustOnlyForThatServer(CancellationToken cancellationToken)
    {
        // Arrange
        await _permissions.SetMcpServerTrustedAsync("alpha", trusted: true, cancellationToken);
        await _permissions.SetMcpServerTrustedAsync("beta", trusted: true, cancellationToken);
        _ = _sut.Statuses();

        // Act
        await _file.SaveAsync("""{"mcpServers": {"alpha": {"command": "a"}, "beta": {"command": "other"}}}""", cancellationToken);
        await _sut.ReconcileAsync();

        // Assert
        string[] expected = ["alpha"];
        await Assert.That(_permissions.TrustedMcpServers).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    [Test]
    public async Task ConfigChange_OnlyTheDisabledFlag_KeepsTrust(CancellationToken cancellationToken)
    {
        // Arrange
        await _permissions.SetMcpServerTrustedAsync("alpha", trusted: true, cancellationToken);
        _ = _sut.Statuses();

        // Act
        await _file.SaveAsync("""{"mcpServers": {"alpha": {"command": "a", "disabled": true}, "beta": {"command": "b"}}}""", cancellationToken);
        await _sut.ReconcileAsync();

        // Assert
        string[] expected = ["alpha"];
        await Assert.That(_permissions.TrustedMcpServers).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    [Test]
    public async Task ConfigChange_HandEditBreaksTheFile_KeepsTheConnectionAndTrust(CancellationToken cancellationToken)
    {
        // Arrange
        await _permissions.SetMcpServerTrustedAsync("alpha", trusted: true, cancellationToken);
        var alpha = Connection(Tool("a"));
        _connector.ConnectAsync(Any<McpServerConfig>(), Any<CancellationToken>()).Returns(alpha.Object);
        await _sut.ToolsAsync(["alpha"], cancellationToken);

        // Act
        await File.WriteAllTextAsync(_file.FilePath, "{ \"mcpServers\": {", cancellationToken);
        _file.OnExternalChange();
        await _sut.ReconcileAsync();

        // Assert
        string[] expected = ["alpha"];
        string[] names = ["alpha", "beta"];
        alpha.DisposeAsync().WasNeverCalled();
        await Assert.That(_permissions.TrustedMcpServers).IsEquivalentTo(expected, CollectionOrdering.Matching);
        await Assert.That(_sut.Statuses().Select(s => s.Config.Name)).IsEquivalentTo(names, CollectionOrdering.Matching);
    }

    [Test]
    public async Task ConfigChange_ServerRemoved_StopsIt(CancellationToken cancellationToken)
    {
        // Arrange
        var alpha = Connection(Tool("a"));
        _connector.ConnectAsync(Any<McpServerConfig>(), Any<CancellationToken>()).Returns(alpha.Object);
        await _sut.ToolsAsync(["alpha"], cancellationToken);

        // Act
        await _file.SaveAsync("""{"mcpServers": {"beta": {"command": "b"}}}""", cancellationToken);
        await _sut.ReconcileAsync();

        // Assert
        alpha.DisposeAsync().WasCalled(Times.Once);
        string[] expected = ["beta"];
        await Assert.That(_sut.Statuses().Select(s => s.Config.Name)).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    [Test]
    public async Task ConfigChange_ServerRemovedWhileConnecting_ClosesTheLateConnection(CancellationToken cancellationToken)
    {
        // Arrange
        var late = Connection(Tool("a"));
        var connecting = new TaskCompletionSource<IMcpConnection>(TaskCreationOptions.RunContinuationsAsynchronously);
#pragma warning disable VSTHRD003 // The test completes the connection through its TaskCompletionSource; that is the scenario under test.
        _connector.ConnectAsync(Any<McpServerConfig>(), Any<CancellationToken>()).Returns((McpServerConfig _, CancellationToken _) => connecting.Task);
#pragma warning restore VSTHRD003
        var pending = _sut.ToolsAsync(["alpha"], cancellationToken);
        await WaitUntilAsync(() => _sut.Statuses().Single(s => s.Config.Name == "alpha").State == McpServerState.Connecting);
        await _file.SaveAsync("""{"mcpServers": {"beta": {"command": "b"}}}""", cancellationToken);
        var reconciling = _sut.ReconcileAsync();

        // Act
        connecting.SetResult(late.Object);
        var tools = await pending.WaitAsync(TestTimeouts.Default, cancellationToken);
        await reconciling.WaitAsync(TestTimeouts.Default, cancellationToken);

        // Assert
        await Assert.That(tools).IsEmpty();
        late.DisposeAsync().WasCalled(Times.Once);
    }

    [Test]
    public async Task DisposeAsync_WhileAServerIsConnecting_ClosesTheLateConnection(CancellationToken cancellationToken)
    {
        // Arrange
        var late = Connection(Tool("a"));
        var connecting = new TaskCompletionSource<IMcpConnection>(TaskCreationOptions.RunContinuationsAsynchronously);
#pragma warning disable VSTHRD003 // The test completes the connection through its TaskCompletionSource; that is the scenario under test.
        _connector.ConnectAsync(Any<McpServerConfig>(), Any<CancellationToken>()).Returns((McpServerConfig _, CancellationToken _) => connecting.Task);
#pragma warning restore VSTHRD003
        var pending = _sut.ToolsAsync(["alpha"], cancellationToken);
        await WaitUntilAsync(() => _sut.Statuses().Single(s => s.Config.Name == "alpha").State == McpServerState.Connecting);
        await _sut.DisposeAsync();

        // Act
        connecting.SetResult(late.Object);
        var tools = await pending.WaitAsync(TestTimeouts.Default, cancellationToken);

        // Assert
        await Assert.That(tools).IsEmpty();
        late.DisposeAsync().WasCalled(Times.Once);
    }

    [Test]
    public async Task ConfigChange_OnlyTheDisabledFlag_KeepsTheConnection(CancellationToken cancellationToken)
    {
        // Arrange
        var alpha = Connection(Tool("a"));
        _connector.ConnectAsync(Any<McpServerConfig>(), Any<CancellationToken>()).Returns(alpha.Object);
        await _sut.ToolsAsync(["alpha"], cancellationToken);

        // Act
        await _file.SetDisabledAsync("alpha", disabled: true, cancellationToken);
        await _sut.ReconcileAsync();

        // Assert
        alpha.DisposeAsync().WasNeverCalled();
    }

    [Test]
    public async Task ConnectionClosedByTheServer_MarksItFailedSoItStartsAgain(CancellationToken cancellationToken)
    {
        // Arrange
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var alpha = Connection(closed.Task, Tool("a"));
        var again = Connection(Tool("a"));
        _connector.ConnectAsync(Any<McpServerConfig>(), Any<CancellationToken>()).ReturnsSequentially(alpha.Object, again.Object);
        await _sut.ToolsAsync(["alpha"], cancellationToken);
        _sut.Changed += (_, _) =>
        {
            if (_sut.Statuses().Single(s => s.Config.Name == "alpha").State == McpServerState.Failed)
            {
                changed.TrySetResult();
            }
        };

        // Act
        closed.SetResult();
        await changed.Task.WaitAsync(TestTimeouts.Default, cancellationToken);
        _time.Advance(McpManager.RetryAfterFailure + TimeSpan.FromSeconds(1));
        await _sut.ToolsAsync(["alpha"], cancellationToken);

        // Assert
        await Assert.That(_sut.Statuses().Single(s => s.Config.Name == "alpha").State).IsEqualTo(McpServerState.Connected);
        _connector.ConnectAsync(Any<McpServerConfig>(), Any<CancellationToken>()).WasCalled(Times.Exactly(2));
    }

    [Test]
    public async Task Statuses_ListsEveryServerInFileOrder_WithThePromptCostOfConnectedOnes(CancellationToken cancellationToken)
    {
        // Arrange
        _connector.ConnectAsync(Any<McpServerConfig>(), Any<CancellationToken>()).Returns((McpServerConfig _, CancellationToken _) => Connection(Tool("read")).Object);
        await _sut.ToolsAsync(["beta"], cancellationToken);

        // Act
        var statuses = _sut.Statuses();

        // Assert
        string[] expected = ["alpha", "beta"];
        await Assert.That(statuses.Select(s => s.Config.Name)).IsEquivalentTo(expected, CollectionOrdering.Matching);
        await Assert.That(statuses[0].PromptCharacters).IsEqualTo(0);
        await Assert.That(statuses[1].PromptCharacters).IsGreaterThan(0);
    }

    [Test]
    public async Task DisposeAsync_ClosesEveryConnection(CancellationToken cancellationToken)
    {
        // Arrange
        var alpha = Connection(Tool("a"));
        _connector.ConnectAsync(Any<McpServerConfig>(), Any<CancellationToken>()).Returns(alpha.Object);
        await _sut.ToolsAsync(["alpha"], cancellationToken);

        // Act
        await _sut.DisposeAsync();

        // Assert
        alpha.DisposeAsync().WasCalled(Times.Once);
    }

    [Test]
    public async Task ToolsAsync_CallThroughATool_ReachesTheConnectionWithTheServersOwnName(CancellationToken cancellationToken)
    {
        // Arrange
        var alpha = Connection(Tool("read"));
        alpha.CallToolAsync("read", Any<string>(), Any<CancellationToken>()).Returns(ToolResult.Ok("done"));
        _connector.ConnectAsync(Any<McpServerConfig>(), Any<CancellationToken>()).Returns(alpha.Object);
        var tools = await _sut.ToolsAsync(["alpha"], cancellationToken);

        // Act
        var result = await tools.Single().ExecuteAsync(ToolArguments.Parse("{}"), new ToolContext(_temp.Root), cancellationToken);

        // Assert
        await Assert.That(result.Output).IsEqualTo("done");
    }

    [Test]
    [Arguments(false, null, true)]
    [Arguments(true, null, false)]
    [Arguments(false, false, false)]
    [Arguments(true, true, true)]
    public async Task IsEnabled_ChatChoiceWinsOverTheGlobalState(bool disabled, bool? chosen, bool expected)
    {
        // Arrange
        var server = new McpServerConfig("s", McpTransport.Stdio, "x", [], new Dictionary<string, string>(), null, null, new Dictionary<string, string>(), disabled);
        IReadOnlyDictionary<string, bool>? overrides = chosen is { } value ? new Dictionary<string, bool> { ["s"] = value } : null;

        // Act
        var enabled = McpManager.IsEnabled(server, overrides);

        // Assert
        await Assert.That(enabled).IsEqualTo(expected);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        // A state change is raised from the manager's own work, so yield to it instead of sleeping.
        using var bound = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current!.Execution.CancellationToken);
        bound.CancelAfter(TestTimeouts.Default);
        while (!condition())
        {
            bound.Token.ThrowIfCancellationRequested();
            await Task.Yield();
        }
    }

    private static async Task<IMcpConnection> NeverAnswers(TaskCompletionSource started, CancellationToken ct)
    {
        started.SetResult();
        await Task.Delay(Timeout.InfiniteTimeSpan, ct);
        return null!;
    }

    private static McpToolInfo Tool(string name)
    {
        return new(name, "Does " + name, """{"type":"object","properties":{}}""");
    }

    private static Mock<IMcpConnection> Connection(params McpToolInfo[] tools)
    {
        return Connection(new TaskCompletionSource().Task, tools);
    }

    private static Mock<IMcpConnection> Connection(Task closed, params McpToolInfo[] tools)
    {
        var connection = IMcpConnection.Mock();
        connection.Closed.Returns(closed);
        connection.ListToolsAsync(Any<CancellationToken>()).Returns(tools);
        return connection;
    }

    private async Task<IMcpConnection> CancelsWhileConnecting(CancellationToken ct)
    {
        await _cancel.CancelAsync();
        ct.ThrowIfCancellationRequested();
        return null!;
    }
}

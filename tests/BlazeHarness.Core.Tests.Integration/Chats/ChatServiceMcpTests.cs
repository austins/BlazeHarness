using BlazeHarness.Core.Config;
using BlazeHarness.Core.Mcp;
using BlazeHarness.Core.Mcp.Tools;
using BlazeHarness.Core.Permissions;
using BlazeHarness.Tests.Shared.Agent;
using Microsoft.Extensions.Logging.Abstractions;
using ChatService = BlazeHarness.Core.Chats.ChatService;
using McpConfigFile = BlazeHarness.Core.Mcp.Config.McpConfigFile;

namespace BlazeHarness.Core.Tests.Integration.Chats;

internal sealed class ChatServiceMcpTests : IAsyncDisposable
{
    private readonly ChatServiceRig _rig = new("bh-svc-mcp-", "ok");
    private readonly Mock<IMcpConnector> _connector = IMcpConnector.Mock();
    private readonly McpConfigFile _file;
    private readonly McpManager _manager;
    private readonly JsonFileStore<AppConfig> _config;
    private readonly PermissionDefaults _defaults;

    public ChatServiceMcpTests()
    {
        _file = new McpConfigFile(Path.Combine(_rig.Root, "mcp.json"), Mock.Logger<McpConfigFile>(), TimeProvider.System, watch: false);
        _manager = new McpManager(_file, _connector.Object, Mock.Logger<McpManager>(), TimeProvider.System);
        _config = new JsonFileStore<AppConfig>(Path.Combine(_rig.Root, "config.json"), NullLogger<JsonFileStore<AppConfig>>.Instance, TimeProvider.System, watch: false);
        _defaults = new PermissionDefaults(_config, _rig.Paths);
        _rig.Build(defaults: _defaults, mcp: _manager);
    }

    private ChatService Sut => _rig.Service;

    [Before(Test)]
    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await _file.SaveAsync("""{"mcpServers": {"files": {"command": "f", "alwaysLoad": true}, "off": {"command": "o", "disabled": true, "alwaysLoad": true}, "lazy": {"command": "l"}}}""", cancellationToken);
        var connection = IMcpConnection.Mock();
        connection.Closed.Returns(new TaskCompletionSource().Task);
        connection.ListToolsAsync(Any<CancellationToken>()).Returns([new McpToolInfo("read", "Reads.", """{"type":"object","properties":{}}""")]);
        _connector.ConnectAsync(Any<McpServerConfig>(), Any<CancellationToken>()).Returns(connection.Object);
    }

    public async ValueTask DisposeAsync()
    {
        _rig.Dispose();
        await _manager.DisposeAsync();
        _file.Dispose();
        _config.Dispose();
    }

    [Test]
    public async Task SendAsync_ServerOnByDefault_OffersItsToolsAndLeavesTheDisabledOneAlone(CancellationToken cancellationToken)
    {
        // Arrange
        var info = await Sut.CreateAsync(_rig.Work, cancellationToken);

        // Act
        await Sut.SendAsync(info.Id, "hi", TestTargets.Create("p", "m"), cancellationToken: cancellationToken);

        // Assert
        var toolNames = _rig.Client.Options[0]!.Tools!.Select(t => t.Name);
        await Assert.That(toolNames).Contains("files__read");
        await Assert.That(toolNames.Any(name => name.StartsWith("off__", StringComparison.Ordinal))).IsFalse();
        _connector.ConnectAsync(Any<McpServerConfig>(), Any<CancellationToken>()).WasCalled(Times.Once);
    }

    [Test]
    public async Task SendAsync_ServerWithoutAlwaysLoad_OffersTheSearchToolsAndDoesNotStartIt(CancellationToken cancellationToken)
    {
        // Arrange
        var info = await Sut.CreateAsync(_rig.Work, cancellationToken);

        // Act
        await Sut.SendAsync(info.Id, "hi", TestTargets.Create("p", "m"), cancellationToken: cancellationToken);

        // Assert
        var names = _rig.Client.Options[0]!.Tools!.Select(t => t.Name).ToList();
        await Assert.That(names)
            .Contains("find_tools")
            .And.Contains("use_tool")
            .And.DoesNotContain("lazy__read");
        await Assert.That(names[^1]).IsEqualTo("use_tool");
        _connector.ConnectAsync(Is<McpServerConfig>(c => c.Name == "files"), Any<CancellationToken>()).WasCalled(Times.Once);
    }

    [Test]
    public async Task SendAsync_ServerTurnedOffForTheChat_DoesNotOfferOrStartIt(CancellationToken cancellationToken)
    {
        // Arrange
        var info = await Sut.CreateAsync(_rig.Work, cancellationToken);
        await Sut.SetMcpServerAsync(info.Id, "files", enabled: false, cancellationToken: cancellationToken);

        // Act
        await Sut.SendAsync(info.Id, "hi", TestTargets.Create("p", "m"), cancellationToken: cancellationToken);

        // Assert
        await Assert.That(_rig.Client.Options[0]!.Tools!.Select(t => t.Name)).DoesNotContain("files__read");
        _connector.ConnectAsync(Any<McpServerConfig>(), Any<CancellationToken>()).WasNeverCalled();
    }

    [Test]
    public async Task SendAsync_ServerThatIsOffGloballyButOnForTheChat_OffersIt(CancellationToken cancellationToken)
    {
        // Arrange
        var info = await Sut.CreateAsync(_rig.Work, cancellationToken);
        await Sut.SetMcpServerAsync(info.Id, "off", enabled: true, cancellationToken: cancellationToken);

        // Act
        await Sut.SendAsync(info.Id, "hi", TestTargets.Create("p", "m"), cancellationToken: cancellationToken);

        // Assert
        await Assert.That(_rig.Client.Options[0]!.Tools!.Select(t => t.Name)).Contains("off__read");
    }

    [Test]
    public async Task SetMcpServerAsync_ChoiceThenNull_SavesAndClearsIt(CancellationToken cancellationToken)
    {
        // Arrange
        var info = await Sut.CreateAsync(_rig.Work, cancellationToken);
        var files = _manager.Statuses().Single(s => s.Config.Name == "files").Config;

        // Act
        await Sut.SetMcpServerAsync(info.Id, "files", enabled: false, cancellationToken: cancellationToken);
        var chosen = _rig.Store.Find(info.Id)!.McpServers;
        var effective = Sut.IsMcpServerEnabled(info.Id, files);
        await Sut.SetMcpServerAsync(info.Id, "files", enabled: null, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(chosen).IsEquivalentTo(new Dictionary<string, bool> { ["files"] = false });
        await Assert.That(effective).IsFalse();
        await Assert.That(_rig.Store.Find(info.Id)!.McpServers).IsNull();
        await Assert.That(Sut.IsMcpServerEnabled(info.Id, files)).IsTrue();
    }

    [Test]
    public async Task OpenAsync_ServerTheUserTrusts_IsTrustedByTheChatsPermissions(CancellationToken cancellationToken)
    {
        // Arrange
        var info = await Sut.CreateAsync(_rig.Work, cancellationToken);
#pragma warning disable IDISP001 // The service disposes the chats it opens.
        var chat = await Sut.OpenAsync(info.Id, cancellationToken: cancellationToken);
#pragma warning restore IDISP001
        await _defaults.SetMcpServerTrustedAsync("files", trusted: true, cancellationToken);

        // Assert
        await Assert.That(chat!.Permissions.TrustedMcpServer("files")).IsTrue();
        await Assert.That(chat.Permissions.TrustedMcpServer("off")).IsFalse();
    }
}

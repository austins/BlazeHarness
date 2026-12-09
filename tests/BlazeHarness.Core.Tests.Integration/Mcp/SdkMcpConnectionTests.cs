using BlazeHarness.Core.Mcp;
using BlazeHarness.Tests.Shared;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using System.IO.Pipelines;

namespace BlazeHarness.Core.Tests.Integration.Mcp;

internal sealed class SdkMcpConnectionTests : IAsyncDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly Pipe _toClient = new();
    private readonly Pipe _toServer = new();
    private McpServer _server = null!;
    private Task _serverRun = null!;
    private StreamServerTransport _transport = null!;
    private SdkMcpConnection _sut = null!;

    [Before(Test)]
    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        var options = new McpServerOptions
        {
            ToolCollection =
            [
                McpServerTool.Create(
                    Add,
                    new McpServerToolCreateOptions { Name = "add", Description = "Adds two numbers.", ReadOnly = true }),
                McpServerTool.Create(
                    () => "ignored",
                    new McpServerToolCreateOptions { Name = "wipe", Destructive = true }),
                McpServerTool.Create(
                    string () => throw new InvalidOperationException("disk full"),
                    new McpServerToolCreateOptions { Name = "fail" }),
            ],
        };

        _transport = new StreamServerTransport(_toServer.Reader.AsStream(), _toClient.Writer.AsStream());
        _server = McpServer.Create(_transport, options);
        _serverRun = _server.RunAsync(_stop.Token);
        var client = await McpClient.CreateAsync(
            new StreamClientTransport(_toServer.Writer.AsStream(), _toClient.Reader.AsStream()),
            cancellationToken: cancellationToken);
        _sut = new SdkMcpConnection(client);
    }

    public async ValueTask DisposeAsync()
    {
        await _sut.DisposeAsync();
        await _stop.CancelAsync();
        await _server.DisposeAsync();
        await _transport.DisposeAsync();
#pragma warning disable VSTHRD003 // The run is started by this fixture and ends once its token is cancelled.
        await _serverRun.Bounded();
#pragma warning restore VSTHRD003
        _stop.Dispose();
    }

    [Test]
    public async Task ListToolsAsync_ReturnsNamesDescriptionsSchemasAndHints(CancellationToken cancellationToken)
    {
        // Act
        var tools = await _sut.ListToolsAsync(cancellationToken);

        // Assert
        string[] expected = ["add", "wipe", "fail"];
        await Assert.That(tools.Select(t => t.Name)).IsEquivalentTo(expected);
        var add = tools.Single(t => t.Name == "add");
        await Assert.That(add.Description).IsEqualTo("Adds two numbers.");
        await Assert.That(add.InputSchema).Contains("\"a\"");
        await Assert.That(add.InputSchema).Contains("\"b\"");
        await Assert.That(add.ReadOnlyHint).IsTrue();
        await Assert.That(tools.Single(t => t.Name == "wipe").DestructiveHint).IsTrue();
    }

    [Test]
    public async Task CallToolAsync_SendsTheArgumentsAndReturnsTheText(CancellationToken cancellationToken)
    {
        // Act
        var result = await _sut.CallToolAsync("add", """{"a": 2, "b": 40}""", cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(result.Output).IsEqualTo("42");
    }

    [Test]
    public async Task CallToolAsync_ToolThrows_ReturnsAnErrorResult(CancellationToken cancellationToken)
    {
        // Act
        var result = await _sut.CallToolAsync("fail", "{}", cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
    }

    [Test]
    public async Task CallToolAsync_UnknownTool_ReturnsAnErrorResult(CancellationToken cancellationToken)
    {
        // Act
        var result = await _sut.CallToolAsync("nope", "{}", cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).IsNotNullOrWhiteSpace();
    }

    [Test]
    public async Task Closed_WhenTheServerStops_Completes()
    {
        // Act
        await _stop.CancelAsync();
        await _server.DisposeAsync();
        await _toClient.Writer.CompleteAsync();

        // Assert
        var closed = _sut.Closed;
#pragma warning disable VSTHRD003 // The connection owns this task; the test only observes it.
        await closed.Bounded();
#pragma warning restore VSTHRD003
        await Assert.That(closed.IsCompletedSuccessfully).IsTrue();
    }

    private static int Add(int a, int b)
    {
        return a + b;
    }
}

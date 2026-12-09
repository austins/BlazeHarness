using BlazeHarness.Core.Mcp;
using BlazeHarness.Tests.Shared;
using Microsoft.Extensions.Logging.Abstractions;

namespace BlazeHarness.Core.Tests.Integration.Mcp;

internal sealed class SdkMcpConnectorTests : IDisposable
{
    private const string EchoServer = """
        import sys, json
        for line in sys.stdin:
            m = json.loads(line)
            if 'id' not in m:
                continue
            method = m['method']
            if method == 'initialize':
                result = {'protocolVersion': m['params']['protocolVersion'], 'capabilities': {'tools': {}}, 'serverInfo': {'name': 'py', 'version': '1'}}
            elif method == 'tools/list':
                result = {'tools': [{'name': 'echo', 'description': 'Echoes text.', 'inputSchema': {'type': 'object', 'properties': {'text': {'type': 'string'}}}}]}
            elif method == 'tools/call':
                result = {'content': [{'type': 'text', 'text': 'echo:' + m['params']['arguments']['text']}]}
            else:
                sys.stdout.write(json.dumps({'jsonrpc': '2.0', 'id': m['id'], 'error': {'code': -32601, 'message': 'Method not found'}}) + '\n')
                sys.stdout.flush()
                continue
            sys.stdout.write(json.dumps({'jsonrpc': '2.0', 'id': m['id'], 'result': result}) + '\n')
            sys.stdout.flush()
        """;

    private const string PythonSkip = "Needs Python on PATH to act as a stdio MCP server.";
    private const string FailingServer = "import os, sys; sys.stderr.write('bad key ' + os.environ['API_KEY']); sys.exit(1)";

    private readonly TempFolder _temp = new("bh-mcp-stdio-");
    private readonly SdkMcpConnector _sut = new(NullLoggerFactory.Instance);

    public void Dispose()
    {
        _temp.Dispose();
    }

    [Test]
    [SkipUnless(PythonSkip, nameof(TestPython.IsAvailable), typeof(TestPython))]
    public async Task ConnectAsync_StdioServer_ListsAndCallsItsTools(CancellationToken cancellationToken)
    {
        // Arrange
        var script = Path.Combine(_temp.Root, "server.py");
        await File.WriteAllTextAsync(script, EchoServer, cancellationToken);
        using var timeout = Timeout(cancellationToken);

        // Act
        await using var connection = await _sut.ConnectAsync(Config(["-u", script]), timeout.Token);
        var tools = await connection.ListToolsAsync(cancellationToken).Bounded();
        var result = await connection.CallToolAsync("echo", """{"text":"hi"}""", cancellationToken).Bounded();

        // Assert
        var tool = await Assert.That(tools).HasSingleItem();
        await Assert.That(tool.Name).IsEqualTo("echo");
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(result.Output).IsEqualTo("echo:hi");
    }

    [Test]
    [SkipUnless(PythonSkip, nameof(TestPython.IsAvailable), typeof(TestPython))]
    public async Task ConnectAsync_ServerExitsWritingASetting_FailsWithoutRevealingTheValue(CancellationToken cancellationToken)
    {
        // Arrange
        var env = new Dictionary<string, string> { ["API_KEY"] = "topsecret-value" };
        using var timeout = Timeout(cancellationToken);

        // Act
        var act = async () => await _sut.ConnectAsync(Config(["-c", FailingServer], env), timeout.Token);

        // Assert
        var thrown = await Assert.That(act).Throws<McpConnectException>();

        // The stderr tail can arrive after the exit is noticed, so only the absence of the value is deterministic.
        await Assert.That(thrown!.Message).DoesNotContain("topsecret-value");
    }

    [Test]
    public async Task ConnectAsync_CommandDoesNotExist_ThrowsConnectException(CancellationToken cancellationToken)
    {
        // Arrange
        var config = Config([]) with { Command = Path.Combine(_temp.Root, "no-such-server") };

        // Act
        var act = async () => await _sut.ConnectAsync(config, cancellationToken).Bounded();

        // Assert
        await Assert.That(act).Throws<McpConnectException>();
    }

    /// <summary>
    /// Create a token that cancels after <see cref="TestTimeouts.Default"/>.
    /// </summary>
    /// <remarks>
    /// A connect bounded with <c>Bounded</c> keeps running after the timeout, and its server process then holds the temp folder open.
    /// Cancelling the connect makes the SDK stop the process.
    /// </remarks>
    /// <returns>The source of the token, for the test to dispose.</returns>
    private static CancellationTokenSource Timeout(CancellationToken cancellationToken)
    {
        var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TestTimeouts.Default);
        return timeout;
    }

    private McpServerConfig Config(string[] args, Dictionary<string, string>? env = null)
    {
        return new McpServerConfig("py", McpTransport.Stdio, TestPython.Command!, args, env ?? [], _temp.Root, null, new Dictionary<string, string>(), false);
    }
}

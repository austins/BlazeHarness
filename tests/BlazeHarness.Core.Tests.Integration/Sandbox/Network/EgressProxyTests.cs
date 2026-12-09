using BlazeHarness.Core.Sandbox.Network;
using BlazeHarness.Tests.Shared;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace BlazeHarness.Core.Tests.Integration.Sandbox.Network;

internal sealed class EgressProxyTests : IDisposable
{
    private readonly Mock<INetworkGate> _gate = INetworkGate.Mock();
    private readonly TcpListener _upstream = new(IPAddress.Loopback, 0);

    public EgressProxyTests()
    {
        _upstream.Start();
        _gate.RequestAsync(Any<string>(), Any<CancellationToken>()).Returns(NetworkAccess.Allow);
    }

    private int UpstreamPort => ((IPEndPoint)_upstream.LocalEndpoint).Port;

    public void Dispose()
    {
        _upstream.Dispose();
    }

    [Test]
    public async Task Connect_AllowedHost_TunnelsBytesBothWays(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = new EgressProxy(_gate.Object, TimeProvider.System, _ => true);
        var served = EchoOnceAsync();
        using var client = await ConnectAsync(sut);

        // Act
        var reply = await SendAsync(client, $"CONNECT localhost:{UpstreamPort} HTTP/1.1\r\nHost: localhost:{UpstreamPort}\r\n\r\n");
        await client.GetStream().WriteAsync("ping"u8.ToArray(), cancellationToken);
        var echoed = await ReadAllAsync(client);
        await served.Bounded();

        // Assert
        await Assert.That(reply).StartsWith("HTTP/1.1 200");
        await Assert.That(echoed).IsEqualTo("echo:ping");
        _gate.RequestAsync("localhost", Any<CancellationToken>()).WasCalled(Times.Once);
    }

    [Test]
    public async Task Get_AbsoluteUri_ForwardsInOriginFormAndReturnsTheResponse(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = new EgressProxy(_gate.Object, TimeProvider.System, _ => true);
        var received = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var served = ServeAsync(async stream =>
        {
            var buffer = new byte[4096];
            var read = await stream.ReadAsync(buffer, cancellationToken);
            received.SetResult(Encoding.ASCII.GetString(buffer, 0, read));
            await stream.WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nok"u8.ToArray(), cancellationToken);
        });
        using var client = await ConnectAsync(sut);

        // Act
        await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"GET http://localhost:{UpstreamPort}/a?b=1 HTTP/1.1\r\nHost: localhost:{UpstreamPort}\r\nProxy-Connection: keep-alive\r\n\r\n"), cancellationToken);
        var response = await ReadAllAsync(client);
        await served.Bounded();

        // Assert
        await Assert.That(response).StartsWith("HTTP/1.1 200 OK").And.EndsWith("ok");
        var forwarded = await received.Task.Bounded();
        await Assert.That(forwarded).StartsWith("GET /a?b=1 HTTP/1.1").And.DoesNotContain("Proxy-Connection");
    }

    [Test]
    public async Task Connect_RefusedByTheGate_Returns403WithoutConnecting()
    {
        // Arrange
        _gate.RequestAsync("localhost", Any<CancellationToken>()).Returns(NetworkAccess.Refuse("No."));
        using var sut = new EgressProxy(_gate.Object, TimeProvider.System, _ => true);
        using var client = await ConnectAsync(sut);

        // Act
        var reply = await SendAsync(client, $"CONNECT localhost:{UpstreamPort} HTTP/1.1\r\n\r\n");

        // Assert
        await Assert.That(reply).StartsWith("HTTP/1.1 403");
        await Assert.That(_upstream.Pending()).IsFalse();
    }

    [Test]
    public async Task Connect_AllowedHostOnANonPublicAddress_Returns403()
    {
        // Arrange
        using var sut = new EgressProxy(_gate.Object, TimeProvider.System);
        using var client = await ConnectAsync(sut);

        // Act
        var reply = await SendAsync(client, $"CONNECT localhost:{UpstreamPort} HTTP/1.1\r\n\r\n");

        // Assert
        await Assert.That(reply).StartsWith("HTTP/1.1 403");
        await Assert.That(_upstream.Pending()).IsFalse();
    }

    [Test]
    public async Task Request_Malformed_Returns400AndNeverAsksTheGate()
    {
        // Arrange
        using var sut = new EgressProxy(_gate.Object, TimeProvider.System, _ => true);
        using var client = await ConnectAsync(sut);

        // Act
        var reply = await SendAsync(client, "garbage\r\n\r\n");

        // Assert
        await Assert.That(reply).StartsWith("HTTP/1.1 400");
        _gate.RequestAsync(Any<string>(), Any<CancellationToken>()).WasNeverCalled();
    }

    [Test]
    public async Task Dispose_ClosesOpenTunnels(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = new EgressProxy(_gate.Object, TimeProvider.System, _ => true);
        var served = ServeAsync(async stream => _ = await stream.ReadAsync(new byte[1], cancellationToken));
        using var client = await ConnectAsync(sut);
        await Assert.That(await SendAsync(client, $"CONNECT localhost:{UpstreamPort} HTTP/1.1\r\n\r\n")).StartsWith("HTTP/1.1 200");

        // Act
#pragma warning disable IDISP017 // Disposing early is what is under test; the using disposes again, which must be harmless.
        sut.Dispose();
#pragma warning restore IDISP017
        // Aborting a tunnel closes it with a FIN or, on Linux, sometimes an RST; either one means it is closed.
        var rest = await ReadUntilClosedAsync(client);
        await served.Bounded();

        // Assert
        await Assert.That(rest).IsEmpty();
    }

    private static async Task<TcpClient> ConnectAsync(EgressProxy proxy)
    {
        var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, proxy.Port, TestContext.Current!.Execution.CancellationToken).AsTask().Bounded();
        return client;
    }

    /// <summary>
    /// Send a request and read the proxy's reply head through the terminating blank line.
    /// </summary>
    /// <param name="client">The connected proxy client.</param>
    /// <param name="request">The HTTP request to send.</param>
    private static async Task<string> SendAsync(TcpClient client, string request)
    {
#pragma warning disable IDISP001 // The stream belongs to the client, which the caller disposes.
        var stream = client.GetStream();
#pragma warning restore IDISP001
        await stream.WriteAsync(Encoding.ASCII.GetBytes(request), TestContext.Current!.Execution.CancellationToken);
        var head = new StringBuilder();
        var one = new byte[1];
        while (!head.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
        {
            var read = await stream.ReadAsync(one, TestContext.Current.Execution.CancellationToken).AsTask().Bounded();
            if (read == 0)
            {
                break;
            }

            head.Append((char)one[0]);
        }

        return head.ToString();
    }

    private static async Task<string> ReadAllAsync(TcpClient client)
    {
        using var reader = new StreamReader(client.GetStream(), Encoding.ASCII);
        return await reader.ReadToEndAsync(TestContext.Current!.Execution.CancellationToken).Bounded();
    }

    /// <summary>
    /// Read until the peer closes; an aborted connection can end with a FIN or, on Linux, a reset.
    /// </summary>
    /// <param name="client">The connected proxy client.</param>
    private static async Task<string> ReadUntilClosedAsync(TcpClient client)
    {
        try
        {
            return await ReadAllAsync(client);
        }
        catch (IOException ex) when (ex.InnerException is SocketException)
        {
            return string.Empty;
        }
    }

    private async Task ServeAsync(Func<NetworkStream, Task> handle)
    {
        using var peer = await _upstream.AcceptTcpClientAsync(TestContext.Current!.Execution.CancellationToken);
        await handle(peer.GetStream());
    }

    private Task EchoOnceAsync()
    {
        return ServeAsync(async stream =>
    {
        var buffer = new byte[16];
        var read = await stream.ReadAsync(buffer, TestContext.Current!.Execution.CancellationToken);
        await stream.WriteAsync(Encoding.ASCII.GetBytes("echo:" + Encoding.ASCII.GetString(buffer, 0, read)), TestContext.Current.Execution.CancellationToken);
    });
    }
}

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
        var served = EchoOnceAsync(cancellationToken);
        using var client = await ConnectAsync(sut, cancellationToken);

        // Act
        var reply = await SendAsync(client, $"CONNECT localhost:{UpstreamPort} HTTP/1.1\r\nHost: localhost:{UpstreamPort}\r\n\r\n", cancellationToken);
        await client.GetStream().WriteAsync("ping"u8.ToArray(), cancellationToken);
        var echoed = await ReadAllAsync(client, cancellationToken);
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
        Func<NetworkStream, Task> respond = async stream =>
        {
            var buffer = new byte[4096];
            var read = await stream.ReadAsync(buffer, cancellationToken);
            received.SetResult(Encoding.ASCII.GetString(buffer, 0, read));
            await stream.WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nok"u8.ToArray(), cancellationToken);
        };
        var served = ServeAsync(respond, cancellationToken);
        using var client = await ConnectAsync(sut, cancellationToken);

        // Act
        await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"GET http://localhost:{UpstreamPort}/a?b=1 HTTP/1.1\r\nHost: localhost:{UpstreamPort}\r\nProxy-Connection: keep-alive\r\n\r\n"), cancellationToken);
        var response = await ReadAllAsync(client, cancellationToken);
        await served.Bounded();

        // Assert
        await Assert.That(response).StartsWith("HTTP/1.1 200 OK").And.EndsWith("ok");
        var forwarded = await received.Task.Bounded();
        await Assert.That(forwarded).StartsWith("GET /a?b=1 HTTP/1.1").And.DoesNotContain("Proxy-Connection");
    }

    [Test]
    public async Task Connect_RefusedByTheGate_Returns403WithoutConnecting(CancellationToken cancellationToken)
    {
        // Arrange
        _gate.RequestAsync("localhost", Any<CancellationToken>()).Returns(NetworkAccess.Refuse("No."));
        using var sut = new EgressProxy(_gate.Object, TimeProvider.System, _ => true);
        using var client = await ConnectAsync(sut, cancellationToken);

        // Act
        var reply = await SendAsync(client, $"CONNECT localhost:{UpstreamPort} HTTP/1.1\r\n\r\n", cancellationToken);

        // Assert
        await Assert.That(reply).StartsWith("HTTP/1.1 403");
        await Assert.That(_upstream.Pending()).IsFalse();
    }

    [Test]
    public async Task Connect_AllowedHostOnANonPublicAddress_Returns403(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = new EgressProxy(_gate.Object, TimeProvider.System);
        using var client = await ConnectAsync(sut, cancellationToken);

        // Act
        var reply = await SendAsync(client, $"CONNECT localhost:{UpstreamPort} HTTP/1.1\r\n\r\n", cancellationToken);

        // Assert
        await Assert.That(reply).StartsWith("HTTP/1.1 403");
        await Assert.That(_upstream.Pending()).IsFalse();
    }

    [Test]
    public async Task Request_Malformed_Returns400AndNeverAsksTheGate(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = new EgressProxy(_gate.Object, TimeProvider.System, _ => true);
        using var client = await ConnectAsync(sut, cancellationToken);

        // Act
        var reply = await SendAsync(client, "garbage\r\n\r\n", cancellationToken);

        // Assert
        await Assert.That(reply).StartsWith("HTTP/1.1 400");
        _gate.RequestAsync(Any<string>(), Any<CancellationToken>()).WasNeverCalled();
    }

    [Test]
    public async Task Dispose_ClosesOpenTunnels(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = new EgressProxy(_gate.Object, TimeProvider.System, _ => true);
        var served = ServeAsync(async stream => _ = await stream.ReadAsync(new byte[1], cancellationToken), cancellationToken);
        using var client = await ConnectAsync(sut, cancellationToken);
        await Assert.That(await SendAsync(client, $"CONNECT localhost:{UpstreamPort} HTTP/1.1\r\n\r\n", cancellationToken)).StartsWith("HTTP/1.1 200");

        // Act
#pragma warning disable IDISP017 // Disposing early is what is under test; the using disposes again, which must be harmless.
        sut.Dispose();
#pragma warning restore IDISP017
        // Aborting a tunnel closes it with a FIN or, on Linux, sometimes an RST; either one means it is closed.
        var rest = await ReadUntilClosedAsync(client, cancellationToken);
        await served.Bounded();

        // Assert
        await Assert.That(rest).IsEmpty();
    }

    private static async Task<TcpClient> ConnectAsync(EgressProxy proxy, CancellationToken cancellationToken)
    {
        var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, proxy.Port, cancellationToken).AsTask().Bounded();
        return client;
    }

    /// <summary>
    /// Send a request and read the proxy's reply head through the terminating blank line.
    /// </summary>
    /// <param name="client">The connected proxy client.</param>
    /// <param name="request">The HTTP request to send.</param>
    /// <param name="cancellationToken">The token that stops the wait when the test is cancelled.</param>
    private static async Task<string> SendAsync(TcpClient client, string request, CancellationToken cancellationToken)
    {
#pragma warning disable IDISP001 // The stream belongs to the client, which the caller disposes.
        var stream = client.GetStream();
#pragma warning restore IDISP001
        await stream.WriteAsync(Encoding.ASCII.GetBytes(request), cancellationToken);
        var head = new StringBuilder();
        var one = new byte[1];
        while (!head.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
        {
            var read = await stream.ReadAsync(one, cancellationToken).AsTask().Bounded();
            if (read == 0)
            {
                break;
            }

            head.Append((char)one[0]);
        }

        return head.ToString();
    }

    private static async Task<string> ReadAllAsync(TcpClient client, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(client.GetStream(), Encoding.ASCII);
        return await reader.ReadToEndAsync(cancellationToken).Bounded();
    }

    /// <summary>
    /// Read until the peer closes; an aborted connection can end with a FIN or, on Linux, a reset.
    /// </summary>
    /// <param name="client">The connected proxy client.</param>
    /// <param name="cancellationToken">The token that stops the wait when the test is cancelled.</param>
    private static async Task<string> ReadUntilClosedAsync(TcpClient client, CancellationToken cancellationToken)
    {
        try
        {
            return await ReadAllAsync(client, cancellationToken);
        }
        catch (IOException ex) when (ex.InnerException is SocketException)
        {
            return string.Empty;
        }
    }

    private async Task ServeAsync(Func<NetworkStream, Task> handle, CancellationToken cancellationToken)
    {
        using var peer = await _upstream.AcceptTcpClientAsync(cancellationToken);
        await handle(peer.GetStream());
    }

    private Task EchoOnceAsync(CancellationToken cancellationToken)
    {
        Func<NetworkStream, Task> echo = async stream =>
        {
            var buffer = new byte[16];
            var read = await stream.ReadAsync(buffer, cancellationToken);
            await stream.WriteAsync(Encoding.ASCII.GetBytes("echo:" + Encoding.ASCII.GetString(buffer, 0, read)), cancellationToken);
        };
        return ServeAsync(echo, cancellationToken);
    }
}

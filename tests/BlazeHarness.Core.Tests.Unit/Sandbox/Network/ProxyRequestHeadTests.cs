using BlazeHarness.Core.Sandbox.Network;
using System.Text;

namespace BlazeHarness.Core.Tests.Unit.Sandbox.Network;

internal sealed class ProxyRequestHeadTests
{
    [Test]
    [Arguments("CONNECT Registry.NPMJS.org.:443 HTTP/1.1\r\nHost: registry.npmjs.org:443", "registry.npmjs.org", 443)]
    [Arguments("CONNECT [2001:db8::1]:8443 HTTP/1.1", "2001:db8::1", 8443)]
    public async Task TryParse_Connect_ReadsHostAndPort(string head, string host, int port)
    {
        // Act
        var parsed = ProxyRequestHead.TryParse(head);

        // Assert
        await Assert.That(parsed).IsNotNull();
        await Assert.That((parsed!.IsTunnel, parsed.Host, parsed.Port)).IsEqualTo((true, host, port));
    }

    [Test]
    public async Task TryParse_AbsoluteUri_RewritesToOriginFormAndDropsProxyHeaders()
    {
        // Arrange
        const string Head = "GET http://Example.com:8080/a/b?q=1 HTTP/1.1\r\nHost: example.com:8080\r\nProxy-Connection: keep-alive\r\nProxy-Authorization: Basic x\r\nAccept: */*";

        // Act
        var parsed = ProxyRequestHead.TryParse(Head);

        // Assert
        await Assert.That(parsed).IsNotNull();
        await Assert.That((parsed!.IsTunnel, parsed.Host, parsed.Port)).IsEqualTo((false, "example.com", 8080));
        var text = Encoding.ASCII.GetString(parsed.Forward);
        await Assert.That(text)
            .StartsWith("GET /a/b?q=1 HTTP/1.1\r\n")
            .And.Contains("Accept: */*")
            .And.Contains("Connection: close")
            .And.DoesNotContain("Proxy-")
            .And.DoesNotContain("http://");
    }

    [Test]
    public async Task TryParse_AbsoluteUriWithoutPort_UsesPort80()
    {
        // Act
        var parsed = ProxyRequestHead.TryParse("GET http://example.com HTTP/1.1\r\nHost: example.com");

        // Assert
        await Assert.That(parsed).IsNotNull();
        await Assert.That(parsed!.Port).IsEqualTo(80);
        await Assert.That(Encoding.ASCII.GetString(parsed.Forward)).StartsWith("GET / HTTP/1.1\r\n");
    }

    [Test]
    public async Task TryParse_SpoofedHostAndHopByHopHeaders_RewritesHostAndPreservesLatin1Bytes()
    {
        // Arrange
        var head = "GET http://allowed.example.com:8080/p HTTP/1.1\r\nHost: evil.example.net\r\nConnection: keep-alive, X-Hop\r\nX-Hop: drop-me\r\nX-Note: caf\u00e9";

        // Act
        var parsed = ProxyRequestHead.TryParse(head);

        // Assert
        await Assert.That(parsed).IsNotNull();
        var text = Encoding.Latin1.GetString(parsed!.Forward);
        await Assert.That(text)
            .Contains("\r\nHost: allowed.example.com:8080\r\n")
            .And.Contains("X-Note: caf\u00e9\r\n")
            .And.DoesNotContain("evil.example.net")
            .And.DoesNotContain("X-Hop");
    }

    [Test]
    [Arguments("GET /relative HTTP/1.1\r\nHost: example.com")]
    [Arguments("GET https://example.com/ HTTP/1.1")]
    [Arguments("CONNECT example.com HTTP/1.1")]
    [Arguments("CONNECT example.com:abc HTTP/1.1")]
    [Arguments("CONNECT example.com:99999 HTTP/1.1")]
    [Arguments("nonsense")]
    [Arguments("GET http://example.com/ SPDY/3")]
    public async Task TryParse_Unsupported_ReturnsNull(string head)
    {
        // Act
        var parsed = ProxyRequestHead.TryParse(head);

        // Assert
        await Assert.That(parsed).IsNull();
    }
}

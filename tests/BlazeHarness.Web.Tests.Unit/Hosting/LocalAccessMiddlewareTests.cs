using BlazeHarness.Web.Hosting;
using Microsoft.AspNetCore.Http;

namespace BlazeHarness.Web.Tests.Unit.Hosting;

internal sealed class LocalAccessMiddlewareTests
{
    private const int Port = 5555;

    private readonly LocalAccessMiddleware _sut;
    private bool _nextCalled;

    public LocalAccessMiddlewareTests()
    {
        _sut = new LocalAccessMiddleware(
            _ =>
            {
                _nextCalled = true;
                return Task.CompletedTask;
            },
            new AccessPolicy(AllowAnyHost: false));
    }

    [Test]
    public async Task InvokeAsync_ValidHost_CallsNext()
    {
        // Arrange
        var context = CreateContext("127.0.0.1:5555");

        // Act
        await _sut.InvokeAsync(context);

        // Assert
        await Assert.That(_nextCalled).IsTrue();
        await Assert.That(context.Response.StatusCode).IsEqualTo(200);
    }

    [Test]
    public async Task InvokeAsync_ValidRequest_SetsSecurityHeaders()
    {
        // Arrange
        var context = CreateContext("127.0.0.1:5555");

        // Act
        await _sut.InvokeAsync(context);

        // Assert
        var headers = context.Response.Headers;
        await Assert.That(headers.ContentSecurityPolicy.ToString()).IsEqualTo(LocalAccessMiddleware.PageContentSecurityPolicy);
        await Assert.That(headers.ContentSecurityPolicy.ToString()).Contains("frame-ancestors 'none'");
        await Assert.That(headers.XContentTypeOptions.ToString()).IsEqualTo("nosniff");
        await Assert.That(headers.XFrameOptions.ToString()).IsEqualTo("DENY");
        await Assert.That(headers["Referrer-Policy"].ToString()).IsEqualTo("no-referrer");
    }

    [Test]
    [Arguments("evil.com")]
    [Arguments("127.0.0.1:9999")]
    [Arguments("localhost")]
    [Arguments("127.0.0.1.evil.com:5555")]
    [Arguments("192.168.1.20:5555")]
    [Arguments("[::1]:5555")]
    public async Task InvokeAsync_UnexpectedHost_Returns403(string host)
    {
        // Arrange
        var context = CreateContext(host);

        // Act
        await _sut.InvokeAsync(context);

        // Assert
        await Assert.That(context.Response.StatusCode).IsEqualTo(403);
        await Assert.That(_nextCalled).IsFalse();
    }

    [Test]
#pragma warning disable S5332 // The middleware under test must handle plain http origins.
    [Arguments("http://evil.com")]
#pragma warning restore S5332
    [Arguments("null")]
    [Arguments("https://127.0.0.1:5555")]
    [Arguments("http://127.0.0.1:5556")]
    public async Task InvokeAsync_ForeignOrigin_Returns403(string origin)
    {
        // Arrange
        var context = CreateContext("127.0.0.1:5555", origin: origin);

        // Act
        await _sut.InvokeAsync(context);

        // Assert
        await Assert.That(context.Response.StatusCode).IsEqualTo(403);
        await Assert.That(_nextCalled).IsFalse();
    }

    [Test]
    public async Task InvokeAsync_SameOrigin_CallsNext()
    {
        // Arrange
        var context = CreateContext("localhost:5555", origin: "http://localhost:5555");

        // Act
        await _sut.InvokeAsync(context);

        // Assert
        await Assert.That(_nextCalled).IsTrue();
    }

    [Test]
    public async Task InvokeAsync_SignalRNegotiateWithoutOrigin_Returns403()
    {
        // Arrange
        var context = CreateContext("127.0.0.1:5555", path: "/_blazor/negotiate", method: "POST");

        // Act
        await _sut.InvokeAsync(context);

        // Assert
        await Assert.That(context.Response.StatusCode).IsEqualTo(403);
    }

    [Test]
    public async Task InvokeAsync_BlazorInitializersGetWithoutOrigin_CallsNext()
    {
        // Arrange
        var context = CreateContext("127.0.0.1:5555", path: "/_blazor/initializers");

        // Act
        await _sut.InvokeAsync(context);

        // Assert
        await Assert.That(_nextCalled).IsTrue();
    }

    [Test]
    [Arguments("192.168.1.20:5555")]
    [Arguments("[fe80::1]:5555")]
    [Arguments("localhost:5555")]
    public async Task InvokeAsync_IpHostWhenAllInterfaces_CallsNext(string host)
    {
        // Arrange
        var sut = CreateAllInterfaces();
        var context = CreateContext(host, origin: "http://" + host);

        // Act
        await sut.InvokeAsync(context);

        // Assert
        await Assert.That(_nextCalled).IsTrue();
    }

    [Test]
    [Arguments("evil.com:5555")]
    [Arguments("other:5555")]
    [Arguments("mypc.evil.com:5555")]
    [Arguments("mypc.lan.evil.com:5555")]
    [Arguments("evil.lan:5555")]
    [Arguments("192.168.1.20:9999")]
    [Arguments("192.168.1.20")]
    public async Task InvokeAsync_DomainOrWrongPortWhenAllInterfaces_Returns403(string host)
    {
        // Arrange
        var sut = CreateAllInterfaces();
        var context = CreateContext(host);

        // Act
        await sut.InvokeAsync(context);

        // Assert
        await Assert.That(context.Response.StatusCode).IsEqualTo(403);
        await Assert.That(_nextCalled).IsFalse();
    }

    [Test]
    [Arguments("mypc:5555")]
    [Arguments("MyPC:5555")]
    [Arguments("mypc.lan:5555")]
    [Arguments("mypc.local:5555")]
    [Arguments("mypc.home.arpa:5555")]
    public async Task InvokeAsync_MachineNameWhenAllInterfaces_CallsNext(string host)
    {
        // Arrange
        var sut = CreateAllInterfaces();
        var context = CreateContext(host);

        // Act
        await sut.InvokeAsync(context);

        // Assert
        await Assert.That(_nextCalled).IsTrue();
    }

    [Test]
    public async Task InvokeAsync_MachineNameWhenLoopbackOnly_Returns403()
    {
        // Arrange
        var sut = new LocalAccessMiddleware(_ => Task.CompletedTask, new AccessPolicy(AllowAnyHost: false) { MachineName = "mypc" });
        var context = CreateContext("mypc:5555");

        // Act
        await sut.InvokeAsync(context);

        // Assert
        await Assert.That(context.Response.StatusCode).IsEqualTo(403);
    }

    [Test]
    public async Task InvokeAsync_OriginDiffersFromHostWhenAllInterfaces_Returns403()
    {
        // Arrange
        var sut = CreateAllInterfaces();
#pragma warning disable S5332 // The middleware under test must handle plain http origins.
        var context = CreateContext("192.168.1.20:5555", origin: "http://192.168.1.21:5555");
#pragma warning restore S5332

        // Act
        await sut.InvokeAsync(context);

        // Assert
        await Assert.That(context.Response.StatusCode).IsEqualTo(403);
    }

    private static DefaultHttpContext CreateContext(
        string host,
        string? origin = null,
        string path = "/",
        string method = "GET")
    {
        var context = new DefaultHttpContext();
        context.Connection.LocalPort = Port;
        context.Request.Method = method;
        context.Request.Host = new HostString(host);
        context.Request.Path = path;
        context.Response.Body = new MemoryStream();
        if (origin is not null)
        {
            context.Request.Headers.Origin = origin;
        }

        return context;
    }

    private LocalAccessMiddleware CreateAllInterfaces()
    {
        return new(
        _ =>
        {
            _nextCalled = true;
            return Task.CompletedTask;
        },
        new AccessPolicy(AllowAnyHost: true) { MachineName = "mypc" });
    }
}

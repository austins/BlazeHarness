using BlazeHarness.Core;
using BlazeHarness.Core.Chats;
using BlazeHarness.Tests.Shared;
using BlazeHarness.Web.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Logging.Abstractions;

namespace BlazeHarness.Web.Tests.Integration.Hosting;

internal sealed class AttachmentEndpointsTests : IDisposable
{
    private readonly TempFolder _temp = new("bh-endpoint-");
    private readonly ChatStore _store;
    private readonly ChatService _service;

    public AttachmentEndpointsTests()
    {
        _store = new ChatStore(new AppPaths(_temp.Root, _temp.Root), NullLoggerFactory.Instance, TimeProvider.System);
        _service = new ChatService(_store, (_, _) => throw new NotSupportedException(), NullLoggerFactory.Instance, TimeProvider.System);
    }

    [Test]
    public async Task Serve_SavedTextFile_IsSentAsPlainTextThatCannotBeSniffedOrRun(CancellationToken cancellationToken)
    {
        // Arrange
        var info = await _service.CreateAsync(cancellationToken: cancellationToken);
        await using var content = new MemoryStream("<script>alert(1)</script>"u8.ToArray());
        var file = await _service.SaveAttachmentAsync(info.Id, "page.html", content, cancellationToken);
        var context = new DefaultHttpContext();

        // Act
        var result = AttachmentEndpoints.Serve(info.Id, file!.Id, _service, context);

        // Assert
        await Assert.That(result).IsTypeOf<PhysicalFileHttpResult>();
        await Assert.That(((PhysicalFileHttpResult)result).ContentType).IsEqualTo("text/plain; charset=utf-8");
        await Assert.That(context.Response.Headers.XContentTypeOptions.ToString()).IsEqualTo("nosniff");
        await Assert.That(context.Response.Headers.ContentSecurityPolicy.ToString()).StartsWith("sandbox");
    }

    [Test]
    public async Task Serve_UnknownChat_IsNotFound()
    {
        // Act
        var result = AttachmentEndpoints.Serve("nope", "0123abcd", _service, new DefaultHttpContext());

        // Assert
        await Assert.That(result).IsTypeOf<NotFound>();
    }

    [Test]
    public async Task Serve_UnknownOrMalformedAttachmentId_IsNotFound(CancellationToken cancellationToken)
    {
        // Arrange
        var info = await _service.CreateAsync(cancellationToken: cancellationToken);

        // Act
        var missing = AttachmentEndpoints.Serve(info.Id, "0123abcd", _service, new DefaultHttpContext());
        var traversal = AttachmentEndpoints.Serve(info.Id, "..", _service, new DefaultHttpContext());

        // Assert
        await Assert.That(missing).IsTypeOf<NotFound>();
        await Assert.That(traversal).IsTypeOf<NotFound>();
    }

    [Test]
    public async Task ServeFolderImage_ImageInTheChatFolder_IsServedAndOtherFilesAreNot(CancellationToken cancellationToken)
    {
        // Arrange
        var folder = Path.Combine(_temp.Root, "work");
        Directory.CreateDirectory(folder);
        await File.WriteAllBytesAsync(Path.Combine(folder, "a.png"), [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1], cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(folder, "secret.txt"), "secret", cancellationToken);
        var info = await _service.CreateAsync(folder, cancellationToken);
        var context = new DefaultHttpContext();

        // Act
        var image = AttachmentEndpoints.ServeFolderImage(info.Id, "a.png", _service, context);
        var text = AttachmentEndpoints.ServeFolderImage(info.Id, "secret.txt", _service, new DefaultHttpContext());
        var escaped = AttachmentEndpoints.ServeFolderImage(info.Id, "../a.png", _service, new DefaultHttpContext());
        var none = AttachmentEndpoints.ServeFolderImage(info.Id, null, _service, new DefaultHttpContext());

        // Assert
        await Assert.That(image).IsTypeOf<PhysicalFileHttpResult>();
        await Assert.That(((PhysicalFileHttpResult)image).ContentType).IsEqualTo("image/png");
        await Assert.That(context.Response.Headers.XContentTypeOptions.ToString()).IsEqualTo("nosniff");
        await Assert.That(text).IsTypeOf<NotFound>();
        await Assert.That(escaped).IsTypeOf<NotFound>();
        await Assert.That(none).IsTypeOf<NotFound>();
    }

    [Test]
    public async Task FileAddressOf_PathWithSpecialCharacters_IsEscaped()
    {
        // Act
        var address = AttachmentEndpoints.FileAddressOf("s1", "my dir/a&b.png");

        // Assert
        await Assert.That(address).IsEqualTo("api/chats/s1/files?path=my%20dir%2Fa%26b.png");
    }

    [Test]
    public async Task AddressOf_IdsWithSpecialCharacters_AreEscaped()
    {
        // Act
        var address = AttachmentEndpoints.AddressOf("a/b", "c d");

        // Assert
        await Assert.That(address).IsEqualTo("api/chats/a%2Fb/attachments/c%20d");
    }

    public void Dispose()
    {
        _service.Dispose();
        _store.Dispose();
        _temp.Dispose();
    }
}

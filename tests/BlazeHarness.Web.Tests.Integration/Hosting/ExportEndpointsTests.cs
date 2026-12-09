using BlazeHarness.Core;
using BlazeHarness.Core.Chats;
using BlazeHarness.Core.Chats.Export;
using BlazeHarness.Tests.Shared;
using BlazeHarness.Web.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Logging.Abstractions;

namespace BlazeHarness.Web.Tests.Integration.Hosting;

internal sealed class ExportEndpointsTests : IDisposable
{
    private readonly TempFolder _temp = new("bh-export-endpoint-");
    private readonly ChatStore _store;
    private readonly ChatService _service;

    public ExportEndpointsTests()
    {
        _store = new ChatStore(new AppPaths(_temp.Root, _temp.Root), NullLoggerFactory.Instance, TimeProvider.System);
        _service = new ChatService(_store, (_, _) => throw new NotSupportedException(), NullLoggerFactory.Instance, TimeProvider.System);
    }

    [Test]
    [Arguments("json", "application/json; charset=utf-8", ".json")]
    [Arguments("md", "text/markdown; charset=utf-8", ".md")]
    [Arguments(null, "text/markdown; charset=utf-8", ".md")]
    [Arguments("anything-else", "text/markdown; charset=utf-8", ".md")]
    public async Task ServeAsync_KnownChat_SendsTheFormatAsADownloadThatCannotBeSniffed(string? format, string contentType, string extension, CancellationToken cancellationToken)
    {
        // Arrange
        var info = await _service.CreateAsync(cancellationToken: cancellationToken);
        var context = new DefaultHttpContext();

        // Act
        var result = await ExportEndpoints.ServeAsync(info.Id, format, _service, context, cancellationToken);

        // Assert
        await Assert.That(result).IsTypeOf<FileContentHttpResult>();
        var file = (FileContentHttpResult)result;
        await Assert.That(file.ContentType).IsEqualTo(contentType);
        await Assert.That(file.FileDownloadName).EndsWith(extension);
        await Assert.That(file.FileContents.Length).IsPositive();
        await Assert.That(context.Response.Headers.XContentTypeOptions.ToString()).IsEqualTo("nosniff");
    }

    [Test]
    public async Task ServeAsync_UnknownChat_IsNotFoundAndSetsNoDownloadHeaders(CancellationToken cancellationToken)
    {
        // Arrange
        var context = new DefaultHttpContext();

        // Act
        var result = await ExportEndpoints.ServeAsync("nope", "json", _service, context, cancellationToken);

        // Assert
        await Assert.That(result).IsTypeOf<NotFound>();
        await Assert.That(context.Response.Headers.XContentTypeOptions.ToString()).IsEmpty();
    }

    [Test]
    [Arguments(ExportFormat.Json, "api/chats/abc/export?format=json")]
    [Arguments(ExportFormat.Markdown, "api/chats/abc/export?format=md")]
    public async Task AddressOf_Format_ProducesARelativeLinkTheRouteAccepts(ExportFormat format, string expected)
    {
        // Act
        var address = ExportEndpoints.AddressOf("abc", format);

        // Assert
        await Assert.That(address).IsEqualTo(expected);
    }

    [Test]
    public async Task AddressOf_IdWithSpecialCharacters_IsEscaped()
    {
        // Act
        var address = ExportEndpoints.AddressOf("a/b?c", ExportFormat.Json);

        // Assert
        await Assert.That(address).IsEqualTo("api/chats/a%2Fb%3Fc/export?format=json");
    }

    public void Dispose()
    {
        _service.Dispose();
        _store.Dispose();
        _temp.Dispose();
    }
}

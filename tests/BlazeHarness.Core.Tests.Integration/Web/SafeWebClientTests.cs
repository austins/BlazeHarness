using BlazeHarness.Core.Web;
using BlazeHarness.Core.Web.Content;
using BlazeHarness.Tests.Shared;
using BlazeHarness.Tests.Shared.Office;
using System.Globalization;
using System.Net;
using System.Web;

namespace BlazeHarness.Core.Tests.Integration.Web;

internal sealed class SafeWebClientTests : IDisposable
{
    private readonly HttpListener _listener;
    private readonly string _prefix;
    private readonly CancellationTokenSource _stop = new();

    public SafeWebClientTests()
    {
        var (listener, port) = LocalHttpListener.Start("127.0.0.1");
        _listener = listener;
        _prefix = $"http://127.0.0.1:{port}/";
        _ = Task.Run(ServeAsync, _stop.Token);
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Close();
        _stop.Dispose();
    }

    [Test]
    public async Task FetchAsync_Loopback_RefusedByDefault(CancellationToken cancellationToken)
    {
        // Arrange
        // Act
        var act = async () =>
        {
            using var sut = new SafeWebClient();
            await sut.FetchAsync(new Uri(_prefix + "ok"), cancellationToken);
        };

        // Assert
        await Assert.That(act).Throws<Exception>();
    }

    [Test]
    public async Task FetchAsync_Page_ReturnsBodyAndType(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = new SafeWebClient(_ => true);

        // Act
        var response = await sut.FetchAsync(new Uri(_prefix + "ok"), cancellationToken);

        // Assert
        await Assert.That(response.Status).IsEqualTo(200);
        await Assert.That(response.ContentType).IsEqualTo("text/html");
        await Assert.That(System.Text.Encoding.UTF8.GetString(response.Body)).Contains("hello");
    }

    [Test]
    public async Task FetchAsync_SameSiteRedirect_IsFollowed(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = new SafeWebClient(_ => true);

        // Act
        var response = await sut.FetchAsync(new Uri(_prefix + "same"), cancellationToken);

        // Assert
        await Assert.That(response.FinalUri.AbsolutePath).IsEqualTo("/ok");
    }

    [Test]
    public async Task FetchAsync_CrossSiteRedirect_IsReturnedNotFollowed(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = new SafeWebClient(_ => true);

        // Act
        var response = await sut.FetchAsync(new Uri(_prefix + "cross"), cancellationToken);

        // Assert
        await Assert.That(response.RedirectTo).IsEqualTo(new Uri("http://localhost:1/elsewhere"));
    }

    [Test]
    public async Task FetchAsync_OversizedPage_IsTruncated(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = new SafeWebClient(_ => true);

        // Act
        var response = await sut.FetchAsync(new Uri(_prefix + "big"), cancellationToken);

        // Assert
        await Assert.That(response.Truncated).IsTrue();
        await Assert.That(response.Body.Length).IsEqualTo(SafeWebClient.MaxPageBytes);
    }

    [Test]
    [Arguments("application/pdf")]
    [Arguments("application/vnd.openxmlformats-officedocument.wordprocessingml.document")]
    public async Task FetchAsync_DocumentOverPageLimit_IsNotTruncated(string contentType, CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = new SafeWebClient(_ => true);

        // Act
        var response = await sut.FetchAsync(new Uri($"{_prefix}doc?mb=12&type={Uri.EscapeDataString(contentType)}"), cancellationToken);

        // Assert
        await Assert.That(response.Truncated).IsFalse();
        await Assert.That(response.Body.Length).IsEqualTo(12 * 1024 * 1024);
    }

    [Test]
    [Arguments("application/pdf")]
    [Arguments("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet")]
    public async Task FetchAsync_OversizedDocument_IsTruncatedAtTheDocumentLimit(string contentType, CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = new SafeWebClient(_ => true);

        // Act
        var response = await sut.FetchAsync(new Uri($"{_prefix}doc?mb=34&type={Uri.EscapeDataString(contentType)}"), cancellationToken);

        // Assert
        await Assert.That(response.Truncated).IsTrue();
        await Assert.That(response.Body.Length).IsEqualTo(SafeWebClient.MaxDocumentBytes);
    }

    [Test]
    public async Task FetchAsync_Request_AsksForOfficeDocuments(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = new SafeWebClient(_ => true);

        // Act
        var response = await sut.FetchAsync(new Uri(_prefix + "accept"), cancellationToken);

        // Assert
        var accept = System.Text.Encoding.UTF8.GetString(response.Body);
        await Assert.That(accept).Contains("application/pdf")
            .And.Contains("wordprocessingml.document")
            .And.Contains("spreadsheetml.sheet")
            .And.Contains("presentationml.presentation");
    }

    [Test]
    public async Task FetchAsync_BodyReadStalls_ThrowsWebFetchException(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = new SafeWebClient(_ => true, idleTimeout: TimeSpan.FromMilliseconds(150));

        // Act
        var act = async () => { await sut.FetchAsync(new Uri(_prefix + "stall-body"), cancellationToken); };

        // Assert
        await Assert.That(act).Throws<WebFetchException>().WithMessageContaining("took too long", StringComparison.Ordinal);
    }

    [Test]
    [Arguments("docx")]
    [Arguments("docx-octet")]
    public async Task FetchAndExtract_WordDocument_ReturnsItsText(string route, CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = new SafeWebClient(_ => true);
        var extractor = new ContentExtractor(new PdfPigTextExtractor(), new OpenXmlTextExtractor());

        // Act
        var response = await sut.FetchAsync(new Uri(_prefix + route), cancellationToken);
        var document = extractor.Extract(response, cancellationToken);

        // Assert
        await Assert.That(document.Text).Contains("Served over HTTP");
    }

    private async Task ServeAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException)
            {
                return;
            }

            var response = context.Response;
            switch (context.Request.Url!.AbsolutePath)
            {
                case "/same":
                    response.StatusCode = 302;
                    response.RedirectLocation = "/ok";
                    break;
                case "/cross":
                    response.StatusCode = 302;
                    response.RedirectLocation = "http://localhost:1/elsewhere";
                    break;
                case "/big":
                    response.ContentType = "text/html";
                    await WriteChunksAsync(response, 12);
                    break;
                case "/doc":
                    var query = HttpUtility.ParseQueryString(context.Request.Url.Query);
                    response.ContentType = query["type"];
                    await WriteChunksAsync(response, int.Parse(query["mb"]!, CultureInfo.InvariantCulture));
                    break;
                case "/accept":
                    response.ContentType = "text/plain";
                    await response.OutputStream.WriteAsync(System.Text.Encoding.UTF8.GetBytes(context.Request.Headers["Accept"] ?? string.Empty), _stop.Token);
                    break;
                case "/stall-body":
                    response.ContentType = "text/html";
                    response.SendChunked = true;
                    await response.OutputStream.WriteAsync("<p>start"u8.ToArray(), _stop.Token);
                    await response.OutputStream.FlushAsync(_stop.Token);
                    try
                    {
                        await Task.Delay(TimeSpan.FromSeconds(5), _stop.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }

                    break;
                case "/docx":
                case "/docx-octet":
                    var docx = OfficeFiles.Word([OfficeFiles.Paragraph("Served over HTTP")]);
                    response.ContentType = context.Request.Url.AbsolutePath == "/docx"
                        ? "application/vnd.openxmlformats-officedocument.wordprocessingml.document"
                        : "application/octet-stream";
                    await response.OutputStream.WriteAsync(docx, _stop.Token);
                    break;
                default:
                    response.ContentType = "text/html";
                    await response.OutputStream.WriteAsync("<p>hello</p>"u8.ToArray(), _stop.Token);
                    break;
            }

            response.Close();
        }
    }

    private async Task WriteChunksAsync(HttpListenerResponse response, int megabytes)
    {
        var chunk = new byte[1024 * 1024];
        try
        {
            for (var i = 0; i < megabytes; i++)
            {
                await response.OutputStream.WriteAsync(chunk, _stop.Token);
            }
        }
        catch (Exception ex) when (ex is HttpListenerException or IOException or OperationCanceledException)
        {
            // The client stops reading once the cap is reached.
        }
    }
}

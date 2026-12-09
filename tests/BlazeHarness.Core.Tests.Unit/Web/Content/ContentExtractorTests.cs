using BlazeHarness.Core.Web;
using BlazeHarness.Core.Web.Content;
using System.Text;

namespace BlazeHarness.Core.Tests.Unit.Web.Content;

internal sealed class ContentExtractorTests
{
    private static readonly Uri Address = new("https://example.com/page");

    private readonly Mock<IPdfTextExtractor> _pdf = IPdfTextExtractor.Mock();
    private readonly Mock<IOfficeTextExtractor> _office = IOfficeTextExtractor.Mock();
    private readonly ContentExtractor _sut;

    public ContentExtractorTests()
    {
        _sut = new ContentExtractor(_pdf.Object, _office.Object);
    }

    [Test]
    public async Task Extract_Html_ConvertsToMarkdown(CancellationToken cancellationToken)
    {
        // Act
        var result = _sut.Extract(Response("text/html", "<html><head><title>T</title></head><body><h1>Hi</h1></body></html>"), cancellationToken);

        // Assert
        await Assert.That(result.Title).IsEqualTo("T");
        await Assert.That(result.Text).Contains("# Hi");
    }

    [Test]
    public async Task Extract_Json_IsReadAsTrimmedText(CancellationToken cancellationToken)
    {
        // Act
        var result = _sut.Extract(Response("application/json", "\uFEFF  {\"a\":1}\n"), cancellationToken);

        // Assert
        await Assert.That(result.Text).IsEqualTo("{\"a\":1}");
        await Assert.That(result.Notice).IsNull();
    }

    [Test]
    public async Task Extract_TextWithCharset_DecodesWithIt(CancellationToken cancellationToken)
    {
        // Arrange
        var body = Encoding.Latin1.GetBytes("caf\u00e9");

        // Act
        var result = _sut.Extract(new FetchResponse(Address, 200, "text/plain", "iso-8859-1", body, Truncated: false), cancellationToken);

        // Assert
        await Assert.That(result.Text).IsEqualTo("caf\u00e9");
    }

    [Test]
    public async Task Extract_UnknownCharset_FallsBackToUtf8(CancellationToken cancellationToken)
    {
        // Act
        var result = _sut.Extract(new FetchResponse(Address, 200, "text/plain", "no-such-charset", Encoding.UTF8.GetBytes("caf\u00e9"), Truncated: false), cancellationToken);

        // Assert
        await Assert.That(result.Text).IsEqualTo("caf\u00e9");
    }

    [Test]
    public async Task Extract_TruncatedText_AddsNotice(CancellationToken cancellationToken)
    {
        // Act
        var result = _sut.Extract(Response("text/plain", "partial", truncated: true), cancellationToken);

        // Assert
        await Assert.That(result.Notice).Contains("cut off");
    }

    [Test]
    public async Task Extract_NoContentTypeButHtml_IsReadAsPage(CancellationToken cancellationToken)
    {
        // Act
        var result = _sut.Extract(Response(null, "<!DOCTYPE html><html><body><h2>Sniffed</h2></body></html>"), cancellationToken);

        // Assert
        await Assert.That(result.Text).Contains("## Sniffed");
    }

    [Test]
    public async Task Extract_NoContentTypeAndBinary_Throws(CancellationToken cancellationToken)
    {
        // Act
        var act = () => _sut.Extract(new FetchResponse(Address, 200, null, null, [1, 0, 2, 3], Truncated: false), cancellationToken);

        // Assert
        await Assert.That(act).Throws<WebFetchException>().WithMessageMatching("*'unknown'*");
    }

    [Test]
    public async Task Extract_Image_Throws(CancellationToken cancellationToken)
    {
        // Act
        var act = () => _sut.Extract(Response("image/png", "x"), cancellationToken);

        // Assert
        await Assert.That(act).Throws<WebFetchException>().WithMessageMatching("*'image/png'*");
    }

    [Test]
    public async Task Extract_PdfBySignature_GoesToThePdfReader(CancellationToken cancellationToken)
    {
        // Arrange
        var body = Encoding.ASCII.GetBytes("%PDF-1.7 ...");
        var expected = new ExtractedDocument("Doc", "text", []);
        _pdf.Extract(body, Any<CancellationToken>()).Returns(expected);

        // Act
        var result = _sut.Extract(new FetchResponse(Address, 200, "application/octet-stream", null, body, Truncated: false), cancellationToken);

        // Assert
        await Assert.That(result).IsSameReferenceAs(expected);
    }

    [Test]
    public async Task Extract_TruncatedPdf_Throws(CancellationToken cancellationToken)
    {
        // Act
        var act = () => _sut.Extract(Response("application/pdf", "%PDF-1.7", truncated: true), cancellationToken);

        // Assert
        await Assert.That(act).Throws<WebFetchException>().WithMessageMatching("*too large*");
        _pdf.Extract(Any<byte[]>(), Any<CancellationToken>()).WasNeverCalled();
    }

    [Test]
    [Arguments("application/vnd.openxmlformats-officedocument.wordprocessingml.document")]
    [Arguments("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet")]
    [Arguments("application/vnd.openxmlformats-officedocument.presentationml.presentation")]
    public async Task Extract_OfficeContentType_GoesToTheOfficeReader(string contentType, CancellationToken cancellationToken)
    {
        // Arrange
        var body = new byte[] { 1, 2, 3 };
        var expected = new ExtractedDocument("Doc", "text", []);
        _office.Extract(body, Any<CancellationToken>()).Returns(expected);

        // Act
        var result = _sut.Extract(new FetchResponse(Address, 200, contentType, null, body, Truncated: false), cancellationToken);

        // Assert
        await Assert.That(result).IsSameReferenceAs(expected);
    }

    [Test]
    [Arguments("application/octet-stream")]
    [Arguments("application/zip")]
    [Arguments(null)]
    public async Task Extract_ZipBodyWithGenericType_GoesToTheOfficeReader(string? contentType, CancellationToken cancellationToken)
    {
        // Arrange
        var body = new byte[] { (byte)'P', (byte)'K', 3, 4, 0 };
        var expected = new ExtractedDocument("Doc", "text", []);
        _office.Extract(body, Any<CancellationToken>()).Returns(expected);

        // Act
        var result = _sut.Extract(new FetchResponse(Address, 200, contentType, null, body, Truncated: false), cancellationToken);

        // Assert
        await Assert.That(result).IsSameReferenceAs(expected);
    }

    [Test]
    public async Task Extract_TruncatedOfficeDocument_Throws(CancellationToken cancellationToken)
    {
        // Act
        var act = () => _sut.Extract(Response("application/vnd.openxmlformats-officedocument.wordprocessingml.document", "PK", truncated: true), cancellationToken);

        // Assert
        await Assert.That(act).Throws<WebFetchException>().WithMessageMatching("*too large*");
        _office.Extract(Any<byte[]>(), Any<CancellationToken>()).WasNeverCalled();
    }

    [Test]
    public async Task Extract_OctetStreamThatIsNotAZip_Throws(CancellationToken cancellationToken)
    {
        // Act
        var act = () => _sut.Extract(Response("application/octet-stream", "plain bytes"), cancellationToken);

        // Assert
        await Assert.That(act).Throws<WebFetchException>().WithMessageMatching("*Office documents*'application/octet-stream'*");
        _office.Extract(Any<byte[]>(), Any<CancellationToken>()).WasNeverCalled();
    }

    [Test]
    public async Task Extract_ZipSignatureWithHtmlType_IsStillHtml(CancellationToken cancellationToken)
    {
        // Act
        var result = _sut.Extract(Response("text/html", "PK\u0003\u0004<p>Hi</p>"), cancellationToken);

        // Assert
        await Assert.That(result.Text).Contains("Hi");
        _office.Extract(Any<byte[]>(), Any<CancellationToken>()).WasNeverCalled();
    }

    private static FetchResponse Response(string? contentType, string body, bool truncated = false)
    {
        return new FetchResponse(Address, 200, contentType, null, Encoding.UTF8.GetBytes(body), truncated);
    }
}

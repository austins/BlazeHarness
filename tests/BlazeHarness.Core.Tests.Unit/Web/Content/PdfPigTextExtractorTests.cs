using BlazeHarness.Core.Web;
using BlazeHarness.Core.Web.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace BlazeHarness.Core.Tests.Unit.Web.Content;

internal sealed class PdfPigTextExtractorTests
{
    private readonly PdfPigTextExtractor _sut = new();

    [Test]
    public async Task Extract_Pdf_ReturnsPageText(CancellationToken cancellationToken)
    {
        // Act
        var result = _sut.Extract(Pdf("Hello world"), cancellationToken);

        // Assert
        await Assert.That(result.Text).Contains("Hello world");
    }

    [Test]
    [Arguments(new byte[] { 0 })]
    [Arguments(new byte[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 })]
    [Arguments(new byte[] { (byte)'\r', (byte)'\n', (byte)' ', (byte)'\t' })]
    public async Task Extract_PaddingAfterEndOfFileMarker_StillReadsTheText(byte[] padding, CancellationToken cancellationToken)
    {
        // Arrange
        var pdf = Pdf("Hello world").Concat(padding).ToArray();

        // Act
        var result = _sut.Extract(pdf, cancellationToken);

        // Assert
        await Assert.That(result.Text).Contains("Hello world");
    }

    [Test]
    [Arguments(512)]
    [Arguments(4096)]
    [Arguments(100_000)]
    public async Task Extract_LongNulPaddingAfterEndOfFileMarker_StillReadsTheText(int length, CancellationToken cancellationToken)
    {
        // Arrange
        var pdf = Pdf("Hello world").Concat(new byte[length]).ToArray();

        // Act
        var result = _sut.Extract(pdf, cancellationToken);

        // Assert
        await Assert.That(result.Text).Contains("Hello world");
    }

    [Test]
    public async Task Extract_PdfWithoutText_Throws(CancellationToken cancellationToken)
    {
        // Arrange
        using var builder = new PdfDocumentBuilder();
        builder.AddPage(595, 842);

        // Act
        var act = () => _sut.Extract(builder.Build(), cancellationToken);

        // Assert
        await Assert.That(act).Throws<WebFetchException>().WithMessageContaining("no text", StringComparison.Ordinal);
    }

    [Test]
    public async Task Extract_NotAPdf_Throws(CancellationToken cancellationToken)
    {
        // Act
        var act = () => _sut.Extract([1, 2, 3, 4], cancellationToken);

        // Assert
        await Assert.That(act).Throws<WebFetchException>().WithMessageContaining("could not be read", StringComparison.Ordinal);
    }

    [Test]
    public async Task Extract_MorePagesThanTheLimit_StopsWithANotice(CancellationToken cancellationToken)
    {
        // Arrange
        using var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        for (var i = 0; i < PdfPigTextExtractor.MaxPages + 1; i++)
        {
            builder.AddPage(200, 200).AddText("page", 12, new PdfPoint(10, 100), font);
        }

        // Act
        var result = _sut.Extract(builder.Build(), cancellationToken);

        // Assert
        await Assert.That(result.Notice).Contains($"first {PdfPigTextExtractor.MaxPages} of {PdfPigTextExtractor.MaxPages + 1}");
    }

    private static byte[] Pdf(string text)
    {
        using var builder = new PdfDocumentBuilder();
        var page = builder.AddPage(595, 842);
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        page.AddText(text, 12, new PdfPoint(50, 700), font);
        return builder.Build();
    }
}

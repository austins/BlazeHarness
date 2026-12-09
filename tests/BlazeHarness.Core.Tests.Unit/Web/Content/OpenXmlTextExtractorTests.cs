using BlazeHarness.Core.Web;
using BlazeHarness.Core.Web.Content;
using BlazeHarness.Tests.Shared.Office;
using System.Buffers.Binary;
using System.IO.Compression;

namespace BlazeHarness.Core.Tests.Unit.Web.Content;

internal sealed class OpenXmlTextExtractorTests
{
    private readonly OpenXmlTextExtractor _sut = new();

    [Test]
    public async Task Extract_Word_ReturnsTitleAndText(CancellationToken cancellationToken)
    {
        // Arrange
        var file = OfficeFiles.Word([OfficeFiles.Paragraph("Hello")], title: " My doc ");

        // Act
        var result = _sut.Extract(file, cancellationToken);

        // Assert
        await Assert.That(result.Title).IsEqualTo("My doc");
        await Assert.That(result.Text).IsEqualTo("Hello");
        await Assert.That(result.Notice).IsNull();
    }

    [Test]
    public async Task Extract_Spreadsheet_ReturnsSheets(CancellationToken cancellationToken)
    {
        // Arrange
        var file = OfficeFiles.Spreadsheet([("S", false, [OfficeFiles.Row(OfficeFiles.InlineCell("A1", "x"))])]);

        // Act
        var result = _sut.Extract(file, cancellationToken);

        // Assert
        await Assert.That(result.Text).Contains("## S");
        await Assert.That(result.Text).Contains("| x |");
    }

    [Test]
    public async Task Extract_Presentation_ReturnsSlides(CancellationToken cancellationToken)
    {
        // Arrange
        var file = OfficeFiles.Presentation([new SlideSpec("Title", ["Body"])]);

        // Act
        var result = _sut.Extract(file, cancellationToken);

        // Assert
        await Assert.That(result.Text).Contains("## Slide 1: Title");
        await Assert.That(result.Text).Contains("- Body");
        await Assert.That(result.Headings).HasSingleItem();
    }

    [Test]
    public async Task Extract_DocumentWithoutText_Throws(CancellationToken cancellationToken)
    {
        // Arrange
        var file = OfficeFiles.Word([OfficeFiles.Paragraph(" ")]);

        // Act
        var act = () => _sut.Extract(file, cancellationToken);

        // Assert
        await Assert.That(act).Throws<WebFetchException>().WithMessageMatching("*no text*");
    }

    [Test]
    public async Task Extract_OldOfficeFormat_ThrowsWithAHint(CancellationToken cancellationToken)
    {
        // Act
        var act = () => _sut.Extract([0xD0, 0xCF, 0x11, 0xE0, 0, 0], cancellationToken);

        // Assert
        await Assert.That(act).Throws<WebFetchException>().WithMessageMatching("*password-protected or in an old*");
    }

    [Test]
    public async Task Extract_NotAZipFile_Throws(CancellationToken cancellationToken)
    {
        // Act
        var act = () => _sut.Extract([1, 2, 3, 4], cancellationToken);

        // Assert
        await Assert.That(act).Throws<WebFetchException>().WithMessageMatching("*could not be read*");
    }

    [Test]
    public async Task Extract_ZipWithoutOfficeParts_Throws(CancellationToken cancellationToken)
    {
        // Act
        var act = () => _sut.Extract(OfficeFiles.ZipWithEntry("readme.txt"), cancellationToken);

        // Assert
        await Assert.That(act).Throws<WebFetchException>().WithMessageMatching("*not a Word, Excel or PowerPoint*");
    }

    [Test]
    public async Task Extract_SpreadsheetAndPresentation_ReturnTheirTitles(CancellationToken cancellationToken)
    {
        // Arrange
        var sheet = OfficeFiles.Spreadsheet([("S", false, [OfficeFiles.Row(OfficeFiles.InlineCell("A1", "x"))])], title: "Budget");
        var slides = OfficeFiles.Presentation([new SlideSpec("T", ["Body"])], title: "Deck");

        // Act
        var sheetResult = _sut.Extract(sheet, cancellationToken);
        var slidesResult = _sut.Extract(slides, cancellationToken);

        // Assert
        await Assert.That(sheetResult.Title).IsEqualTo("Budget");
        await Assert.That(slidesResult.Title).IsEqualTo("Deck");
    }

    [Test]
    public async Task Extract_PresentationWithoutSlides_Throws(CancellationToken cancellationToken)
    {
        // Act
        var act = () => _sut.Extract(OfficeFiles.Presentation([]), cancellationToken);

        // Assert
        await Assert.That(act).Throws<WebFetchException>().WithMessageMatching("*no text*");
    }

    [Test]
    public async Task Extract_ZipWithTooManyEntries_Throws(CancellationToken cancellationToken)
    {
        // Arrange
        var file = OfficeFiles.ZipWithEntries(OpenXmlTextExtractor.MaxEntries + 1);

        // Act
        var act = () => _sut.Extract(file, cancellationToken);

        // Assert
        await Assert.That(act).Throws<WebFetchException>().WithMessageMatching("*too large*");
    }

    [Test]
    public async Task Extract_ZipThatUnpacksToTooMuch_Throws(CancellationToken cancellationToken)
    {
        // Arrange
        var file = OfficeFiles.ZipWithLargeEntry(OpenXmlTextExtractor.MaxUncompressedBytes + 1);

        // Act
        var act = () => _sut.Extract(file, cancellationToken);

        // Assert
        await Assert.That(act).Throws<WebFetchException>().WithMessageMatching("*too large*");
    }

    [Test]
    public async Task Extract_VeryLongDocument_StopsWithANotice(CancellationToken cancellationToken)
    {
        // Arrange
        var text = new string('x', 10_000);
        var paragraphs = Enumerable.Range(0, 300).Select(_ => OfficeFiles.Paragraph(text));
        var file = OfficeFiles.Word(paragraphs);

        // Act
        var result = _sut.Extract(file, cancellationToken);

        // Assert
        await Assert.That(result.Notice).Contains("characters");
        await Assert.That(result.Text.Length).IsLessThan(2_100_000);
    }

    [Test]
    public async Task Extract_WordPartWithBrokenXml_Throws(CancellationToken cancellationToken)
    {
        var file = OfficeFiles.WithBrokenEntry(OfficeFiles.Word([OfficeFiles.Paragraph("text")]), "word/document.xml");

        // Act
        var act = () => _sut.Extract(file, cancellationToken);

        // Assert
        await Assert.That(act).Throws<WebFetchException>().WithMessageMatching("*could not be read*");
    }

    [Test]
    public async Task Extract_DeeplyNestedWordPart_ThrowsInsteadOfOverflowingTheStack(CancellationToken cancellationToken)
    {
        // Arrange
        var file = WithNestedRun(OfficeFiles.Word([OfficeFiles.Paragraph("text")]), 100_000);

        // Act
        var act = () => _sut.Extract(file, cancellationToken);

        // Assert
        await Assert.That(act).Throws<WebFetchException>().WithMessageMatching("*nested too deeply*");
    }

    [Test]
    public async Task Extract_NestingBelowTheLimit_ReadsTheText(CancellationToken cancellationToken)
    {
        // Arrange
        var file = WithNestedRun(OfficeFiles.Word([OfficeFiles.Paragraph("text")]), 100);

        // Act
        var result = _sut.Extract(file, cancellationToken);

        // Assert
        await Assert.That(result.Text).IsEqualTo("text");
    }

    [Test]
    public async Task Extract_EntriesSharingOnePayload_Throws(CancellationToken cancellationToken)
    {
        // Arrange
        var file = WithRepeatedEntry(10);

        // Act
        var act = () => _sut.Extract(file, cancellationToken);

        // Assert
        await Assert.That(act).Throws<WebFetchException>().WithMessageMatching("*could not be read*");
    }

    [Test]
    public async Task Extract_Cancelled_ThrowsOperationCanceled()
    {
        // Arrange
        var file = OfficeFiles.Word([OfficeFiles.Paragraph("Hello")]);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        // Act
        var act = () => _sut.Extract(file, cts.Token);

        // Assert
        await Assert.That(act).Throws<OperationCanceledException>();
    }

    /// <summary>
    /// Builds a zip whose central directory lists one stored entry <paramref name="copies"/> times, every copy pointing at the same data.
    /// </summary>
    /// <param name="copies">How many times to list the entry.</param>
    private static byte[] WithRepeatedEntry(int copies)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var writer = new StreamWriter(archive.CreateEntry("part.xml", CompressionLevel.NoCompression).Open());
            writer.Write("<a>" + new string('x', 1_000) + "</a>");
        }

        var zip = stream.ToArray();
        const int endRecordLength = 22;
        var end = zip.AsSpan(zip.Length - endRecordLength);
        var directorySize = BinaryPrimitives.ReadInt32LittleEndian(end[12..]);
        var directoryOffset = BinaryPrimitives.ReadInt32LittleEndian(end[16..]);
        var record = zip.AsSpan(directoryOffset, directorySize).ToArray();

        var newEnd = end.ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(newEnd.AsSpan(8), (ushort)copies);
        BinaryPrimitives.WriteUInt16LittleEndian(newEnd.AsSpan(10), (ushort)copies);
        BinaryPrimitives.WriteInt32LittleEndian(newEnd.AsSpan(12), directorySize * copies);
        return [.. zip.AsSpan(0, directoryOffset), .. Enumerable.Repeat(record, copies).SelectMany(bytes => bytes), .. newEnd];
    }

    /// <summary>
    /// Wraps the first run of a Word file's body in <paramref name="depth"/> nested tracked insertions.
    /// </summary>
    /// <param name="file">The Word file.</param>
    /// <param name="depth">How many elements to nest the run in.</param>
    private static byte[] WithNestedRun(byte[] file, int depth)
    {
        using var stream = new MemoryStream();
        stream.Write(file);
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = archive.GetEntry("word/document.xml")!;
            string xml;
            using (var reader = new StreamReader(entry.Open()))
            {
                xml = reader.ReadToEnd();
            }

            entry.Delete();
            var start = xml.IndexOf("<w:r>", StringComparison.Ordinal);
            var end = xml.IndexOf("</w:r>", start, StringComparison.Ordinal) + "</w:r>".Length;
            var open = string.Concat(Enumerable.Repeat("<w:ins w:id=\"1\" w:author=\"a\">", depth));
            var close = string.Concat(Enumerable.Repeat("</w:ins>", depth));
            using var writer = new StreamWriter(archive.CreateEntry("word/document.xml").Open());
            writer.Write(xml[..start] + open + xml[start..end] + close + xml[end..]);
        }

        return stream.ToArray();
    }
}

using BlazeHarness.Core.Web.Content.Office;
using BlazeHarness.Tests.Shared.Office;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace BlazeHarness.Core.Tests.Unit.Web.Content.Office;

internal sealed class WordTextReaderTests
{
    [Test]
    public async Task Read_HeadingStyle_BecomesMarkdownHeading(CancellationToken cancellationToken)
    {
        // Arrange
        var file = OfficeFiles.Word(
            [OfficeFiles.Paragraph("Intro", "Heading1"), OfficeFiles.Paragraph("Body text"), OfficeFiles.Paragraph("Sub", "Heading2")],
            new Dictionary<string, string> { ["Heading1"] = "heading 1", ["Heading2"] = "Heading 2" });

        // Act
        var output = Read(file, cancellationToken);

        // Assert
        await Assert.That(output.ToString()).IsEqualTo("# Intro\n\nBody text\n\n## Sub");
        await Assert.That(output.Headings).IsEquivalentTo(["# Intro", "## Sub"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Read_LocalizedStyleWithOutlineLevel_UsesTheOutlineLevel(CancellationToken cancellationToken)
    {
        // Arrange
        var file = OfficeFiles.Word([OfficeFiles.Paragraph("Kapitel", "Custom", outlineLevel: 1)]);

        // Act
        var output = Read(file, cancellationToken);

        // Assert
        await Assert.That(output.ToString()).IsEqualTo("## Kapitel");
    }

    [Test]
    public async Task Read_ListItems_AreBulletsWithIndent(CancellationToken cancellationToken)
    {
        // Arrange
        var file = OfficeFiles.Word([OfficeFiles.Paragraph("One", listLevel: 0), OfficeFiles.Paragraph("Nested", listLevel: 1), OfficeFiles.Paragraph("After")]);

        // Act
        var output = Read(file, cancellationToken);

        // Assert
        await Assert.That(output.ToString()).IsEqualTo("- One\n  - Nested\n\nAfter");
    }

    [Test]
    public async Task Read_Table_BecomesMarkdownTable(CancellationToken cancellationToken)
    {
        // Arrange
        var file = OfficeFiles.Word([OfficeFiles.WordTable(["Name", "Age"], ["Ann", "30"])]);

        // Act
        var output = Read(file, cancellationToken);

        // Assert
        await Assert.That(output.ToString()).IsEqualTo("| Name | Age |\n| --- | --- |\n| Ann | 30 |");
    }

    [Test]
    public async Task Read_EmptyParagraphs_AreSkipped(CancellationToken cancellationToken)
    {
        // Arrange
        var file = OfficeFiles.Word([OfficeFiles.Paragraph("  "), OfficeFiles.Paragraph("Text")]);

        // Act
        var output = Read(file, cancellationToken);

        // Assert
        await Assert.That(output.ToString()).IsEqualTo("Text");
    }

    [Test]
    public async Task Read_TitleStyle_IsAHeadingOne(CancellationToken cancellationToken)
    {
        // Arrange
        var file = OfficeFiles.Word([OfficeFiles.Paragraph("My report", "Title")], new Dictionary<string, string> { ["Title"] = "Title" });

        // Act
        var output = Read(file, cancellationToken);

        // Assert
        await Assert.That(output.ToString()).IsEqualTo("# My report");
    }

    [Test]
    public async Task Read_ContentControl_IsReadThrough(CancellationToken cancellationToken)
    {
        // Arrange
#pragma warning disable S3220 // The SDK's element constructors take params children; the IEnumerable overload it reports is not the intended call.
        var file = OfficeFiles.Word([new W.SdtBlock(new W.SdtContentBlock(OfficeFiles.Paragraph("Inside a control")))]);
#pragma warning restore S3220

        // Act
        var output = Read(file, cancellationToken);

        // Assert
        await Assert.That(output.ToString()).IsEqualTo("Inside a control");
    }

    [Test]
    public async Task Read_TabAndBreak_BecomeTabAndSpace(CancellationToken cancellationToken)
    {
        // Arrange
        var file = OfficeFiles.Word([OfficeFiles.RawParagraph(new W.Run(new W.Text("a"), new W.TabChar(), new W.Text("b"), new W.Break(), new W.Text("c")))]);

        // Act
        var output = Read(file, cancellationToken);

        // Assert
        await Assert.That(output.ToString()).IsEqualTo("a\tb c");
    }

    [Test]
    public async Task Read_AlternateContent_IsNotRepeatedFromItsFallback(CancellationToken cancellationToken)
    {
        // Arrange
        var content = new AlternateContent(
#pragma warning disable S3220 // The SDK's element constructors take params children; the IEnumerable overload it reports is not the intended call.
            new AlternateContentChoice(new W.Run(new W.Text("choice"))) { Requires = "wps" },
            new AlternateContentFallback(new W.Run(new W.Text("fallback"))));
#pragma warning restore S3220
        var file = OfficeFiles.Word([OfficeFiles.RawParagraph(content)]);

        // Act
        var output = Read(file, cancellationToken);

        // Assert
        await Assert.That(output.ToString()).IsEqualTo("choice");
    }

    [Test]
    public async Task Read_TableCellWithSeveralParagraphs_JoinsThemWithASpace(CancellationToken cancellationToken)
    {
        // Arrange
        var cell = new W.TableCell(OfficeFiles.Paragraph("one"), OfficeFiles.Paragraph("two"));
#pragma warning disable S3220 // The SDK's element constructors take params children; the IEnumerable overload it reports is not the intended call.
        var file = OfficeFiles.Word([new W.Table(new W.TableRow(cell, new W.TableCell(OfficeFiles.Paragraph("x"))))]);
#pragma warning restore S3220

        // Act
        var output = Read(file, cancellationToken);

        // Assert
        await Assert.That(output.ToString()).Contains("| one two | x |");
    }

    [Test]
    public async Task Read_Document_WithoutABody_WritesNothing(CancellationToken cancellationToken)
    {
        // Arrange
        var file = OfficeFiles.Word([]);

        // Act
        var output = Read(file, cancellationToken);

        // Assert
        await Assert.That(output.ToString()).IsEmpty();
    }

    private static OfficeTextBuilder Read(byte[] file, CancellationToken cancellationToken)
    {
        using var stream = new MemoryStream(file);
        using var document = WordprocessingDocument.Open(stream, false);
        var output = new OfficeTextBuilder();
        WordTextReader.Read(document, output, cancellationToken);
        return output;
    }
}

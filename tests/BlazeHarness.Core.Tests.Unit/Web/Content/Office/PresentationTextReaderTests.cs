using BlazeHarness.Core.Web.Content.Office;
using BlazeHarness.Tests.Shared.Office;
using DocumentFormat.OpenXml.Packaging;

namespace BlazeHarness.Core.Tests.Unit.Web.Content.Office;

internal sealed class PresentationTextReaderTests
{
    [Test]
    public async Task Read_Slides_HaveTitleBodyAndNotes(CancellationToken cancellationToken)
    {
        // Arrange
        var file = OfficeFiles.Presentation(
        [
            new SlideSpec("Welcome", ["First point", "Second point"], "Say hello"),
            new SlideSpec(Lines: ["Only body"]),
        ]);

        // Act
        var output = Read(file, cancellationToken);

        // Assert
        await Assert.That(output.ToString()).IsEqualTo("## Slide 1: Welcome\n\n- First point\n- Second point\n\nNotes: Say hello\n\n## Slide 2\n\n- Only body");
        await Assert.That(output.Headings).IsEquivalentTo(["## Slide 1: Welcome", "## Slide 2"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Read_Table_BecomesMarkdownTable(CancellationToken cancellationToken)
    {
        // Arrange
        var file = OfficeFiles.Presentation([new SlideSpec("Data", Table: [["A", "B"], ["1", "2"]])]);

        // Act
        var output = Read(file, cancellationToken);

        // Assert
        await Assert.That(output.ToString()).Contains("| A | B |\n| --- | --- |\n| 1 | 2 |");
    }

    [Test]
    public async Task Read_GroupedShape_IsReadToo(CancellationToken cancellationToken)
    {
        // Arrange
        var file = OfficeFiles.Presentation([new SlideSpec(Lines: ["Inside a group"], Grouped: true)]);

        // Act
        var output = Read(file, cancellationToken);

        // Assert
        await Assert.That(output.ToString()).Contains("- Inside a group");
    }

    [Test]
    public async Task Read_NoSlides_WritesNothing(CancellationToken cancellationToken)
    {
        // Arrange
        var file = OfficeFiles.Presentation([]);

        // Act
        var output = Read(file, cancellationToken);

        // Assert
        await Assert.That(output.ToString()).IsEmpty();
    }

    private static OfficeTextBuilder Read(byte[] file, CancellationToken cancellationToken)
    {
        using var stream = new MemoryStream(file);
        using var document = PresentationDocument.Open(stream, false);
        var output = new OfficeTextBuilder();
        PresentationTextReader.Read(document, output, cancellationToken);
        return output;
    }
}

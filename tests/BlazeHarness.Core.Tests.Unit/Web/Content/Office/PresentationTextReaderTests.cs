using BlazeHarness.Core.Web.Content.Office;
using BlazeHarness.Tests.Shared.Office;
using DocumentFormat.OpenXml.Packaging;

namespace BlazeHarness.Core.Tests.Unit.Web.Content.Office;

internal sealed class PresentationTextReaderTests
{
    [Test]
    public async Task Read_Slides_HaveTitleBodyAndNotes()
    {
        // Arrange
        var file = OfficeFiles.Presentation(
        [
            new SlideSpec("Welcome", ["First point", "Second point"], "Say hello"),
            new SlideSpec(Lines: ["Only body"]),
        ]);

        // Act
        var output = Read(file);

        // Assert
        await Assert.That(output.ToString()).IsEqualTo("## Slide 1: Welcome\n\n- First point\n- Second point\n\nNotes: Say hello\n\n## Slide 2\n\n- Only body");
        await Assert.That(output.Headings).IsEquivalentTo(["## Slide 1: Welcome", "## Slide 2"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Read_Table_BecomesMarkdownTable()
    {
        // Arrange
        var file = OfficeFiles.Presentation([new SlideSpec("Data", Table: [["A", "B"], ["1", "2"]])]);

        // Act
        var output = Read(file);

        // Assert
        await Assert.That(output.ToString()).Contains("| A | B |\n| --- | --- |\n| 1 | 2 |");
    }

    [Test]
    public async Task Read_GroupedShape_IsReadToo()
    {
        // Arrange
        var file = OfficeFiles.Presentation([new SlideSpec(Lines: ["Inside a group"], Grouped: true)]);

        // Act
        var output = Read(file);

        // Assert
        await Assert.That(output.ToString()).Contains("- Inside a group");
    }

    [Test]
    public async Task Read_NoSlides_WritesNothing()
    {
        // Arrange
        var file = OfficeFiles.Presentation([]);

        // Act
        var output = Read(file);

        // Assert
        await Assert.That(output.ToString()).IsEmpty();
    }

    private static OfficeTextBuilder Read(byte[] file)
    {
        using var stream = new MemoryStream(file);
        using var document = PresentationDocument.Open(stream, false);
        var output = new OfficeTextBuilder();
        PresentationTextReader.Read(document, output, TestContext.Current!.Execution.CancellationToken);
        return output;
    }
}

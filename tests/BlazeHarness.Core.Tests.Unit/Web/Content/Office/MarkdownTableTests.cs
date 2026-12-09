using BlazeHarness.Core.Web.Content.Office;

namespace BlazeHarness.Core.Tests.Unit.Web.Content.Office;

internal sealed class MarkdownTableTests
{
    [Test]
    public async Task Render_Rows_UsesTheFirstRowAsHeader()
    {
        // Act
        var result = MarkdownTable.Render([["Name", "Age"], ["Ann", "30"]]);

        // Assert
        await Assert.That(result).IsEqualTo("| Name | Age |\n| --- | --- |\n| Ann | 30 |");
    }

    [Test]
    public async Task Render_ShortRow_IsPadded()
    {
        // Act
        var result = MarkdownTable.Render([["A", "B"], ["x"]]);

        // Assert
        await Assert.That(result).EndsWith("| x |  |");
    }

    [Test]
    public async Task Render_PipeAndNewline_AreEscapedOrFlattened()
    {
        // Act
        var result = MarkdownTable.Render([["a|b"], ["line1\r\nline2"]]);

        // Assert
        await Assert.That(result).Contains("a\\|b");
        await Assert.That(result).Contains("line1 line2");
    }

    [Test]
    public async Task Render_NoCells_ReturnsEmpty()
    {
        // Act
        var result = MarkdownTable.Render([[]]);

        // Assert
        await Assert.That(result).IsEmpty();
    }
}

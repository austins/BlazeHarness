using BlazeHarness.Web.Services;

namespace BlazeHarness.Web.Tests.Unit.Services;

internal sealed class StreamingMarkdownTests
{
    private const string Document = "# Title\n\nFirst paragraph with **bold**.\n\n```csharp\nvar a = 1;\n\nvar b = 2;\n```\n\n- one\n- two\n\nLast paragraph.";

    private readonly MarkdownRenderer _renderer = new();

    [Test]
    public async Task Render_TextArrivingInChunks_MatchesParsingTheWholeText()
    {
        // Arrange
        var sut = new StreamingMarkdown(_renderer);
        var text = new System.Text.StringBuilder();

        // Act
        foreach (var chunk in Document.Chunk(7))
        {
            text.Append(chunk);
            sut.Render(text.ToString());
        }

        // Assert
        await Assert.That(sut.Settled + sut.Tail).IsEqualTo(_renderer.ToHtml(Document));
    }

    [Test]
    public async Task Render_BlankLineInsideCodeFence_DoesNotSplitTheBlock()
    {
        // Arrange
        var sut = new StreamingMarkdown(_renderer);

        // Act
        sut.Render("```\nline one\n\nline two\n");
        var html = sut.Settled + sut.Tail;

        // Assert
        await Assert.That(html).Contains("line one");
        await Assert.That(html).Contains("line two");
        await Assert.That(html.Split("<pre>").Length).IsEqualTo(2);
    }

    [Test]
    public async Task Render_TextThatShrinks_StartsOver()
    {
        // Arrange
        var sut = new StreamingMarkdown(_renderer);
        sut.Render("first\n\nsecond\n\nthird");

        // Act
        sut.Render("fresh");

        // Assert
        await Assert.That(sut.Settled + sut.Tail).IsEqualTo(_renderer.ToHtml("fresh"));
    }

    [Test]
    public async Task Render_BlankLineAfterWhichTextContinues_KeepsSettledHtmlStable()
    {
        // Arrange
        var sut = new StreamingMarkdown(_renderer);
        sut.Render("first\n\nsec");
        var settled = sut.Settled;

        // Act
        sut.Render("first\n\nsecond word");

        // Assert
        await Assert.That(sut.Settled).IsSameReferenceAs(settled);
        await Assert.That(sut.Settled).Contains("first");
        await Assert.That(sut.Tail).Contains("second word");
    }

    [Test]
    public async Task Render_FenceOfOtherKindInsideFence_DoesNotEndTheBlock()
    {
        // Arrange
        var sut = new StreamingMarkdown(_renderer);

        // Act
        sut.Render("```\n~~~\n\nstill code\n");

        // Assert
        await Assert.That(sut.Settled).IsEmpty();
        await Assert.That(sut.Tail).Contains("still code");
    }

    [Test]
    public async Task Render_ShorterFenceInsideLongerFence_DoesNotEndTheBlock()
    {
        // Arrange
        var sut = new StreamingMarkdown(_renderer);

        // Act
        sut.Render("````\n```\n\nstill code\n");

        // Assert
        await Assert.That(sut.Settled).IsEmpty();
    }

    [Test]
    public async Task Render_ClosedFence_AllowsSettlingAfterIt()
    {
        // Arrange
        var sut = new StreamingMarkdown(_renderer);

        // Act
        sut.Render("~~~\ncode\n~~~\n\nafter");

        // Assert
        await Assert.That(sut.Settled).Contains("code");
        await Assert.That(sut.Tail).Contains("after");
    }

    [Test]
    public async Task Render_InlineTripleBackticksWithMoreBackticksOnSameLine_DoesNotOpenCodeFence()
    {
        // Arrange
        var sut = new StreamingMarkdown(_renderer);
        const string Markdown = "```inline``` text\n\nnext paragraph";

        // Act
        sut.Render(Markdown);

        // Assert
        await Assert.That(sut.Settled).Contains("<code>inline</code> text");
        await Assert.That(sut.Settled + sut.Tail).IsEqualTo(_renderer.ToHtml(Markdown));
    }

    [Test]
    public async Task Render_IndentedBackticksAndThreeSpaceFences_FollowCommonMarkFenceRules()
    {
        // Arrange
        var sut = new StreamingMarkdown(_renderer);
        const string Markdown = "   ```txt\n    ```\n\nstill inside\n   ```\n\noutside";

        // Act
        sut.Render(Markdown);

        // Assert
        await Assert.That(sut.Settled).Contains("still inside");
        await Assert.That(sut.Tail).Contains("outside");
        await Assert.That(sut.Settled + sut.Tail).IsEqualTo(_renderer.ToHtml(Markdown));
    }

    [Test]
    public async Task Render_FenceIndentedUnderAListItem_StaysOneBlockAcrossItsBlankLine()
    {
        // Arrange
        var sut = new StreamingMarkdown(_renderer);
        const string Markdown = "- step\n    ```sh\n    one\n\n    two\n    ```\n\nafter";

        // Act
        sut.Render(Markdown);

        // Assert
        await Assert.That(sut.Settled).Contains("one");
        await Assert.That(sut.Settled).Contains("two");
        await Assert.That(sut.Tail).Contains("after");
        await Assert.That(sut.Settled + sut.Tail).IsEqualTo(_renderer.ToHtml(Markdown));
    }
}

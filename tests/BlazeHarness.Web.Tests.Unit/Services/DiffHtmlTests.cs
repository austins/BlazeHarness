using BlazeHarness.Core.Diff;
using BlazeHarness.Web.Services;

namespace BlazeHarness.Web.Tests.Unit.Services;

internal sealed class DiffHtmlTests
{
    [Test]
    public async Task Mark_PlainText_WrapsTheRange()
    {
        // Act
        var html = DiffHtml.Mark("let total = 1;", [new TextRange(4, 5)], "w");

        // Assert
        await Assert.That(html).IsEqualTo("let <mark class=\"w\">total</mark> = 1;");
    }

    [Test]
    public async Task Mark_RangeAcrossATag_ClosesAndReopensTheMark()
    {
        // Arrange
        const string Html = "<span class=\"tok-keyword\">let</span> total";

        // Act
        var html = DiffHtml.Mark(Html, [new TextRange(1, 5)], "w");

        // Assert
        await Assert.That(html).IsEqualTo("<span class=\"tok-keyword\">l<mark class=\"w\">et</mark></span><mark class=\"w\"> to</mark>tal");
    }

    [Test]
    public async Task Mark_EntityCountsAsOneCharacter()
    {
        // Act
        var html = DiffHtml.Mark("a &amp; b &lt; c", [new TextRange(4, 1)], "w");

        // Assert
        await Assert.That(html).IsEqualTo("a &amp; <mark class=\"w\">b</mark> &lt; c");
    }

    [Test]
    public async Task Mark_EntityInsideTheRange_StaysWhole()
    {
        // Act
        var html = DiffHtml.Mark("a &amp; b", [new TextRange(0, 3)], "w");

        // Assert
        await Assert.That(html).IsEqualTo("<mark class=\"w\">a &amp;</mark> b");
    }

    [Test]
    public async Task Mark_CharacterOutsideTheBasicPlane_CountsAsTwoCharacters()
    {
        // Arrange
        const string Text = "😀 ab";

        // Act
        var html = DiffHtml.Mark(System.Net.WebUtility.HtmlEncode(Text), [new TextRange(3, 2)], "w");

        // Assert
        await Assert.That(html).EndsWith("<mark class=\"w\">ab</mark>");
    }

    [Test]
    public async Task Mark_RangeAtTheEnd_ClosesTheMark()
    {
        // Act
        var html = DiffHtml.Mark("abc", [new TextRange(1, 2)], "w");

        // Assert
        await Assert.That(html).IsEqualTo("a<mark class=\"w\">bc</mark>");
    }

    [Test]
    public async Task Mark_SeveralRanges_MarksEach()
    {
        // Act
        var html = DiffHtml.Mark("a b c", [new TextRange(0, 1), new TextRange(4, 1)], "w");

        // Assert
        await Assert.That(html).IsEqualTo("<mark class=\"w\">a</mark> b <mark class=\"w\">c</mark>");
    }

    [Test]
    public async Task Mark_NoRanges_ReturnsTheHtmlUnchanged()
    {
        // Act
        var html = DiffHtml.Mark("<b>x</b>", [], "w");

        // Assert
        await Assert.That(html).IsEqualTo("<b>x</b>");
    }

    [Test]
    public async Task TextOf_ColoredHtml_ReturnsTheDecodedText()
    {
        // Act
        var text = DiffHtml.TextOf("<span class=\"tok-keyword\">if</span> (a &lt; b)");

        // Assert
        await Assert.That(text).IsEqualTo("if (a < b)");
    }
}

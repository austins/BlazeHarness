using BlazeHarness.Core.Web.Content;
using HtmlAgilityPack;

namespace BlazeHarness.Core.Tests.Unit.Web.Content;

internal sealed class HtmlToMarkdownTests
{
    [Test]
    public async Task Convert_Page_KeepsStructureAndDropsFurniture()
    {
        // Arrange
        const string Html = """
            <html><head><title>My Page</title><script>evil()</script></head><body>
            <nav>Menu</nav>
            <main><h1>Heading</h1><p>Hello <a href="/x">link</a> and <strong>bold</strong>.</p>
            <ul><li>one</li><li>two</li></ul><pre><code class="language-cs">var a = 1;</code></pre></main>
            <footer>Copyright</footer></body></html>
            """;

        // Act
        var result = Convert(Html);

        // Assert
        await Assert.That(result.Title).IsEqualTo("My Page");
        await Assert.That(result.Text)
            .Contains("# Heading")
            .And.Contains("[link](https://example.com/x)")
            .And.Contains("**bold**")
            .And.Contains("- one")
            .And.Contains("```cs\nvar a = 1;\n```")
            .And.DoesNotContain("Menu")
            .And.DoesNotContain("Copyright")
            .And.DoesNotContain("evil");
        await Assert.That(result.Headings).IsEquivalentTo(["# Heading"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Convert_Table_BecomesPipeTable()
    {
        // Act
        var result = Convert("<body><table><tr><th>A</th><th>B</th></tr><tr><td>1</td><td>2</td></tr></table></body>");

        // Assert
        await Assert.That(result.Text)
            .Contains("| A | B |")
            .And.Contains("| --- | --- |")
            .And.Contains("| 1 | 2 |");
    }

    [Test]
    public async Task Convert_ScriptDrivenPage_AddsNotice()
    {
        // Act
        var result = Convert("<body><div id=\"root\"></div><script src=a></script><script src=b></script><script src=c></script></body>");

        // Assert
        await Assert.That(result.Notice).Contains("JavaScript");
    }

    [Test]
    public async Task Convert_HiddenElement_Dropped()
    {
        // Act
        var result = Convert("<body><p>shown</p><p style=\"display:none\">secret</p><p hidden>also</p></body>");

        // Assert
        await Assert.That(result.Text).IsEqualTo("shown");
    }

    private static ExtractedDocument Convert(string html)
    {
        var document = new HtmlDocument();
        document.LoadHtml(html);
        return HtmlToMarkdown.Convert(document, new Uri("https://example.com/dir/page"));
    }
}

using BlazeHarness.Web.Services;

namespace BlazeHarness.Web.Tests.Unit.Services;

internal sealed class SyntaxHighlighterTests
{
    [Test]
    public async Task TryHighlight_CSharpCode_WrapsKeywordsStringsAndComments()
    {
        // Act
        var html = SyntaxHighlighter.TryHighlight("public class A { string s = \"x\"; } // note", "csharp");

        // Assert
        await Assert.That(html)
            .Contains("<span class=\"tok-keyword\">public</span>")
            .And.Contains("tok-string")
            .And.Contains("<span class=\"tok-comment\">// note</span>");
    }

    [Test]
    [Arguments("cs")]
    [Arguments("C#")]
    [Arguments("CSharp")]
    [Arguments("csharp title=\"Program.cs\"")]
    [Arguments("csharp{1,3}")]
    public async Task TryHighlight_LanguageAliases_AreRecognized(string info)
    {
        // Act
        var html = SyntaxHighlighter.TryHighlight("class A { }", info);

        // Assert
        await Assert.That(html).Contains("tok-keyword");
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("not-a-language")]
    [Arguments("cobol")]
    public async Task TryHighlight_UnknownOrMissingLanguage_ReturnsNull(string? info)
    {
        // Act
        var html = SyntaxHighlighter.TryHighlight("fn main() {}", info);

        // Assert
        await Assert.That(html).IsNull();
    }

    [Test]
    public async Task TryHighlight_CodeTooLong_ReturnsNull()
    {
        // Arrange
        var code = new string('a', 20_001);

        // Act
        var html = SyntaxHighlighter.TryHighlight(code, "csharp");

        // Assert
        await Assert.That(html).IsNull();
    }

    [Test]
    public async Task TryHighlight_MarkupInCode_IsEscaped()
    {
        // Act
        var html = SyntaxHighlighter.TryHighlight("var s = \"<script>alert(1)</script>\";", "csharp");

        // Assert
        await Assert.That(html).DoesNotContain("<script");
        await Assert.That(html).Contains("&lt;script&gt;");
    }

    [Test]
    public async Task TryHighlight_JsonWithHtmlLikeText_KeepsAllTextAndEscapesIt()
    {
        // Arrange
        const string Code = "{\n  \"a\": \"<b>\",\n  \"n\": 12\n}";

        // Act
        var html = SyntaxHighlighter.TryHighlight(Code, "json");

        // Assert
        await Assert.That(html).IsNotNull();
        await Assert.That(System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(html, "<[^>]+>", string.Empty, System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(5))))
            .IsEqualTo(Code);
    }

    [Test]
    public async Task TryHighlightLines_BlockCommentAcrossLines_ColorsEveryLineAndClosesTheSpans()
    {
        // Arrange
        const string Code = "int a; /* first\nsecond\nthird */ int b;";

        // Act
        var lines = SyntaxHighlighter.TryHighlightLines(Code, "cs");

        // Assert
        await Assert.That(lines).IsNotNull();
        await Assert.That(lines).Count().IsEqualTo(3);
        await Assert.That(lines[1]).StartsWith("<span class=\"tok-comment\">");
        await Assert.That(lines[1]).EndsWith("</span>");
        foreach (var line in lines)
        {
            await Assert.That(System.Text.RegularExpressions.Regex.Count(line, "<span"))
                .IsEqualTo(System.Text.RegularExpressions.Regex.Count(line, "</span>"));
        }
    }

    [Test]
    public async Task TryHighlightLines_Lines_KeepTheTextOfEachLine()
    {
        // Arrange
        const string Code = "a < b\n\nreturn \"x\";";

        // Act
        var lines = SyntaxHighlighter.TryHighlightLines(Code, "cs");

        // Assert
        await Assert.That(lines).IsNotNull();
        await Assert.That(lines.Select(DiffHtml.TextOf)).IsEquivalentTo(["a < b", string.Empty, "return \"x\";"], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments("rust", "fn main() { let x = 1; }")]
    [Arguments("py", "def main(): return 1")]
    [Arguments("bash", "if true; then echo hi; fi")]
    public async Task TryHighlight_OtherLanguages_AreColored(string info, string code)
    {
        // Act
        var html = SyntaxHighlighter.TryHighlight(code, info);

        // Assert
        await Assert.That(html).Contains("tok-keyword");
    }

    [Test]
    public async Task TryHighlightLines_MarkdownStartingInsideCodeFence_ReturnsEveryLine()
    {
        // Arrange
        // A diff hunk can start on the closing fence of a code block, so the fence looks unclosed and is followed by prose.
        var prose = string.Join(' ', Enumerable.Repeat("The quick brown fox jumps over the lazy dog.", 40));
        string[] expected = ["```", prose, string.Empty, "## Next steps", "- Run the   tests  again   later."];

        // Act
        var lines = SyntaxHighlighter.TryHighlightLines(string.Join('\n', expected), "md");

        // Assert
        await Assert.That(lines).IsNotNull();
        await Assert.That(lines.Select(DiffHtml.TextOf)).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    [Test]
    public async Task TryHighlightLines_UnknownLanguage_ReturnsNull()
    {
        // Act
        var lines = SyntaxHighlighter.TryHighlightLines("x", "not-a-language");

        // Assert
        await Assert.That(lines).IsNull();
    }

    [Test]
    public async Task TryHighlight_ConcurrentCallsOnSameGrammar_ReturnConsistentOutput()
    {
        // Arrange
        const string Code = "public sealed class Sample\n{\n    public string Greet(int n) => $\"hi {n}\"; // comment\n}";
        var expected = SyntaxHighlighter.TryHighlight(Code, "csharp");

        // A timeout on the first call would make valid concurrent results look inconsistent.
        await Assert.That(expected).IsNotNull();

        var results = new string?[64];

        // Act
        Parallel.For(0, results.Length, i => results[i] = SyntaxHighlighter.TryHighlight(Code, "csharp"));

        // Assert
        await Assert.That(results).All(r => r == expected);
    }
}

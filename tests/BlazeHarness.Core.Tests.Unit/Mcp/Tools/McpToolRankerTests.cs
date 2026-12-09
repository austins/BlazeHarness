using BlazeHarness.Core.Mcp.Tools;

namespace BlazeHarness.Core.Tests.Unit.Mcp.Tools;

internal sealed class McpToolRankerTests
{
    private static readonly McpToolListing[] Tools =
    [
        Listing("github", "create_issue", "Create a new issue in a repository.", """{"type":"object","properties":{"title":{"type":"string"}}}"""),
        Listing("github", "searchPullRequests", "Find pull requests by author or label."),
        Listing("reddit", "get_posts", "Fetch posts from a subreddit."),
        Listing("docs", "microsoft_docs_search", "Search the official documentation."),
        Listing("cjk", "search_news", "查询最新新闻"),
    ];

    [Test]
    public async Task Rank_QueryNamingTheWork_PutsTheMatchingToolFirst()
    {
        // Act
        var ranked = McpToolRanker.Rank(Tools, "open a new issue");

        // Assert
        await Assert.That(ranked[0].Tool.Name).IsEqualTo("github__create_issue");
    }

    [Test]
    public async Task Rank_CamelCaseName_IsSplitIntoWords()
    {
        // Act
        var ranked = McpToolRanker.Rank(Tools, "pull request");

        // Assert
        await Assert.That(ranked[0].Tool.RemoteName).IsEqualTo("searchPullRequests");
    }

    [Test]
    public async Task Rank_ExactToolName_BeatsEverythingElse()
    {
        // Act
        var ranked = McpToolRanker.Rank(Tools, "github__create_issue");

        // Assert
        await Assert.That(ranked[0].Tool.Name).IsEqualTo("github__create_issue");
    }

    [Test]
    public async Task Rank_QueryInTheDescriptionLanguage_MatchesByBigrams()
    {
        // Act
        var ranked = McpToolRanker.Rank(Tools, "新闻");

        // Assert
        await Assert.That(ranked).IsNotEmpty();
        await Assert.That(ranked[0].Tool.RemoteName).IsEqualTo("search_news");
    }

    [Test]
    public async Task Rank_NothingInCommon_ReturnsNoResults()
    {
        // Act
        var ranked = McpToolRanker.Rank(Tools, "quantum entanglement");

        // Assert
        await Assert.That(ranked).IsEmpty();
    }

    [Test]
    public async Task Rank_OnlyStopWords_ReturnsNoResults()
    {
        // Act
        var ranked = McpToolRanker.Rank(Tools, "the of a");

        // Assert
        await Assert.That(ranked).IsEmpty();
    }

    [Test]
    public async Task Tokenize_MixedText_SplitsCaseAndPunctuation()
    {
        // Act
        var words = McpToolRanker.Tokenize("getUserName-from_db");

        // Assert
        await Assert.That(words)
            .Contains("get")
            .And.Contains("user")
            .And.Contains("name")
            .And.Contains("db");
    }

    private static McpToolListing Listing(string server, string tool, string description, string schema = """{"type":"object","properties":{}}""")
    {
        return new($"{server}__{tool}", server, tool, description, schema);
    }
}

using BlazeHarness.Core.Web.Search;

namespace BlazeHarness.Core.Tests.Unit.Web.Search;

internal sealed class RankFusionTests
{
    [Test]
    public async Task Merge_SameUrlFromTwoProviders_CombinesAndRanksFirst()
    {
        // Arrange
        var a = new SearchResult("A", "https://a.com/", "short");
        var b = new SearchResult("B", "https://b.com/", "b");
        var aAgain = new SearchResult("A", "https://www.a.com/?utm_source=x", "a longer snippet");

        // Act
        var merged = RankFusion.Merge([("p1", [b, a]), ("p2", [aAgain])], 10);

        // Assert
        await Assert.That(merged).Count().IsEqualTo(2);
        await Assert.That(merged[0].Providers).Count().IsEqualTo(2);
        await Assert.That(merged[0].Providers).Contains("p1");
        await Assert.That(merged[0].Providers).Contains("p2");
        await Assert.That(merged[0].Result.Snippet).IsEqualTo("a longer snippet");
    }

    [Test]
    public async Task Merge_MoreThanMax_Truncates()
    {
        // Arrange
        var results = Enumerable.Range(0, 5).Select(i => new SearchResult("t", $"https://x.com/{i}", string.Empty)).ToList();

        // Act
        var merged = RankFusion.Merge([("p", results)], 3);

        // Assert
        await Assert.That(merged).Count().IsEqualTo(3);
    }
}

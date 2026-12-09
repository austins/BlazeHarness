using BlazeHarness.Core.Web;

namespace BlazeHarness.Core.Tests.Unit.Web;

internal sealed class WebSettingsTests
{
    [Test]
    public async Task ResolveProviders_Default_AllKnownEnabledInOrder()
    {
        // Act
        var result = new WebSettings().ResolveProviders();

        // Assert
        await Assert.That(result.Select(p => p.Id)).IsEquivalentTo(WebProviders.All.Select(i => i.Id), CollectionOrdering.Matching);
        await Assert.That(result).All(p => p.Enabled);
    }

    [Test]
    public async Task ResolveProviders_SavedOrderWithUnknownAndMissing_KeepsSavedAndAppendsNew()
    {
        // Arrange
        var sut = new WebSettings { Providers = [new WebProviderSetting(WebProviders.Exa, false), new WebProviderSetting("gone"), new WebProviderSetting(WebProviders.Exa)] };

        // Act
        var result = sut.ResolveProviders();

        // Assert
        await Assert.That(result[0]).IsEqualTo(new WebProviderSetting(WebProviders.Exa, false));
        await Assert.That(result).DoesNotContain(p => p.Id == "gone");
        await Assert.That(result).Count().IsEqualTo(WebProviders.All.Count);
    }

    [Test]
    public async Task SearchMode_Default_IsParallel()
    {
        // Act
        var mode = new WebSettings().SearchMode;

        // Assert
        await Assert.That(mode).IsEqualTo(WebSearchMode.Parallel);
    }
}

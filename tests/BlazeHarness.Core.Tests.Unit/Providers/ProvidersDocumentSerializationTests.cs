using BlazeHarness.Core.Config;
using BlazeHarness.Core.Providers;
using System.Text.Json;

namespace BlazeHarness.Core.Tests.Unit.Providers;

internal sealed class ProvidersDocumentSerializationTests
{
    [Test]
    public async Task RoundTrip_LevelsAndUnknownFields_ArePreserved()
    {
        // Arrange
        const string json = """
            {
              "providers": [{
                "id": "p", "displayName": "P", "baseUrl": "http://x/v1",
                "models": [{ "id": "m", "levels": { "off": { "value": "none" }, "xhigh": { "value": "max" } } }]
              }],
              "futureSetting": 42
            }
            """;

        // Act
        var config = JsonSerializer.Deserialize<ProvidersDocument>(json, JsonDefaults.Options)!;
        var written = JsonSerializer.Serialize(config, JsonDefaults.Options);

        // Assert
        var levels = config.Providers[0].Models[0].Levels!;
        await Assert.That(levels[ThinkingLevel.Off].Value).IsEqualTo("none");
        await Assert.That(levels[ThinkingLevel.Xhigh].Value).IsEqualTo("max");
        await Assert.That(written).Contains("futureSetting");
        await Assert.That(written).Contains("\"xhigh\"");
    }

    [Test]
    public async Task Serialize_DoesNotContainApiKeyValues()
    {
        // Arrange
        var config = new ProvidersDocument
        {
#pragma warning disable S5332 // The URL is sample data that must round-trip unchanged.
            Providers = [new ProviderConfig { Id = "p", DisplayName = "P", BaseUrl = new Uri("http://x"), ApiKeyRef = "${KEY}" }],
#pragma warning restore S5332
        };

        // Act
        var json = JsonSerializer.Serialize(config, JsonDefaults.Options);

        // Assert
        await Assert.That(json).Contains("${KEY}");
        await Assert.That(json).DoesNotContain("sk-");
    }
}

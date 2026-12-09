using BlazeHarness.Core.Providers;
using BlazeHarness.Web.Settings;

namespace BlazeHarness.Web.Tests.Unit.Settings;

internal sealed class ProviderEditModelTests
{
    [Test]
    public async Task ToConfig_RoundTrip_PreservesProvider()
    {
        // Arrange
        var provider = new ProviderConfig
        {
            Id = "my-provider",
            DisplayName = "MyProvider",
            BaseUrl = new Uri("https://api.example.com/v1"),
            ApiKeyRef = "${PROVIDER_API_KEY}",
            Headers = new Dictionary<string, string> { ["X-Org"] = "acme" },
            SendStreamUsage = false,
            LegacyMaxTokens = false,
            ThinkingSend = new ThinkingSend { Mode = ThinkingSendMode.BodyField, Field = "thinking.level" },
            Models =
            [
                new ModelConfig
                {
                    Id = "my-model",
                    DisplayName = "Chat",
                    ContextWindow = 64000,
                    MaxOutputTokens = 8000,
                    Reasoning = true,
                    Input = InputTypes.Text | InputTypes.Image,
                },
            ],
        };

        // Act
        var result = ProviderEditModel.FromConfig(provider).ToConfig();

        // Assert
        await Assert.That(result.Id).IsEqualTo("my-provider");
        await Assert.That(result.BaseUrl).IsEqualTo(new Uri("https://api.example.com/v1"));
        await Assert.That(result.ApiKeyRef).IsEqualTo("${PROVIDER_API_KEY}");
        await Assert.That(result.Headers).Count().IsEqualTo(1);
        await Assert.That(result.Headers!.Single()).IsEqualTo(new KeyValuePair<string, string>("X-Org", "acme"));
        await Assert.That(result.SendStreamUsage).IsFalse();
        await Assert.That(result.LegacyMaxTokens).IsFalse();
        await Assert.That(result.ThinkingSend.Mode).IsEqualTo(ThinkingSendMode.BodyField);
        await Assert.That(result.ThinkingSend.Field).IsEqualTo("thinking.level");
        var model = await Assert.That(result.Models).HasSingleItem();
        await Assert.That(model).IsEquivalentTo(provider.Models[0]);
    }

    [Test]
    public async Task ToConfig_NoKeyOrHeaders_LeavesThemNull()
    {
        // Arrange
        var sut = new ProviderEditModel { Id = "local", DisplayName = "Local", BaseUrl = "http://localhost:8080/v1" };

        // Act
        var result = sut.ToConfig();

        // Assert
        await Assert.That(result.ApiKeyRef).IsNull();
        await Assert.That(result.Headers).IsNull();
    }

    [Test]
    public async Task ToConfig_BlankAndDuplicateHeaders_DropsBlankAndKeepsLast()
    {
        // Arrange
#pragma warning disable S5332 // The URLs are sample endpoints; nothing connects to them.
        var sut = new ProviderEditModel { Id = "p", DisplayName = "P", BaseUrl = "http://x/v1" };
#pragma warning restore S5332
        sut.Headers.Add(new HeaderRow { Name = " ", Value = "ignored" });
        sut.Headers.Add(new HeaderRow { Name = "X-A", Value = "1" });
        sut.Headers.Add(new HeaderRow { Name = "x-a", Value = "2" });

        // Act
        var result = sut.ToConfig();

        // Assert
        await Assert.That(result.Headers).Count().IsEqualTo(1);
        await Assert.That(result.Headers!.Single().Value).IsEqualTo("2");
    }

    [Test]
    public async Task ToConfig_NonBodyFieldMode_DropsField()
    {
        // Arrange
        var sut = new ProviderEditModel
        {
            Id = "p",
            DisplayName = "P",
#pragma warning disable S5332 // The URLs are sample endpoints; nothing connects to them.
            BaseUrl = "http://x/v1",
#pragma warning restore S5332
            ThinkingMode = ThinkingSendMode.ReasoningEffort,
            ThinkingField = "left.over",
        };

        // Act
        var result = sut.ToConfig();

        // Assert
        await Assert.That(result.ThinkingSend.Field).IsNull();
    }

    [Test]
    public async Task ToConfig_ModelWithoutImage_IsTextOnly()
    {
        // Arrange
        var sut = new ModelEditModel { Id = " m ", DisplayName = " ", ContextWindow = 10, MaxOutputTokens = 5 };

        // Act
        var result = sut.ToConfig();

        // Assert
        await Assert.That(result.Id).IsEqualTo("m");
        await Assert.That(result.DisplayName).IsNull();
        await Assert.That(result.Input).IsEqualTo(InputTypes.Text);
    }
}

using BlazeHarness.Core.Providers;
using BlazeHarness.Web.Settings;
using System.Text.Json;

namespace BlazeHarness.Web.Tests.Unit.Settings;

internal sealed class SamplingEditModelTests
{
    [Test]
    public async Task ToConfig_NothingSet_ReturnsNull()
    {
        // Arrange
        var sut = new SamplingEditModel();

        // Act
        var result = sut.ToConfig();

        // Assert
        await Assert.That(sut.IsEmpty).IsTrue();
        await Assert.That(result).IsNull();
    }

    [Test]
    public async Task ToConfig_RoundTrip_PreservesValuesAndExtras()
    {
        // Arrange
        var original = new SamplingParams
        {
            Temperature = 0.6,
            TopK = 20,
            Extra = new Dictionary<string, JsonElement> { ["mirostat"] = JsonElement.Parse("2") },
        };

        // Act
        var result = SamplingEditModel.FromConfig(original).ToConfig();

        // Assert
        await Assert.That(result).IsNotNull();
        await Assert.That(result!.Temperature).IsEqualTo(0.6);
        await Assert.That(result.TopK).IsEqualTo(20);
        await Assert.That(result.TopP).IsNull();
        await Assert.That(result.Extra!["mirostat"].GetRawText()).IsEqualTo("2");
    }

    [Test]
    public async Task Set_Null_UnsetsValue()
    {
        // Arrange
        var sut = new SamplingEditModel();
        sut.Set("temperature", 0.5);

        // Act
        sut.Set("temperature", null);

        // Assert
        await Assert.That(sut.Get("temperature")).IsNull();
        await Assert.That(sut.IsEmpty).IsTrue();
    }

    [Test]
    public async Task ToConfig_ExtraWithPlainText_SendsAsString()
    {
        // Arrange
        var sut = new SamplingEditModel();
        sut.Extra.Add(new ExtraParamRow { Name = "grammar", Json = "root ::= x" });

        // Act
        var result = sut.ToConfig();

        // Assert
        await Assert.That(result!.Extra!["grammar"].ValueKind).IsEqualTo(JsonValueKind.String);
    }

    [Test]
    public async Task Set_Null_ClearsTheValue()
    {
        // Arrange
        var sut = new SamplingEditModel();
        sut.Set("temperature", 0.5);
        sut.Set("topP", 0.9);

        // Act
        sut.Set("topP", null);

        // Assert
        await Assert.That(sut.Get("topP")).IsNull();
        await Assert.That(sut.Get("temperature")).IsEqualTo(0.5);
    }
}

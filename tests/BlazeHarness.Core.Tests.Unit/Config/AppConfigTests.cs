using BlazeHarness.Core.Config;
using System.Text.Json;

namespace BlazeHarness.Core.Tests.Unit.Config;

internal sealed class AppConfigTests
{
    [Test]
    public async Task RoundTrip_UnrecognizedSettings_ArePreserved()
    {
        // Arrange
        const string json = """{"sideTaskModel":"provider/model","futureSetting":42}""";

        // Act
        var config = JsonSerializer.Deserialize<AppConfig>(json, JsonDefaults.Options)!;
        var written = JsonSerializer.Serialize(config with { TodosEnabled = false }, JsonDefaults.Options);
        using var document = JsonDocument.Parse(written);

        // Assert
        await Assert.That(config.Extra!["sideTaskModel"].GetString()).IsEqualTo("provider/model");
        await Assert.That(document.RootElement.GetProperty("sideTaskModel").GetString()).IsEqualTo("provider/model");
        await Assert.That(document.RootElement.GetProperty("futureSetting").GetInt32()).IsEqualTo(42);
        await Assert.That(document.RootElement.GetProperty("todosEnabled").GetBoolean()).IsFalse();
    }
}

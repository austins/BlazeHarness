using BlazeHarness.Core.Providers;
using BlazeHarness.Web.Settings;

namespace BlazeHarness.Web.Tests.Unit.Settings;

internal sealed class ModelEditModelTests
{
    [Test]
    public async Task ToConfig_NoLevelsSupported_StoresNoLevelsAndNoSendOverride()
    {
        // Arrange
        var sut = new ModelEditModel { Id = "m" };

        // Act
        var result = sut.ToConfig();

        // Assert
        await Assert.That(result.Levels).IsNull();
        await Assert.That(result.ThinkingSend).IsNull();
        await Assert.That(result.SamplingParams).IsNull();
    }

    [Test]
    public async Task ToConfig_RoundTrip_SharesThinkingSamplingAcrossNonOffLevels()
    {
        // Arrange
        var original = new ModelConfig
        {
            Id = "m",
            Reasoning = true,
            Levels = new Dictionary<ThinkingLevel, LevelConfig>
            {
                [ThinkingLevel.Off] = new LevelConfig { Value = "none" },
                [ThinkingLevel.Low] = new LevelConfig { Value = "low", Overrides = new SamplingParams { Temperature = 0.7 } },
                [ThinkingLevel.High] = new LevelConfig { Value = "high", Overrides = new SamplingParams { Temperature = 0.7 } },
            },
        };

        // Act
        var sut = ModelEditModel.FromConfig(original);
        var result = sut.ToConfig();

        // Assert
        await Assert.That(sut.Levels[ThinkingLevel.Off].Supported).IsTrue();
        await Assert.That(sut.Levels[ThinkingLevel.Minimal].Supported).IsFalse();
        await Assert.That(result.Levels![ThinkingLevel.Off].Overrides).IsNull();
        await Assert.That(result.Levels[ThinkingLevel.Low].Overrides!.Temperature).IsEqualTo(0.7);
        await Assert.That(result.Levels[ThinkingLevel.High].Overrides!.Temperature).IsEqualTo(0.7);
        await Assert.That(result.Levels[ThinkingLevel.High].Value).IsEqualTo("high");
        await Assert.That(result.Levels).DoesNotContainKey(ThinkingLevel.Minimal);
    }

    [Test]
    [Arguments(ThinkingLevel.Off, "none")]
    [Arguments(ThinkingLevel.Xhigh, "xhigh")]
    public async Task SetLevelSupported_EmptyValue_FillsSuggestedValue(ThinkingLevel level, string expected)
    {
        // Arrange
        var sut = new ModelEditModel { Id = "m" };

        // Act
        sut.SetLevelSupported(level, true);

        // Assert
        await Assert.That(sut.Levels[level].Supported).IsTrue();
        await Assert.That(sut.Levels[level].Value).IsEqualTo(expected);
    }

    [Test]
    public async Task SetLevelSupported_ExistingValue_KeepsIt()
    {
        // Arrange
        var sut = new ModelEditModel { Id = "m" };
        sut.Levels[ThinkingLevel.Low].Value = "true";

        // Act
        sut.SetLevelSupported(ThinkingLevel.Low, true);

        // Assert
        await Assert.That(sut.Levels[ThinkingLevel.Low].Value).IsEqualTo("true");
    }

    [Test]
    public async Task ToConfig_DefaultLevelSupported_RoundTrips()
    {
        // Arrange
        var sut = new ModelEditModel { Id = "m", Reasoning = true };
        sut.SetLevelSupported(ThinkingLevel.Medium, true);
        sut.DefaultLevel = ThinkingLevel.Medium;

        // Act
        var result = ModelEditModel.FromConfig(sut.ToConfig());

        // Assert
        await Assert.That(result.DefaultLevel).IsEqualTo(ThinkingLevel.Medium);
    }

    [Test]
    public async Task SetLevelSupported_FirstLevel_BecomesTheDefault()
    {
        // Arrange
        var sut = new ModelEditModel { Id = "m", Reasoning = true };

        // Act
        sut.SetLevelSupported(ThinkingLevel.Low, true);
        sut.SetLevelSupported(ThinkingLevel.High, true);

        // Assert
        await Assert.That(sut.DefaultLevel).IsEqualTo(ThinkingLevel.Low);
    }

    [Test]
    public async Task SetLevelSupported_TurningOffTheDefaultLevel_MovesTheDefaultToAnotherSupportedLevel()
    {
        // Arrange
        var sut = new ModelEditModel { Id = "m", Reasoning = true };
        sut.SetLevelSupported(ThinkingLevel.Low, true);
        sut.SetLevelSupported(ThinkingLevel.High, true);
        sut.DefaultLevel = ThinkingLevel.High;

        // Act
        sut.SetLevelSupported(ThinkingLevel.High, false);

        // Assert
        await Assert.That(sut.DefaultLevel).IsEqualTo(ThinkingLevel.Low);
    }

    [Test]
    public async Task SetLevelSupported_TurningOffTheLastLevel_ClearsTheDefault()
    {
        // Arrange
        var sut = new ModelEditModel { Id = "m", Reasoning = true };
        sut.SetLevelSupported(ThinkingLevel.High, true);

        // Act
        sut.SetLevelSupported(ThinkingLevel.High, false);

        // Assert
        await Assert.That(sut.DefaultLevel).IsNull();
    }

    [Test]
    public async Task FromDiscovered_WithMetadata_SeedsLimitsAndCapabilities()
    {
        // Arrange
        var discovered = new DiscoveredModel("qwen4", 262144, 32768, InputTypes.Text | InputTypes.Image, true);

        // Act
        var sut = ModelEditModel.FromDiscovered(discovered);

        // Assert
        await Assert.That(sut.Id).IsEqualTo("qwen4");
        await Assert.That(sut.ContextWindow).IsEqualTo(262144);
        await Assert.That(sut.MaxOutputTokens).IsEqualTo(32768);
        await Assert.That(sut.Image).IsTrue();
        await Assert.That(sut.Reasoning).IsTrue();
    }

    [Test]
    public async Task FromDiscovered_WithoutMetadata_LeavesLimitsUnset()
    {
        // Arrange
        var discovered = new DiscoveredModel("plain");

        // Act
        var sut = ModelEditModel.FromDiscovered(discovered);

        // Assert
        await Assert.That(sut.Id).IsEqualTo("plain");
        await Assert.That(sut.ContextWindow).IsEqualTo(0);
        await Assert.That(sut.MaxOutputTokens).IsEqualTo(0);
        await Assert.That(sut.Image).IsFalse();
        await Assert.That(sut.Reasoning).IsFalse();
    }
}

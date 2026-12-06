using BlazeHarness.Core.Providers;
using BlazeHarness.Web.Settings;

namespace BlazeHarness.Web.Tests.Unit.Settings;

public sealed class ModelEditModelTests
{
    [Fact]
    public void ToConfig_NoLevelsSupported_StoresNoLevelsAndNoSendOverride()
    {
        // Arrange
        var sut = new ModelEditModel { Id = "m" };

        // Act
        var result = sut.ToConfig();

        // Assert
        result.Levels.Should().BeNull();
        result.ThinkingSend.Should().BeNull();
        result.SamplingParams.Should().BeNull();
    }

    [Fact]
    public void ToConfig_RoundTrip_SharesThinkingSamplingAcrossNonOffLevels()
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
        sut.Levels[ThinkingLevel.Off].Supported.Should().BeTrue();
        sut.Levels[ThinkingLevel.Minimal].Supported.Should().BeFalse();
        result.Levels![ThinkingLevel.Off].Overrides.Should().BeNull();
        result.Levels[ThinkingLevel.Low].Overrides!.Temperature.Should().Be(0.7);
        result.Levels[ThinkingLevel.High].Overrides!.Temperature.Should().Be(0.7);
        result.Levels[ThinkingLevel.High].Value.Should().Be("high");
        result.Levels.Should().NotContainKey(ThinkingLevel.Minimal);
    }

    [Theory]
    [InlineData(ThinkingLevel.Off, "none")]
    [InlineData(ThinkingLevel.Xhigh, "xhigh")]
    public void SetLevelSupported_EmptyValue_FillsSuggestedValue(ThinkingLevel level, string expected)
    {
        // Arrange
        var sut = new ModelEditModel { Id = "m" };

        // Act
        sut.SetLevelSupported(level, true);

        // Assert
        sut.Levels[level].Supported.Should().BeTrue();
        sut.Levels[level].Value.Should().Be(expected);
    }

    [Fact]
    public void SetLevelSupported_ExistingValue_KeepsIt()
    {
        // Arrange
        var sut = new ModelEditModel { Id = "m" };
        sut.Levels[ThinkingLevel.Low].Value = "true";

        // Act
        sut.SetLevelSupported(ThinkingLevel.Low, true);

        // Assert
        sut.Levels[ThinkingLevel.Low].Value.Should().Be("true");
    }

    [Fact]
    public void ToConfig_DefaultLevelSupported_RoundTrips()
    {
        // Arrange
        var sut = new ModelEditModel { Id = "m", Reasoning = true };
        sut.SetLevelSupported(ThinkingLevel.Medium, true);
        sut.DefaultLevel = ThinkingLevel.Medium;

        // Act
        var result = ModelEditModel.FromConfig(sut.ToConfig());

        // Assert
        result.DefaultLevel.Should().Be(ThinkingLevel.Medium);
    }

    [Fact]
    public void SetLevelSupported_FirstLevel_BecomesTheDefault()
    {
        // Arrange
        var sut = new ModelEditModel { Id = "m", Reasoning = true };

        // Act
        sut.SetLevelSupported(ThinkingLevel.Low, true);
        sut.SetLevelSupported(ThinkingLevel.High, true);

        // Assert
        sut.DefaultLevel.Should().Be(ThinkingLevel.Low);
    }

    [Fact]
    public void SetLevelSupported_TurningOffTheDefaultLevel_MovesTheDefaultToAnotherSupportedLevel()
    {
        // Arrange
        var sut = new ModelEditModel { Id = "m", Reasoning = true };
        sut.SetLevelSupported(ThinkingLevel.Low, true);
        sut.SetLevelSupported(ThinkingLevel.High, true);
        sut.DefaultLevel = ThinkingLevel.High;

        // Act
        sut.SetLevelSupported(ThinkingLevel.High, false);

        // Assert
        sut.DefaultLevel.Should().Be(ThinkingLevel.Low);
    }

    [Fact]
    public void SetLevelSupported_TurningOffTheLastLevel_ClearsTheDefault()
    {
        // Arrange
        var sut = new ModelEditModel { Id = "m", Reasoning = true };
        sut.SetLevelSupported(ThinkingLevel.High, true);

        // Act
        sut.SetLevelSupported(ThinkingLevel.High, false);

        // Assert
        sut.DefaultLevel.Should().BeNull();
    }

    [Fact]
    public void FromDiscovered_WithMetadata_SeedsLimitsAndCapabilities()
    {
        // Arrange
        var discovered = new DiscoveredModel("qwen4", 262144, 32768, InputTypes.Text | InputTypes.Image, true);

        // Act
        var sut = ModelEditModel.FromDiscovered(discovered);

        // Assert
        sut.Id.Should().Be("qwen4");
        sut.ContextWindow.Should().Be(262144);
        sut.MaxOutputTokens.Should().Be(32768);
        sut.Image.Should().BeTrue();
        sut.Reasoning.Should().BeTrue();
    }

    [Fact]
    public void FromDiscovered_WithoutMetadata_LeavesLimitsUnset()
    {
        // Arrange
        var discovered = new DiscoveredModel("plain");

        // Act
        var sut = ModelEditModel.FromDiscovered(discovered);

        // Assert
        sut.Id.Should().Be("plain");
        sut.ContextWindow.Should().Be(0);
        sut.MaxOutputTokens.Should().Be(0);
        sut.Image.Should().BeFalse();
        sut.Reasoning.Should().BeFalse();
    }
}

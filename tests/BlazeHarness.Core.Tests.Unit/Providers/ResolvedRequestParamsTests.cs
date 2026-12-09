using BlazeHarness.Core.Providers;

namespace BlazeHarness.Core.Tests.Unit.Providers;

internal sealed class ResolvedRequestParamsTests
{
    private static readonly ProviderConfig Provider = new()
    {
        Id = "p",
        DisplayName = "P",
        BaseUrl = new Uri("http://localhost/v1"),
    };

    [Test]
    public async Task Resolve_LevelOverrides_WinOverModelDefaults()
    {
        // Arrange
        var model = new ModelConfig
        {
            Id = "m",
            SamplingParams = new SamplingParams { Temperature = 1.0, TopP = 0.95, PresencePenalty = 1.5 },
            Levels = new Dictionary<ThinkingLevel, LevelConfig>
            {
                [ThinkingLevel.Off] = new() { Value = "none", Overrides = new SamplingParams { Temperature = 0.7, TopP = 0.8 } },
            },
        };

        // Act
        var result = ResolvedRequestParams.Resolve(Provider, model, ThinkingLevel.Off);

        // Assert
        await Assert.That(result.Sampling.Temperature).IsEqualTo(0.7);
        await Assert.That(result.Sampling.TopP).IsEqualTo(0.8);
        await Assert.That(result.Sampling.PresencePenalty).IsEqualTo(1.5);
    }

    [Test]
    public async Task Resolve_NothingSet_OmitsEverything()
    {
        // Act
        var result = ResolvedRequestParams.Resolve(Provider, new ModelConfig { Id = "m" }, null);

        // Assert
        await Assert.That(result.Sampling.Temperature).IsNull();
        await Assert.That(result.BodyFields).IsEmpty();
    }

    [Test]
    public async Task Resolve_NonStandardSampling_GoesToBodyFields()
    {
        // Arrange
        var model = new ModelConfig
        {
            Id = "m",
            SamplingParams = new SamplingParams { TopK = 20, MinP = 0.05, RepetitionPenalty = 1.1, Temperature = 0.5 },
        };

        // Act
        var result = ResolvedRequestParams.Resolve(Provider, model, null);

        // Assert
        await Assert.That(result.BodyFields.ToJsonString()).IsEqualTo("""{"top_k":20,"min_p":0.05,"repetition_penalty":1.1}""");
    }

    [Test]
    [Arguments(ThinkingSendMode.ReasoningEffort, null, """{"reasoning_effort":"high"}""")]
    [Arguments(ThinkingSendMode.ReasoningObject, null, """{"reasoning":{"effort":"high"}}""")]
    [Arguments(ThinkingSendMode.BodyField, "chat_template_kwargs.effort", """{"chat_template_kwargs":{"effort":"high"}}""")]
    public async Task Resolve_ThinkingLevel_UsesConfiguredWireFormat(ThinkingSendMode mode, string? field, string expected)
    {
        // Arrange
        var provider = Provider with { ThinkingSend = new ThinkingSend { Mode = mode, Field = field } };
        var model = new ModelConfig
        {
            Id = "m",
            Levels = new Dictionary<ThinkingLevel, LevelConfig> { [ThinkingLevel.High] = new() { Value = "high" } },
        };

        // Act
        var result = ResolvedRequestParams.Resolve(provider, model, ThinkingLevel.High);

        // Assert
        await Assert.That(result.BodyFields.ToJsonString()).IsEqualTo(expected);
    }

    [Test]
    public async Task Resolve_BodyFieldBooleanValue_IsSentAsBoolean()
    {
        // Arrange
        var provider = Provider with
        {
            ThinkingSend = new ThinkingSend { Mode = ThinkingSendMode.BodyField, Field = "chat_template_kwargs.enable_thinking" },
        };
        var model = new ModelConfig
        {
            Id = "m",
            Levels = new Dictionary<ThinkingLevel, LevelConfig> { [ThinkingLevel.Off] = new() { Value = "false" } },
        };

        // Act
        var result = ResolvedRequestParams.Resolve(provider, model, ThinkingLevel.Off);

        // Assert
        await Assert.That(result.BodyFields.ToJsonString()).IsEqualTo("""{"chat_template_kwargs":{"enable_thinking":false}}""");
    }

    [Test]
    public async Task Resolve_UnsupportedLevel_SendsNothing()
    {
        // Arrange
        var model = new ModelConfig
        {
            Id = "m",
            Levels = new Dictionary<ThinkingLevel, LevelConfig> { [ThinkingLevel.High] = new() { Value = "high" } },
        };

        // Act
        var result = ResolvedRequestParams.Resolve(Provider, model, ThinkingLevel.Low);

        // Assert
        await Assert.That(result.BodyFields).IsEmpty();
    }
}

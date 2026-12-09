using BlazeHarness.Core.Providers;
using System.Text.Json;

namespace BlazeHarness.Core.Tests.Unit.Providers;

internal sealed class ProviderValidatorTests
{
    private static ProviderConfig Valid => new()
    {
        Id = "p",
        DisplayName = "P",
        BaseUrl = new Uri("https://api.example.com/v1"),
        Models = [new ModelConfig { Id = "m", ContextWindow = 8000, MaxOutputTokens = 1000 }],
    };

    [Test]
    public async Task Validate_ValidProvider_HasNoIssues()
    {
        // Act
        var issues = ProviderValidator.Validate(Valid);

        // Assert
        await Assert.That(issues).IsEmpty();
    }

    [Test]
    [Arguments("")]
    [Arguments("not a url")]
    [Arguments("ftp://host/v1")]
#pragma warning disable CA1054 // InlineData requires string constants, including deliberately malformed addresses.
    public async Task Validate_BadBaseUrl_ReportsIssue(string baseUrl)
#pragma warning restore CA1054
    {
        // Act
        var issues = ProviderValidator.Validate(Valid with { BaseUrl = new Uri(baseUrl, UriKind.RelativeOrAbsolute) });

        // Assert
        await Assert.That(issues.Where(i => i.Path == "baseUrl")).HasSingleItem();
    }

    [Test]
    [Arguments("top k")]
    [Arguments("a[0]")]
    [Arguments("a\"b")]
    [Arguments("$.a")]
    public async Task Validate_ExtraKeyThatCannotBeAPath_ReportsIssue(string key)
    {
        // Arrange
        var model = Valid.Models[0] with { SamplingParams = new SamplingParams { Extra = new Dictionary<string, JsonElement> { [key] = JsonElement.Parse("1") } } };

        // Act
        var issues = ProviderValidator.Validate(Valid with { Models = [model] });

        // Assert
        await Assert.That(issues.Where(i => i.Path == "models[0].samplingParams.extra")).HasSingleItem();
    }

    [Test]
    public async Task Validate_ExtraKeyWithDotsAndDashes_IsValid()
    {
        // Arrange
        var model = Valid.Models[0] with { SamplingParams = new SamplingParams { Extra = new Dictionary<string, JsonElement> { ["chat_template_kwargs.enable-thinking"] = JsonElement.Parse("true") } } };

        // Act
        var issues = ProviderValidator.Validate(Valid with { Models = [model] });

        // Assert
        await Assert.That(issues).IsEmpty();
    }

    [Test]
    public async Task Validate_ThinkingFieldWithASpace_ReportsIssue()
    {
        // Act
        var issues = ProviderValidator.Validate(Valid with { ThinkingSend = new ThinkingSend { Mode = ThinkingSendMode.BodyField, Field = "think ing" } });

        // Assert
        await Assert.That(issues.Where(i => i.Path == "thinkingSend.field")).HasSingleItem();
    }

    [Test]
    public async Task Validate_LiteralApiKeyRef_ReportsIssue()
    {
        // Act
        var issues = ProviderValidator.Validate(Valid with { ApiKeyRef = "sk-secret" });

        // Assert
        await Assert.That(issues.Where(i => i.Path == "apiKeyRef")).HasSingleItem();
    }

    [Test]
    public async Task Validate_EnvApiKeyRef_IsAccepted()
    {
        // Act
        var issues = ProviderValidator.Validate(Valid with { ApiKeyRef = "${MY_KEY}" });

        // Assert
        await Assert.That(issues).IsEmpty();
    }

    [Test]
    public async Task Validate_DuplicateModelIds_ReportsIssue()
    {
        // Arrange
        var model = new ModelConfig { Id = "m", ContextWindow = 8000, MaxOutputTokens = 1000 };

        // Act
        var issues = ProviderValidator.Validate(Valid with { Models = [model, model] });

        // Assert
        await Assert.That(issues).Contains(i => i.Code == ValidationCode.ModelIdDuplicate
            && i.Arguments != null && (string?)i.Arguments["id"] == "m");
    }

    [Test]
    public async Task Validate_MaxOutputNotBelowContext_ReportsIssue()
    {
        // Arrange
        var model = new ModelConfig { Id = "m", ContextWindow = 1000, MaxOutputTokens = 1000 };

        // Act
        var issues = ProviderValidator.Validate(Valid with { Models = [model] });

        // Assert
        await Assert.That(issues.Where(i => i.Path.EndsWith("maxOutputTokens", StringComparison.Ordinal))).HasSingleItem();
    }

    [Test]
    public async Task Validate_NonPositiveContextWindow_ReportsIssue()
    {
        // Arrange
        var model = new ModelConfig { Id = "m", ContextWindow = 0, MaxOutputTokens = 100 };

        // Act
        var issues = ProviderValidator.Validate(Valid with { Models = [model] });

        // Assert
        await Assert.That(issues).Contains(i => i.Path.EndsWith("contextWindow", StringComparison.Ordinal));
    }

    [Test]
    [Arguments(2.5)]
    [Arguments(-0.1)]
    public async Task Validate_TemperatureOutOfRange_ReportsIssue(double temperature)
    {
        // Arrange
        var model = new ModelConfig
        {
            Id = "m",
            ContextWindow = 8000,
            MaxOutputTokens = 1000,
            SamplingParams = new SamplingParams { Temperature = temperature },
        };

        // Act
        var issues = ProviderValidator.Validate(Valid with { Models = [model] });

        // Assert
        await Assert.That(issues.Where(i => i.Path.EndsWith("temperature", StringComparison.Ordinal))).HasSingleItem();
    }

    [Test]
    public async Task Validate_LevelOverrideOutOfRange_ReportsIssueAtLevelPath()
    {
        // Arrange
        var model = new ModelConfig
        {
            Id = "m",
            ContextWindow = 8000,
            MaxOutputTokens = 1000,
            Levels = new Dictionary<ThinkingLevel, LevelConfig>
            {
                [ThinkingLevel.High] = new() { Overrides = new SamplingParams { TopP = 3 } },
            },
        };

        // Act
        var issues = ProviderValidator.Validate(Valid with { Models = [model] });

        // Assert
        await Assert.That(issues.Where(i => i.Path.Contains("levels.high", StringComparison.Ordinal))).HasSingleItem();
    }

    [Test]
    public async Task Validate_DefaultLevelTheModelDoesNotSupport_ReportsIssue()
    {
        // Arrange
        var model = new ModelConfig
        {
            Id = "m",
            ContextWindow = 8000,
            MaxOutputTokens = 1000,
            DefaultLevel = ThinkingLevel.High,
            Levels = new Dictionary<ThinkingLevel, LevelConfig> { [ThinkingLevel.Low] = new() },
        };

        // Act
        var issues = ProviderValidator.Validate(Valid with { Models = [model] });

        // Assert
        await Assert.That(issues.Where(i => i.Path.EndsWith("defaultLevel", StringComparison.Ordinal))).HasSingleItem();
    }

    [Test]
    public async Task Validate_LevelsWithoutADefaultLevel_ReportsIssue()
    {
        // Arrange
        var model = new ModelConfig
        {
            Id = "m",
            ContextWindow = 8000,
            MaxOutputTokens = 1000,
            Levels = new Dictionary<ThinkingLevel, LevelConfig> { [ThinkingLevel.Low] = new() },
        };

        // Act
        var issues = ProviderValidator.Validate(Valid with { Models = [model] });

        // Assert
        await Assert.That(issues.Where(i => i.Path.EndsWith("defaultLevel", StringComparison.Ordinal))).HasSingleItem();
    }
}

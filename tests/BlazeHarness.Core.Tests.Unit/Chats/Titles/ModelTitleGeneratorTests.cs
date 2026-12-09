using BlazeHarness.Core.Agent;
using BlazeHarness.Core.Chats.Titles;
using BlazeHarness.Core.Providers;
using BlazeHarness.Tests.Shared;
using BlazeHarness.Tests.Shared.Agent;
using Microsoft.Extensions.AI;

namespace BlazeHarness.Core.Tests.Unit.Chats.Titles;

internal sealed class ModelTitleGeneratorTests
{
    [Test]
    public async Task GenerateAsync_FirstExchange_AsksForAShortCappedTitle(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("Weather "), ScriptedChatClient.Text("forecast")]);
        var sut = Generator(client);

        // Act
        var title = await sut.GenerateAsync(Target(), "What is the weather?", "Sunny.", cancellationToken);

        // Assert
        await Assert.That(title).IsEqualTo("Weather forecast");
        await Assert.That(client.Requests).HasSingleItem();
        var request = client.Requests[0];
        await Assert.That(request[0].Role).IsEqualTo(ChatRole.System);
        await Assert.That(request[1].Text).IsEqualTo("User: What is the weather?\n\nAssistant: Sunny.");
        await Assert.That(client.Options[0]!.MaxOutputTokens).IsEqualTo(256);
    }

    [Test]
    public async Task GenerateAsync_StoppedPartWay_ThrowsCancellationInsteadOfReturningHalfATitle(CancellationToken cancellationToken)
    {
        // Arrange
        using var stop = new CancellationTokenSource();
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("Weath")], cancelAfterwards: stop);
        var sut = Generator(client);

        // Act
        var act = async () => await sut.GenerateAsync(Target(), "What is the weather?", "Sunny.", stop.Token).WaitAsync(TestTimeouts.Default, cancellationToken);

        // Assert
        await Assert.That(act).Throws<OperationCanceledException>();
    }

    [Test]
    public async Task GenerateAsync_LongExchange_SendsOnlyAnExcerpt(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("Long")]);
        var sut = Generator(client);

        // Act
        await sut.GenerateAsync(Target(), new string('a', 5000), new string('b', 5000), cancellationToken);

        // Assert
        await Assert.That(client.Requests[0][1].Text).Length().IsEqualTo("User: ".Length + 601 + "\n\nAssistant: ".Length + 601);
    }

    [Test]
    public async Task GenerateAsync_ModelThatCanThinkOff_TurnsThinkingOff(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("Title")]);
        var sut = Generator(client);
        var model = new ModelConfig
        {
            Id = "m",
            ContextWindow = 8000,
            MaxOutputTokens = 1000,
            Levels = new Dictionary<ThinkingLevel, LevelConfig>
            {
                [ThinkingLevel.Off] = new LevelConfig { Overrides = new SamplingParams { Temperature = 0.1 } },
                [ThinkingLevel.High] = new LevelConfig { Overrides = new SamplingParams { Temperature = 0.9 } },
            },
        };

        // Act
        await sut.GenerateAsync(Target(model, ThinkingLevel.High), "hi", "hello", cancellationToken);

        // Assert
        await Assert.That(client.Options[0]!.Temperature!.Value).IsEqualTo(0.1f).Within(0.001f);
    }

    [Test]
    public async Task GenerateAsync_ServerError_Throws(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([], failure: new InvalidOperationException("down"));
        var sut = Generator(client);

        // Act
#pragma warning disable IDISP013 // The client is disposed after the awaited assertion.
        var act = () => sut.GenerateAsync(Target(), "hi", "hello", cancellationToken);

        // Assert
        await Assert.That(act).Throws<InvalidOperationException>().WithMessage("down", StringComparison.Ordinal);
#pragma warning restore IDISP013
    }

    [Test]
    public async Task GenerateAsync_EmptyAnswer_ReturnsNull(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([]);
        var sut = Generator(client);

        // Act
        var title = await sut.GenerateAsync(Target(), "hi", "hello", cancellationToken);

        // Assert
        await Assert.That(title).IsNull();
    }

    [Test]
    [Arguments("\"Weather forecast\"", "Weather forecast")]
    [Arguments("Title: Weather forecast.", "Weather forecast")]
    [Arguments("**Weather   forecast**", "Weather forecast")]
    [Arguments("“Weather forecast”\n\nThis title covers the forecast.", "Weather forecast")]
    [Arguments("\n\n  Weather forecast  \n", "Weather forecast")]
    [Arguments("\"\"", null)]
    [Arguments("   ", null)]
    public async Task Clean_ModelAnswer_ReturnsATidyTitle(string raw, string? expected)
    {
        // Arrange / Act
        var title = ModelTitleGenerator.Clean(raw);

        // Assert
        await Assert.That(title).IsEqualTo(expected);
    }

    [Test]
    public async Task Clean_VeryLongAnswer_IsCutShort()
    {
        // Arrange
        var raw = new string('a', 200);

        // Act
        var title = ModelTitleGenerator.Clean(raw);

        // Assert
        await Assert.That(title).Length().IsEqualTo(ModelTitleGenerator.MaxTitleLength + 1);
        await Assert.That(title).EndsWith("…");
    }

    private static ModelTitleGenerator Generator(IChatClient client)
    {
        return new ModelTitleGenerator((_, _) => Task.FromResult(client), TimeProvider.System);
    }

    private static ChatTarget Target(ModelConfig? model = null, ThinkingLevel? level = null)
    {
        model ??= new ModelConfig { Id = "m", ContextWindow = 8000, MaxOutputTokens = 1000 };
        var provider = new ProviderConfig { Id = "p", DisplayName = "P", BaseUrl = new Uri("http://localhost/v1"), LegacyMaxTokens = false, Models = [model] };
        return new ChatTarget(provider, model, level);
    }
}

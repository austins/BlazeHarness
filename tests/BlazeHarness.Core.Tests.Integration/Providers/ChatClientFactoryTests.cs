using BlazeHarness.Core.Providers;
using BlazeHarness.Tests.Shared.Providers;
using Microsoft.Extensions.AI;
using System.Net;
using System.Text.Json;

namespace BlazeHarness.Core.Tests.Integration.Providers;

internal sealed class ChatClientFactoryTests
{
    private const string Chunk1 =
        """{"id":"1","object":"chat.completion.chunk","model":"m","choices":[{"index":0,"delta":{"role":"assistant","reasoning_content":"thinking..."},"finish_reason":null}]}""";

    private const string Chunk2 =
        """{"id":"1","object":"chat.completion.chunk","model":"m","choices":[{"index":0,"delta":{"content":"Hello"},"finish_reason":null}]}""";

    private const string Chunk3 =
        """{"id":"1","object":"chat.completion.chunk","model":"m","choices":[{"index":0,"delta":{"tool_calls":[{"index":0,"id":"call_1","type":"function","function":{"name":"read_file","arguments":"{\"path\":\"a\"}"}}]},"finish_reason":null}]}""";

    private const string Chunk4 =
        """{"id":"1","object":"chat.completion.chunk","model":"m","choices":[{"index":0,"delta":{},"finish_reason":"tool_calls"}]}""";

    private const string UsageChunk =
        """{"id":"1","object":"chat.completion.chunk","model":"m","choices":[],"usage":{"prompt_tokens":120,"completion_tokens":7,"total_tokens":127,"prompt_tokens_details":{"cached_tokens":100}}}""";

    [Test]
    public async Task Streaming_ReasoningToolCallsAndUsage_AreAllReachable(CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new FakeOpenAiServer([Chunk1, Chunk2, Chunk3, Chunk4, UsageChunk]);
        var (provider, model) = CreateProvider(server.BaseUrl);
        using var http = new HttpClient();
        using var client = ChatClientFactory.Create(provider, model.Id, "key", http);
        var options = ChatClientFactory.BuildOptions(provider, model, ThinkingLevel.High);

        // Act
        var updates = new List<ChatResponseUpdate>();
        await foreach (var update in client.GetStreamingResponseAsync(
                           [new ChatMessage(ChatRole.User, "hi")],
                           options,
                           cancellationToken))
        {
            updates.Add(update);
        }

        // Assert
        await Assert.That(updates.SelectMany(u => u.Contents).OfType<TextContent>().Select(c => c.Text)).Contains("Hello");
        await Assert.That(updates.SelectMany(u => u.Contents).OfType<FunctionCallContent>().Where(c => c.Name == "read_file")).HasSingleItem();

        var usage = updates.SelectMany(u => u.Contents).OfType<UsageContent>().Single().Details;
        await Assert.That(usage.InputTokenCount).IsEqualTo(120);
        await Assert.That(usage.CachedInputTokenCount).IsEqualTo(100);

        var reasoning = updates.SelectMany(u => u.Contents).OfType<TextReasoningContent>().Select(c => c.Text);
        await Assert.That(reasoning).Contains("thinking...");
    }

    [Test]
    public async Task Streaming_StoppedAtTheOutputLimit_ReportsAFinishReasonOfLength(CancellationToken cancellationToken)
    {
        // Arrange
        const string cutOff = """{"id":"1","object":"chat.completion.chunk","model":"m","choices":[{"index":0,"delta":{},"finish_reason":"length"}]}""";
        using var server = new FakeOpenAiServer([Chunk2, cutOff, UsageChunk]);
        var (provider, model) = CreateProvider(server.BaseUrl);
        using var http = new HttpClient();
        using var client = ChatClientFactory.Create(provider, model.Id, "key", http);

        // Act
        var updates = new List<ChatResponseUpdate>();
        await foreach (var update in client.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "hi")], null, cancellationToken))
        {
            updates.Add(update);
        }

        // Assert
        await Assert.That(updates.Select(u => u.FinishReason)).Contains(ChatFinishReason.Length);
    }

    [Test]
    public async Task Request_SamplingAndThinking_AreSerializedAsConfigured(CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new FakeOpenAiServer([Chunk2, UsageChunk]);
        var (provider, model) = CreateProvider(server.BaseUrl);
        using var http = new HttpClient();
        using var client = ChatClientFactory.Create(provider, model.Id, "key", http);
        var options = ChatClientFactory.BuildOptions(provider, model, ThinkingLevel.Off);

        // Act
        var count = 0;
        await foreach (var unused in client.GetStreamingResponseAsync(
                           [new ChatMessage(ChatRole.User, "hi")],
                           options,
                           cancellationToken))
        {
            count++;
        }

        await Assert.That(count).IsGreaterThan(0);

        // Assert
        TestContext.Current!.Output.WriteLine(server.RequestBodies.Single());
        using var body = JsonDocument.Parse(server.RequestBodies.Single());
        var root = body.RootElement;
        await Assert.That(root.GetProperty("temperature").GetDouble()).IsEqualTo(0.7);
        await Assert.That(root.GetProperty("top_k").GetInt32()).IsEqualTo(20);
        await Assert.That(root.GetProperty("chat_template_kwargs").GetProperty("enable_thinking").GetBoolean()).IsFalse();
        await Assert.That(root.GetProperty("max_tokens").GetInt32()).IsEqualTo(1024);
        await Assert.That(root.GetProperty("stream_options").GetProperty("include_usage").GetBoolean()).IsTrue();
    }

    [Test]
    public async Task Request_EarlierThinking_IsSentBackAsReasoningContent(CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new FakeOpenAiServer([Chunk2]);
        var (provider, model) = CreateProvider(server.BaseUrl);
        using var http = new HttpClient();
        using var client = ChatClientFactory.Create(provider, model.Id, null, http);
        List<ChatMessage> history =
        [
            new(ChatRole.User, "first"),
            new(ChatRole.Assistant, [new TextReasoningContent("old thought"), new TextContent("answer")]),
            new(ChatRole.User, "second"),
            new(ChatRole.Assistant, [new TextReasoningContent("plan"), new FunctionCallContent("call_1", "read_file", new Dictionary<string, object?> { ["path"] = "a" })]),
            new(ChatRole.Tool, [new FunctionResultContent("call_1", "text")]),
        ];

        // Act
        await client.GetStreamingResponseAsync(history, ChatClientFactory.BuildOptions(provider, model, null), cancellationToken)
            .ToChatResponseAsync(cancellationToken);

        // Assert
        using var body = JsonDocument.Parse(server.RequestBodies.Single());
        var messages = body.RootElement.GetProperty("messages");
        await Assert.That(messages[1].GetProperty("reasoning_content").GetString()).IsEqualTo("old thought");
        await Assert.That(messages[1].GetProperty("content").ToString()).Contains("answer");
        await Assert.That(messages[3].GetProperty("reasoning_content").GetString()).IsEqualTo("plan");
        var call = messages[3].GetProperty("tool_calls")[0];
        await Assert.That(call.GetProperty("id").GetString()).IsEqualTo("call_1");
        using var arguments = JsonDocument.Parse(call.GetProperty("function").GetProperty("arguments").GetString()!);
        await Assert.That(arguments.RootElement.GetProperty("path").GetString()).IsEqualTo("a");
    }

    [Test]
    public async Task Request_StreamUsageDisabled_OmitsStreamOptions(CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new FakeOpenAiServer([Chunk2]);
        var (provider, model) = CreateProvider(server.BaseUrl);
        provider = provider with { SendStreamUsage = false };
        using var http = new HttpClient();
        using var client = ChatClientFactory.Create(provider, model.Id, null, http);

        // Act
        await client.GetStreamingResponseAsync(
                [new ChatMessage(ChatRole.User, "hi")],
                ChatClientFactory.BuildOptions(provider, model, null),
                cancellationToken)
            .ToChatResponseAsync(cancellationToken);

        // Assert
        await Assert.That(server.RequestBodies.Single()).DoesNotContain("stream_options");
    }

    [Test]
    public async Task Request_TransientFailure_IsRetried(CancellationToken cancellationToken)
    {
        // Arrange
        using var server = new FakeOpenAiServer(
            _ => [Chunk2, UsageChunk],
            n => n == 1 ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK);
        var (provider, model) = CreateProvider(server.BaseUrl);
        using var http = new HttpClient();
        using var client = ChatClientFactory.Create(provider, model.Id, "key", http, new NoDelayRetryPolicy(1));

        // Act
        var response = await client.GetStreamingResponseAsync(
                [new ChatMessage(ChatRole.User, "hi")],
                ChatClientFactory.BuildOptions(provider, model, null),
                cancellationToken)
            .ToChatResponseAsync(cancellationToken);

        // Assert
        await Assert.That(server.RequestCount).IsEqualTo(2);
        await Assert.That(response.Text).Contains("Hello");
    }

    private static (ProviderConfig Provider, ModelConfig Model) CreateProvider(Uri baseUrl)
    {
        var model = new ModelConfig
        {
            Id = "m",
            ContextWindow = 8192,
            MaxOutputTokens = 1024,
            Reasoning = true,
            SamplingParams = new SamplingParams { Temperature = 0.7, TopK = 20 },
            Levels = new Dictionary<ThinkingLevel, LevelConfig>
            {
                [ThinkingLevel.Off] = new() { Value = "false" },
                [ThinkingLevel.High] = new() { Value = "true" },
            },
        };

        var provider = new ProviderConfig
        {
            Id = "fake",
            DisplayName = "Fake",
            BaseUrl = baseUrl,
            ThinkingSend = new ThinkingSend { Mode = ThinkingSendMode.BodyField, Field = "chat_template_kwargs.enable_thinking" },
            Models = [model],
        };

        return (provider, model);
    }
}

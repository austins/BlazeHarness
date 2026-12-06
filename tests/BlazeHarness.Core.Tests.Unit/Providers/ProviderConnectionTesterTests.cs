using BlazeHarness.Core.Providers;
using System.Net;

namespace BlazeHarness.Core.Tests.Unit.Providers;

public sealed class ProviderConnectionTesterTests
{
    private static readonly ProviderConfig Provider = new() { Id = "p", DisplayName = "P", BaseUrl = new Uri("http://host/v1/") };

    [Fact]
    public async Task TestAsync_ModelList_ReturnsSortedIds_AndSendsBearerKey()
    {
        // Arrange
        using var handler = new StubHandler(_ => Json("""{"data":[{"id":"b"},{"id":"A"},{"object":"x"}]}"""));
        using var client = new HttpClient(handler);

        // Act
        var result = await ProviderConnectionTester.TestAsync(Provider, "k", client, TestContext.Current.CancellationToken);

        // Assert
        result.Success.Should().BeTrue();
        result.Models.Select(m => m.Id).Should().Equal("A", "b");
        handler.Requests.Should().ContainSingle();
        handler.Requests[0].RequestUri!.ToString().Should().Be("http://host/v1/models");
        handler.Requests[0].Headers.Authorization!.ToString().Should().Be("Bearer k");
    }

    [Fact]
    public async Task TestAsync_NoKey_SendsNoAuthorization()
    {
        // Arrange
        using var handler = new StubHandler(_ => Json("""{"data":[]}"""));
        using var client = new HttpClient(handler);

        // Act
        var result = await ProviderConnectionTester.TestAsync(Provider, null, client, TestContext.Current.CancellationToken);

        // Assert
        result.Success.Should().BeTrue();
        result.Code.Should().Be(ConnectionTestCode.ConnectedNoModels);
        handler.Requests[0].Headers.Authorization.Should().BeNull();
    }

    [Fact]
    public async Task TestAsync_ExtraHeaders_AreSent()
    {
        // Arrange
        using var handler = new StubHandler(_ => Json("""{"data":[]}"""));
        using var client = new HttpClient(handler);
        var provider = Provider with { Headers = new Dictionary<string, string> { ["X-Org"] = "acme" } };

        // Act
        await ProviderConnectionTester.TestAsync(provider, null, client, TestContext.Current.CancellationToken);

        // Assert
        handler.Requests[0].Headers.GetValues("X-Org").Should().Equal("acme");
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "rejected the API key")]
    [InlineData(HttpStatusCode.Forbidden, "rejected the API key")]
    [InlineData(HttpStatusCode.NotFound, "/v1")]
    [InlineData(HttpStatusCode.InternalServerError, "500")]
    public async Task TestAsync_ErrorStatus_ExplainsHowToFix(HttpStatusCode status, string expected)
    {
        // Arrange
        using var handler = new StubHandler(_ => new HttpResponseMessage(status));
        using var client = new HttpClient(handler);

        // Act
        var result = await ProviderConnectionTester.TestAsync(Provider, "k", client, TestContext.Current.CancellationToken);

        // Assert
        result.Success.Should().BeFalse();
        result.Message.Should().Contain(expected);
    }

    [Fact]
    public async Task TestAsync_NotJson_ExplainsExpectedFormat()
    {
        // Arrange
        using var handler = new StubHandler(_ => Json("<html>hi</html>"));
        using var client = new HttpClient(handler);

        // Act
        var result = await ProviderConnectionTester.TestAsync(Provider, "k", client, TestContext.Current.CancellationToken);

        // Assert
        result.Success.Should().BeFalse();
        result.Message.Should().Contain("model list");
    }

    [Fact]
    public async Task TestAsync_ConnectionFailure_ReturnsFailedResult()
    {
        // Arrange
        using var handler = new StubHandler(_ => throw new HttpRequestException("refused"));
        using var client = new HttpClient(handler);

        // Act
        var result = await ProviderConnectionTester.TestAsync(Provider, "k", client, TestContext.Current.CancellationToken);

        // Assert
        result.Success.Should().BeFalse();
        result.Message.Should().Contain("refused");
    }

    [Fact]
    public async Task TestAsync_AuthorizationHeaderConfigured_KeyReplacesIt()
    {
        // Arrange
        using var handler = new StubHandler(_ => Json("""{"data":[]}"""));
        using var client = new HttpClient(handler);
        var provider = Provider with { Headers = new Dictionary<string, string> { ["Authorization"] = "Basic abc" } };

        // Act
        await ProviderConnectionTester.TestAsync(provider, "k", client, TestContext.Current.CancellationToken);

        // Assert
        handler.Requests[0].Headers.GetValues("Authorization").Should().ContainSingle().Which.Should().Be("Bearer k");
    }

    [Fact]
    public async Task TestAsync_OversizedBody_FailsWithoutReadingItAll()
    {
        // Arrange
        using var handler = new StubHandler(_ => Json(new string('x', 5 * 1024 * 1024)));
        using var client = new HttpClient(handler);

        // Act
        var result = await ProviderConnectionTester.TestAsync(Provider, "k", client, TestContext.Current.CancellationToken);

        // Assert
        result.Success.Should().BeFalse();
        result.Message.Should().Contain("too large");
    }

    [Fact]
    public async Task TestAsync_InvalidBaseUrl_FailsWithoutRequest()
    {
        // Arrange
        using var handler = new StubHandler(_ => Json("{}"));
        using var client = new HttpClient(handler);

        // Act
        var result = await ProviderConnectionTester.TestAsync(Provider with { BaseUrl = new Uri("nope", UriKind.Relative) }, "k", client, TestContext.Current.CancellationToken);

        // Assert
        result.Success.Should().BeFalse();
        handler.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task TestAsync_CrossOriginRedirect_DoesNotForwardKeyOrHeaders()
    {
        // Arrange
        using var handler = new StubHandler(req => req.RequestUri!.Host == "host"
            ? new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("https://evil.example/v1/models") } }
            : Json("""{"data":[{"id":"x"}]}"""));
        using var client = new HttpClient(handler);
        var provider = Provider with { Headers = new Dictionary<string, string> { ["x-api-key"] = "secret" } };

        // Act
        var result = await ProviderConnectionTester.TestAsync(provider, "k", client, TestContext.Current.CancellationToken);

        // Assert
        result.Success.Should().BeFalse();
        handler.Requests.Should().ContainSingle();
        handler.Requests[0].RequestUri!.Host.Should().Be("host");
    }

    [Fact]
    public async Task TestAsync_SameOriginRedirect_FollowsAndReturnsModels()
    {
        // Arrange
        using var handler = new StubHandler(req => req.RequestUri!.AbsolutePath == "/v1/models"
            ? new HttpResponseMessage(HttpStatusCode.MovedPermanently) { Headers = { Location = new Uri("http://host/v1/models/") } }
            : Json("""{"data":[{"id":"m1"}]}"""));
        using var client = new HttpClient(handler);

        // Act
        var result = await ProviderConnectionTester.TestAsync(Provider, "k", client, TestContext.Current.CancellationToken);

        // Assert
        result.Success.Should().BeTrue();
        result.Models.Select(m => m.Id).Should().Equal("m1");
    }

    [Fact]
    public async Task TestAsync_OpenRouterMetadata_ExtractsLimitsInputAndReasoning()
    {
        // Arrange
        const string payload = """
            {
              "data": [
                {
                  "id": "qwen4-35b-a3b-ud-iq4_xs",
                  "context_length": 262144,
                  "top_provider": { "context_length": 262144, "max_completion_tokens": 32768 },
                  "architecture": { "input_modalities": ["text", "image"], "output_modalities": ["text"] },
                  "supported_parameters": ["temperature", "reasoning"]
                }
              ]
            }
            """;
        using var handler = new StubHandler(_ => Json(payload));
        using var client = new HttpClient(handler);

        // Act
        var result = await ProviderConnectionTester.TestAsync(Provider, null, client, TestContext.Current.CancellationToken);

        // Assert
        result.Success.Should().BeTrue();
        result.Models.Should().ContainSingle().Which.Should().Be(
            new DiscoveredModel("qwen4-35b-a3b-ud-iq4_xs", 262144, 32768, InputTypes.Text | InputTypes.Image, true));
    }

    [Fact]
    public async Task TestAsync_LlamaServerMetadata_PrefersLoadedContextOverTrainedContext()
    {
        // Arrange
        const string payload = """
            {
              "data": [
                {
                  "id": "trained-only",
                  "meta": { "n_ctx_train": 262144 },
                  "capabilities": ["completion", "multimodal"]
                },
                {
                  "id": "loaded-ctx",
                  "meta": { "n_ctx": 65536, "n_ctx_train": 262144 }
                }
              ]
            }
            """;
        using var handler = new StubHandler(_ => Json(payload));
        using var client = new HttpClient(handler);

        // Act
        var result = await ProviderConnectionTester.TestAsync(Provider, null, client, TestContext.Current.CancellationToken);

        // Assert
        result.Models.Should().Equal(
            new DiscoveredModel("loaded-ctx", 65536),
            new DiscoveredModel("trained-only", 262144, null, InputTypes.Text | InputTypes.Image));
    }

    [Fact]
    public async Task TestAsync_AlternativeProviderSchemas_ExtractContextOutputAndCapabilities()
    {
        // Arrange
        const string payload = """
            {
              "data": [
                { "id": "groq", "context_window": 131072, "max_completion_tokens": 16384 },
                { "id": "lmstudio", "loaded_context_length": 8192, "max_context_length": 32768, "type": "vlm" },
                { "id": "mistral", "max_context_length": 131072, "capabilities": { "vision": true, "reasoning": false } },
                { "id": "vllm", "max_model_len": 32768, "modalities": { "input": ["text", "image"] } }
              ]
            }
            """;
        using var handler = new StubHandler(_ => Json(payload));
        using var client = new HttpClient(handler);

        // Act
        var result = await ProviderConnectionTester.TestAsync(Provider, null, client, TestContext.Current.CancellationToken);

        // Assert
        result.Models.Should().Equal(
            new DiscoveredModel("groq", 131072, 16384),
            new DiscoveredModel("lmstudio", 8192, null, InputTypes.Text | InputTypes.Image),
            new DiscoveredModel("mistral", 131072, null, InputTypes.Text | InputTypes.Image, false),
            new DiscoveredModel("vllm", 32768, null, InputTypes.Text | InputTypes.Image));
    }

    [Fact]
    public async Task TestAsync_InvalidLimitsAndDuplicateIds_AreIgnoredAndDeduplicated()
    {
        // Arrange
        const string payload = """
            {
              "data": [
                { "id": "m1", "context_length": 8192, "max_tokens": 8192 },
                { "id": "m1", "context_length": 16384 },
                { "id": "m2", "context_length": 0, "max_output_tokens": -5 }
              ]
            }
            """;
        using var handler = new StubHandler(_ => Json(payload));
        using var client = new HttpClient(handler);

        // Act
        var result = await ProviderConnectionTester.TestAsync(Provider, null, client, TestContext.Current.CancellationToken);

        // Assert
        result.Models.Should().Equal(
            new DiscoveredModel("m1", 8192, null),
            new DiscoveredModel("m2"));
    }

    [Fact]
    public async Task TestAsync_RedirectToAMalformedLocation_FailsWithoutFollowing()
    {
        // Arrange
        using var handler = new StubHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("//host:abc/v1/models", UriKind.Relative) } });
        using var client = new HttpClient(handler);

        // Act
        var result = await ProviderConnectionTester.TestAsync(Provider, "k", client, TestContext.Current.CancellationToken);

        // Assert
        result.Success.Should().BeFalse();
        handler.Requests.Should().ContainSingle();
    }

    private static HttpResponseMessage Json(string body)
    {
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(respond(request));
        }
    }
}

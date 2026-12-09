using BlazeHarness.Core.Providers;
using System.Net;
using TUnit.Mocks.Http;

namespace BlazeHarness.Core.Tests.Unit.Providers;

internal sealed class ProviderConnectionTesterTests
{
#pragma warning disable S5332 // The URLs are sample endpoints for a fake handler; nothing connects to them.
    private static readonly ProviderConfig Provider = new() { Id = "p", DisplayName = "P", BaseUrl = new Uri("http://host/v1/") };
#pragma warning restore S5332

    [Test]
    public async Task TestAsync_ModelList_ReturnsSortedIds_AndSendsBearerKey(CancellationToken cancellationToken)
    {
        // Arrange
        using var handler = Stub(_ => Json("""{"data":[{"id":"b"},{"id":"A"},{"object":"x"}]}"""));
        using var client = new HttpClient(handler);

        // Act
        var result = await ProviderConnectionTester.TestAsync(Provider, "k", client, cancellationToken);

        // Assert
        await Assert.That(result.Success).IsTrue();
        await Assert.That(result.Models.Select(m => m.Id)).IsEquivalentTo(["A", "b"], CollectionOrdering.Matching);
        await Assert.That(handler.Requests).HasSingleItem();
#pragma warning disable S5332 // The URLs are sample endpoints for a fake handler; nothing connects to them.
        await Assert.That(handler.Requests[0].RequestUri!.ToString()).IsEqualTo("http://host/v1/models");
#pragma warning restore S5332
        await Assert.That(handler.Requests[0].Headers["Authorization"]).IsEquivalentTo(["Bearer k"]);
    }

    [Test]
    public async Task TestAsync_NoKey_SendsNoAuthorization(CancellationToken cancellationToken)
    {
        // Arrange
        using var handler = Stub(_ => Json("""{"data":[]}"""));
        using var client = new HttpClient(handler);

        // Act
        var result = await ProviderConnectionTester.TestAsync(Provider, null, client, cancellationToken);

        // Assert
        await Assert.That(result.Success).IsTrue();
        await Assert.That(result.Code).IsEqualTo(ConnectionTestCode.ConnectedNoModels);
        await Assert.That(handler.Requests[0].Headers.ContainsKey("Authorization")).IsFalse();
    }

    [Test]
    public async Task TestAsync_ExtraHeaders_AreSent(CancellationToken cancellationToken)
    {
        // Arrange
        using var handler = Stub(_ => Json("""{"data":[]}"""));
        using var client = new HttpClient(handler);
        var provider = Provider with { Headers = new Dictionary<string, string> { ["X-Org"] = "acme" } };

        // Act
        await ProviderConnectionTester.TestAsync(provider, null, client, cancellationToken);

        // Assert
        await Assert.That(handler.Requests[0].Headers["X-Org"]).IsEquivalentTo(["acme"]);
    }

    [Test]
    [Arguments(HttpStatusCode.Unauthorized, "rejected the API key")]
    [Arguments(HttpStatusCode.Forbidden, "rejected the API key")]
    [Arguments(HttpStatusCode.NotFound, "/v1")]
    [Arguments(HttpStatusCode.InternalServerError, "500")]
    public async Task TestAsync_ErrorStatus_ExplainsHowToFix(HttpStatusCode status, string expected, CancellationToken cancellationToken)
    {
        // Arrange
        using var handler = Stub(_ => new HttpResponseMessage(status));
        using var client = new HttpClient(handler);

        // Act
        var result = await ProviderConnectionTester.TestAsync(Provider, "k", client, cancellationToken);

        // Assert
        await Assert.That(result.Success).IsFalse();
        await Assert.That(result.Message).Contains(expected);
    }

    [Test]
    public async Task TestAsync_NotJson_ExplainsExpectedFormat(CancellationToken cancellationToken)
    {
        // Arrange
        using var handler = Stub(_ => Json("<html>hi</html>"));
        using var client = new HttpClient(handler);

        // Act
        var result = await ProviderConnectionTester.TestAsync(Provider, "k", client, cancellationToken);

        // Assert
        await Assert.That(result.Success).IsFalse();
        await Assert.That(result.Message).Contains("model list");
    }

    [Test]
    public async Task TestAsync_ConnectionFailure_ReturnsFailedResult(CancellationToken cancellationToken)
    {
        // Arrange
        using var handler = Stub(_ => throw new HttpRequestException("refused"));
        using var client = new HttpClient(handler);

        // Act
        var result = await ProviderConnectionTester.TestAsync(Provider, "k", client, cancellationToken);

        // Assert
        await Assert.That(result.Success).IsFalse();
        await Assert.That(result.Message).Contains("refused");
    }

    [Test]
    public async Task TestAsync_AuthorizationHeaderConfigured_KeyReplacesIt(CancellationToken cancellationToken)
    {
        // Arrange
        using var handler = Stub(_ => Json("""{"data":[]}"""));
        using var client = new HttpClient(handler);
        var provider = Provider with { Headers = new Dictionary<string, string> { ["Authorization"] = "Basic abc" } };

        // Act
        await ProviderConnectionTester.TestAsync(provider, "k", client, cancellationToken);

        // Assert
        var value = await Assert.That(handler.Requests[0].Headers["Authorization"]).HasSingleItem();
        await Assert.That(value).IsEqualTo("Bearer k");
    }

    [Test]
    public async Task TestAsync_OversizedBody_FailsWithoutReadingItAll(CancellationToken cancellationToken)
    {
        // Arrange
        using var handler = Stub(_ => Json(new string('x', 5 * 1024 * 1024)));
        using var client = new HttpClient(handler);

        // Act
        var result = await ProviderConnectionTester.TestAsync(Provider, "k", client, cancellationToken);

        // Assert
        await Assert.That(result.Success).IsFalse();
        await Assert.That(result.Message).Contains("too large");
    }

    [Test]
    public async Task TestAsync_InvalidBaseUrl_FailsWithoutRequest(CancellationToken cancellationToken)
    {
        // Arrange
        using var handler = Stub(_ => Json("{}"));
        using var client = new HttpClient(handler);

        // Act
        var result = await ProviderConnectionTester.TestAsync(Provider with { BaseUrl = new Uri("nope", UriKind.Relative) }, "k", client, cancellationToken);

        // Assert
        await Assert.That(result.Success).IsFalse();
        await Assert.That(handler.Requests).IsEmpty();
    }

    [Test]
    public async Task TestAsync_CrossOriginRedirect_DoesNotForwardKeyOrHeaders(CancellationToken cancellationToken)
    {
        // Arrange
        using var handler = Stub(req => req.RequestUri!.Host == "host"
            ? new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("https://evil.example/v1/models") } }
            : Json("""{"data":[{"id":"x"}]}"""));
        using var client = new HttpClient(handler);
        var provider = Provider with { Headers = new Dictionary<string, string> { ["x-api-key"] = "secret" } };

        // Act
        var result = await ProviderConnectionTester.TestAsync(provider, "k", client, cancellationToken);

        // Assert
        await Assert.That(result.Success).IsFalse();
        await Assert.That(handler.Requests).HasSingleItem();
        await Assert.That(handler.Requests[0].RequestUri!.Host).IsEqualTo("host");
    }

    [Test]
    public async Task TestAsync_SameOriginRedirect_FollowsAndReturnsModels(CancellationToken cancellationToken)
    {
        // Arrange
        using var handler = Stub(req => req.RequestUri!.AbsolutePath == "/v1/models"
#pragma warning disable S5332 // The URLs are sample endpoints for a fake handler; nothing connects to them.
            ? new HttpResponseMessage(HttpStatusCode.MovedPermanently) { Headers = { Location = new Uri("http://host/v1/models/") } }
#pragma warning restore S5332
            : Json("""{"data":[{"id":"m1"}]}"""));
        using var client = new HttpClient(handler);

        // Act
        var result = await ProviderConnectionTester.TestAsync(Provider, "k", client, cancellationToken);

        // Assert
        await Assert.That(result.Success).IsTrue();
        await Assert.That(result.Models.Select(m => m.Id)).IsEquivalentTo(["m1"]);
    }

    [Test]
    public async Task TestAsync_OpenRouterMetadata_ExtractsLimitsInputAndReasoning(CancellationToken cancellationToken)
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
        using var handler = Stub(_ => Json(payload));
        using var client = new HttpClient(handler);

        // Act
        var result = await ProviderConnectionTester.TestAsync(Provider, null, client, cancellationToken);

        // Assert
        await Assert.That(result.Success).IsTrue();
        var model = await Assert.That(result.Models).HasSingleItem();
        await Assert.That(model).IsEqualTo(
            new DiscoveredModel("qwen4-35b-a3b-ud-iq4_xs", 262144, 32768, InputTypes.Text | InputTypes.Image, true));
    }

    [Test]
    public async Task TestAsync_LlamaServerMetadata_PrefersLoadedContextOverTrainedContext(CancellationToken cancellationToken)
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
        using var handler = Stub(_ => Json(payload));
        using var client = new HttpClient(handler);

        // Act
        var result = await ProviderConnectionTester.TestAsync(Provider, null, client, cancellationToken);

        // Assert
        await Assert.That(result.Models).IsEquivalentTo(
            [
                new DiscoveredModel("loaded-ctx", 65536),
                new DiscoveredModel("trained-only", 262144, null, InputTypes.Text | InputTypes.Image),
            ],
            CollectionOrdering.Matching);
    }

    [Test]
    public async Task TestAsync_AlternativeProviderSchemas_ExtractContextOutputAndCapabilities(CancellationToken cancellationToken)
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
        using var handler = Stub(_ => Json(payload));
        using var client = new HttpClient(handler);

        // Act
        var result = await ProviderConnectionTester.TestAsync(Provider, null, client, cancellationToken);

        // Assert
        await Assert.That(result.Models).IsEquivalentTo(
            [
                new DiscoveredModel("groq", 131072, 16384),
                new DiscoveredModel("lmstudio", 8192, null, InputTypes.Text | InputTypes.Image),
                new DiscoveredModel("mistral", 131072, null, InputTypes.Text | InputTypes.Image, false),
                new DiscoveredModel("vllm", 32768, null, InputTypes.Text | InputTypes.Image),
            ],
            CollectionOrdering.Matching);
    }

    [Test]
    public async Task TestAsync_InvalidLimitsAndDuplicateIds_AreIgnoredAndDeduplicated(CancellationToken cancellationToken)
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
        using var handler = Stub(_ => Json(payload));
        using var client = new HttpClient(handler);

        // Act
        var result = await ProviderConnectionTester.TestAsync(Provider, null, client, cancellationToken);

        // Assert
        await Assert.That(result.Models).IsEquivalentTo(
            [
                new DiscoveredModel("m1", 8192, null),
                new DiscoveredModel("m2"),
            ],
            CollectionOrdering.Matching);
    }

    [Test]
    public async Task TestAsync_RedirectToAMalformedLocation_FailsWithoutFollowing(CancellationToken cancellationToken)
    {
        // Arrange
        using var handler = Stub(_ =>
            new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("//host:abc/v1/models", UriKind.Relative) } });
        using var client = new HttpClient(handler);

        // Act
        var result = await ProviderConnectionTester.TestAsync(Provider, "k", client, cancellationToken);

        // Assert
        await Assert.That(result.Success).IsFalse();
        await Assert.That(handler.Requests).HasSingleItem();
    }

    private static MockHttpHandler Stub(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var handler = new MockHttpHandler();
        handler.OnAnyRequest().RespondWith(respond);
        return handler;
    }

    private static HttpResponseMessage Json(string body)
    {
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };
    }
}

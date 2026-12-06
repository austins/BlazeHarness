namespace BlazeHarness.Core.Providers;

/// <summary>
/// A model reported by a provider's <c>/models</c> endpoint, with any metadata the server included.
/// </summary>
/// <param name="Id">The model identifier.</param>
/// <param name="ContextWindow">The context window in tokens, when reported by the server.</param>
/// <param name="MaxOutputTokens">The maximum output tokens per response, when reported by the server.</param>
/// <param name="Input">The supported input types, when reported by the server.</param>
/// <param name="Reasoning">Whether the model supports reasoning output, when reported by the server.</param>
public sealed record DiscoveredModel(
    string Id,
    int? ContextWindow = null,
    int? MaxOutputTokens = null,
    InputTypes? Input = null,
    bool? Reasoning = null);

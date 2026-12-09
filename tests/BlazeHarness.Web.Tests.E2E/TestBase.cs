using BlazeHarness.Core.Config;
using BlazeHarness.Core.Providers;
using BlazeHarness.Tests.Shared;
using BlazeHarness.Tests.Shared.Providers;
using System.Text.Json;

namespace BlazeHarness.Web.Tests.E2E;

/// <summary>
/// Gives each test its own app instance (data folder, fake provider) and a fresh browser page.
/// </summary>
/// <remarks>
/// The launch token works once, so a shared app could not serve parallel tests. The browser is shared and each test
/// gets its own context, so cookies never leak between tests.
/// </remarks>
#pragma warning disable CA1001, IDISP006, TUnit0023 // The fields are disposed by DisposeAsyncCore, which the [After(Test)] DisposeAsync calls; the analyzers do not follow that virtual call.
internal abstract class TestBase
{
    protected const string ProviderName = "Fake Provider";
    private const string ModelId = "fake-model";

    private readonly TempFolder _home = new("bh-e2e-");
    private readonly FakeOpenAiServer _provider;
    private AppFactory? _factory;
    private IBrowserContext? _context;

    protected TestBase()
    {
        _provider = new FakeOpenAiServer(ChunksFor);
    }

    protected TempFolder ProjectFolder { get; } = new("bh-e2e-folder-");

    protected IPage Page { get; private set; } = null!;

    protected AppFactory Factory => _factory!;

    [Before(Test)]
    public async Task InitializeAsync()
    {
        var providers = new ProvidersDocument
        {
            Providers =
            [
                new ProviderConfig
                {
                    Id = "fake",
                    DisplayName = ProviderName,
                    BaseUrl = _provider.BaseUrl,
                    Models = [new ModelConfig { Id = ModelId, ContextWindow = 16384, MaxOutputTokens = 1024 }],
                },
            ],
        };
        var config = new AppConfig
        {
            DefaultProviderId = "fake",
            DefaultModelId = ModelId,
        };
        await File.WriteAllTextAsync(_home.Combine("providers.json"), JsonSerializer.Serialize(providers, JsonDefaults.Options), TestContext.Current!.Execution.CancellationToken);
        await File.WriteAllTextAsync(_home.Combine("config.json"), JsonSerializer.Serialize(config, JsonDefaults.Options), TestContext.Current.Execution.CancellationToken);

#pragma warning disable IDISP003 // Set once per test.
        _factory = new AppFactory(_home.Root);
        _context = await BrowserFixture.Browser!.NewContextAsync(new BrowserNewContextOptions { BaseURL = _factory.ClientOptions.BaseAddress.AbsoluteUri });
        _context.SetDefaultTimeout((float)TestTimeouts.Default.TotalMilliseconds);
        Page = await _context.NewPageAsync();
#pragma warning restore IDISP003
    }

    [After(Test)]
    public async Task DisposeAsync()
    {
        await DisposeAsyncCore();
    }

    protected static ILocatorAssertions Expect(ILocator locator)
    {
        return Assertions.Expect(locator);
    }

    protected static string Chunk(string delta, string? finishReason)
    {
        var finish = finishReason is null ? "null" : $"\"{finishReason}\"";
        return $$"""{"id":"1","object":"chat.completion.chunk","model":"fake-model","choices":[{"index":0,"delta":{{delta}},"finish_reason":{{finish}}}]}""";
    }

    protected virtual async ValueTask DisposeAsyncCore()
    {
        await Page.CloseAsync();

        if (_context is not null)
        {
            await _context.CloseAsync();
        }

        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        _provider.Dispose();
        ProjectFolder.Dispose();
        _home.Dispose();
    }

    /// <summary>Open the app and wait for the Blazor circuit.</summary>
    /// <param name="path">The page to open.</param>
    /// <returns>A task that completes when the circuit is ready.</returns>
    protected async Task LaunchAsync(string path = "/")
    {
        await Page.GotoAsync(path);
        await CircuitReadyAsync();
    }

    /// <summary>Reload the page and wait for the Blazor circuit, so nothing is clicked before the page can answer.</summary>
    /// <returns>A task that completes when the circuit is ready.</returns>
    protected async Task ReloadAsync()
    {
        await Page.ReloadAsync();
        await CircuitReadyAsync();
    }

    /// <summary>Gets the chunks the fake provider streams for a request body. Override to script a chat.</summary>
    /// <param name="body">The request body.</param>
    /// <returns>The server-sent event payloads of the reply.</returns>
    protected virtual string[]? ChunksFor(string body)
    {
        return [Chunk("""{"content":"Hello from the fake model."}""", null)];
    }

    private Task CircuitReadyAsync()
    {
        return Expect(Page.Locator(".app")).ToHaveAttributeAsync("data-circuit", "ready");
    }
}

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
internal abstract class TestBase : IAsyncDisposable
{
    protected const string ProviderName = "Fake Provider";
    private const string ModelId = "fake-model";

    private readonly TempFolder _home = new("bh-e2e-");
#pragma warning disable TUnit0023 // Disposed in DisposeAsyncCore, which the analyzer does not follow from DisposeAsync.
    private readonly FakeOpenAiServer _provider;
    private AppFactory? _factory;
#pragma warning restore TUnit0023
    private IBrowserContext? _context;

    protected TestBase()
    {
        _provider = new FakeOpenAiServer(ChunksFor);
    }

    [ClassDataSource<BrowserFixture>(Shared = SharedType.PerTestSession)]
    public BrowserFixture BrowserFixture { get; init; } = null!;

    protected TempFolder ProjectFolder { get; } = new("bh-e2e-folder-");

    protected IPage Page { get; private set; } = null!;

    protected AppFactory Factory => _factory!;

    [Before(Test)]
    public async Task InitializeAsync(CancellationToken cancellationToken)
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
        await File.WriteAllTextAsync(_home.Combine("providers.json"), JsonSerializer.Serialize(providers, JsonDefaults.Options), cancellationToken);
        await File.WriteAllTextAsync(_home.Combine("config.json"), JsonSerializer.Serialize(config, JsonDefaults.Options), cancellationToken);

#pragma warning disable IDISP003 // Set once per test.
        _factory = new AppFactory(_home.Root);
        _context = await BrowserFixture.Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = _factory.ClientOptions.BaseAddress.AbsoluteUri });
        _context.SetDefaultTimeout((float)TestTimeouts.Default.TotalMilliseconds);
        Page = await _context.NewPageAsync();
#pragma warning restore IDISP003
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await DisposeAsyncCore();
        GC.SuppressFinalize(this);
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

    /// <summary>Close the page context and release the app, provider and folders.</summary>
    /// <returns>A task that completes when everything is released.</returns>
    protected virtual async ValueTask DisposeAsyncCore()
    {
        try
        {
            if (_context is not null)
            {
                await _context.CloseAsync();
            }
        }
        finally
        {
            try
            {
                if (_factory is not null)
                {
                    await _factory.DisposeAsync();
                }
            }
            finally
            {
                _provider.Dispose();
                ProjectFolder.Dispose();
                _home.Dispose();
            }
        }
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

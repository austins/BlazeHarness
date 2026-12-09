using BlazeHarness.Core.Config;
using BlazeHarness.Core.Providers;
using BlazeHarness.Core.Secrets;
using BlazeHarness.Tests.Shared;
using Microsoft.Extensions.Logging.Abstractions;

namespace BlazeHarness.Core.Tests.Integration.Providers;

internal sealed class ProviderServiceTests : IDisposable
{
    private readonly TempFolder _temp = new("bh-providers-");
    private readonly JsonFileStore<AppConfig> _config;
    private readonly JsonFileStore<ProvidersDocument> _providers;
    private readonly FileSecretStore _secrets;
    private readonly ProviderService _sut;

    public ProviderServiceTests()
    {
        _config = new JsonFileStore<AppConfig>(Path.Combine(_temp.Root, "config.json"), NullLogger<JsonFileStore<AppConfig>>.Instance, TimeProvider.System, watch: false);
        _providers = new JsonFileStore<ProvidersDocument>(Path.Combine(_temp.Root, "providers.json"), NullLogger<JsonFileStore<ProvidersDocument>>.Instance, TimeProvider.System, watch: false);
        _secrets = new FileSecretStore(Path.Combine(_temp.Root, "secrets.json"));
        _sut = new ProviderService(_config, _providers, _secrets, new ApiKeyResolver(_secrets, _ => null));
    }

    public void Dispose()
    {
        _config.Dispose();
        _providers.Dispose();
        _secrets.Dispose();
        _temp.Dispose();
    }

    [Test]
    public async Task SaveAsync_NewProvider_StoresConfigAndKey_AndBecomesDefault(CancellationToken cancellationToken)
    {
        // Arrange
        var provider = Provider("ds", "m1");

        // Act
        var issues = await _sut.SaveAsync(provider, "sk-1", cancellationToken);

        // Assert
        await Assert.That(issues).IsEmpty();
        await Assert.That(_sut.Configured.Where(p => p.Id == "ds")).HasSingleItem();
        await Assert.That(_sut.Config.DefaultProviderId).IsEqualTo("ds");
        await Assert.That(await _secrets.GetAsync("provider:ds", cancellationToken)).IsEqualTo("sk-1");
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(_temp.Root, "config.json"), cancellationToken)).DoesNotContain("sk-1");
    }

    [Test]
    public async Task SaveAsync_NewProviderWithoutKey_SavesWithoutStoringKey(CancellationToken cancellationToken)
    {
        // Arrange
        var provider = Provider("local", "m1");

        // Act
        var issues = await _sut.SaveAsync(provider, null, cancellationToken);

        // Assert
        await Assert.That(issues).IsEmpty();
        await Assert.That(_sut.Configured.Where(p => p.Id == "local")).HasSingleItem();
        await Assert.That(await _sut.HasKeyAsync(provider, cancellationToken)).IsFalse();
    }

    [Test]
    public async Task SaveAsync_ExistingProviderWithoutNewKey_KeepsStoredKey(CancellationToken cancellationToken)
    {
        // Arrange
        await _sut.SaveAsync(Provider("ds", "m1"), "sk-1", cancellationToken);

        // Act
        await _sut.SaveAsync(Provider("ds", "m1") with { DisplayName = "Renamed" }, null, cancellationToken);

        // Assert
        var entry = await Assert.That(_sut.Configured).HasSingleItem();
        await Assert.That(entry.DisplayName).IsEqualTo("Renamed");
        await Assert.That(await _secrets.GetAsync("provider:ds", cancellationToken)).IsEqualTo("sk-1");
    }

    [Test]
    public async Task SaveAsync_InvalidProvider_ReturnsIssuesAndSavesNothing(CancellationToken cancellationToken)
    {
        // Act
        var issues = await _sut.SaveAsync(Provider("ds", "m1") with { BaseUrl = new Uri("nope", UriKind.Relative) }, "sk-1", cancellationToken);

        // Assert
        await Assert.That(issues).IsNotEmpty();
        await Assert.That(_sut.Configured).IsEmpty();
        await Assert.That(await _secrets.GetAsync("provider:ds", cancellationToken)).IsNull();
    }

    [Test]
    public async Task SaveAsync_DefaultProviderLosesItsDefaultModel_PicksItsFirstModel(CancellationToken cancellationToken)
    {
        // Arrange
        await _sut.SaveAsync(Provider("ds", "m1"), null, cancellationToken);
        await _sut.SetDefaultAsync("ds", "m1", cancellationToken);

        // Act
        await _sut.SaveAsync(Provider("ds", "m2"), null, cancellationToken);

        // Assert
        await Assert.That(_sut.Config.DefaultModelId).IsEqualTo("m2");
    }

    [Test]
    public async Task SaveAsync_KeyWithSurroundingWhitespace_StoresItTrimmed(CancellationToken cancellationToken)
    {
        // Act
        await _sut.SaveAsync(Provider("ds", "m1"), " sk-1\n", cancellationToken);

        // Assert
        await Assert.That(await _secrets.GetAsync("provider:ds", cancellationToken)).IsEqualTo("sk-1");
    }

    [Test]
    public async Task SaveAsync_RaisesChanged(CancellationToken cancellationToken)
    {
        // Arrange
        var raised = 0;
        _sut.Changed += (_, _) => raised++;

        // Act
        await _sut.SaveAsync(Provider("ds", "m1"), null, cancellationToken);

        // Assert
        await Assert.That(raised).IsEqualTo(1);
    }

    [Test]
    public async Task ClearKeyAsync_DeletesOnlyThatProvidersKey_AndKeepsProvider(CancellationToken cancellationToken)
    {
        // Arrange
        await _sut.SaveAsync(Provider("a", "m1"), "ka", cancellationToken);
        await _sut.SaveAsync(Provider("b", "m2"), "kb", cancellationToken);

        // Act
        await _sut.ClearKeyAsync("a", cancellationToken);

        // Assert
        await Assert.That(await _secrets.GetAsync("provider:a", cancellationToken)).IsNull();
        await Assert.That(await _secrets.GetAsync("provider:b", cancellationToken)).IsEqualTo("kb");
        string[] expected = ["a", "b"];
        await Assert.That(_sut.Configured.Select(p => p.Id)).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    [Test]
    public async Task RemoveAsync_DeletesKey_AndMovesDefaultToRemainingProvider(CancellationToken cancellationToken)
    {
        // Arrange
        await _sut.SaveAsync(Provider("a", "m1"), "ka", cancellationToken);
        await _sut.SaveAsync(Provider("b", "m2"), "kb", cancellationToken);

        // Act
        await _sut.RemoveAsync("a", cancellationToken);

        // Assert
        string[] expected = ["b"];
        await Assert.That(_sut.Configured.Select(p => p.Id)).IsEquivalentTo(expected, CollectionOrdering.Matching);
        await Assert.That(_sut.Config.DefaultProviderId).IsEqualTo("b");
        await Assert.That(_sut.Config.DefaultModelId).IsEqualTo("m2");
        await Assert.That(await _secrets.GetAsync("provider:a", cancellationToken)).IsNull();
        await Assert.That(await _secrets.GetAsync("provider:b", cancellationToken)).IsEqualTo("kb");
    }

    [Test]
    public async Task RemoveAsync_LastProvider_ClearsDefaults(CancellationToken cancellationToken)
    {
        // Arrange
        await _sut.SaveAsync(Provider("a", "m1"), null, cancellationToken);

        // Act
        await _sut.RemoveAsync("a", cancellationToken);

        // Assert
        await Assert.That(_sut.Config.DefaultProviderId).IsNull();
        await Assert.That(_sut.Config.DefaultModelId).IsNull();
    }

    [Test]
    public async Task SetDefaultAsync_UnknownModel_ReturnsFalse(CancellationToken cancellationToken)
    {
        // Arrange
        await _sut.SaveAsync(Provider("a", "m1"), null, cancellationToken);

        // Act
        var saved = await _sut.SetDefaultAsync("a", "nope", cancellationToken);

        // Assert
        await Assert.That(saved).IsFalse();
    }

    [Test]
    public async Task SetDefaultAsync_KnownModel_Saves(CancellationToken cancellationToken)
    {
        // Arrange
        await _sut.SaveAsync(Provider("a", "m1", "m2"), null, cancellationToken);

        // Act
        var saved = await _sut.SetDefaultAsync("a", "m2", cancellationToken);

        // Assert
        await Assert.That(saved).IsTrue();
        await Assert.That(_sut.Config.DefaultModelId).IsEqualTo("m2");
    }

    [Test]
    public async Task HasKeyAsync_ReflectsStoredKey(CancellationToken cancellationToken)
    {
        // Arrange
        var provider = Provider("a", "m1");
        await _sut.SaveAsync(provider, null, cancellationToken);
        var before = await _sut.HasKeyAsync(provider, cancellationToken);

        // Act
        await _sut.SaveAsync(provider, "k", cancellationToken);
        var after = await _sut.HasKeyAsync(provider, cancellationToken);

        // Assert
        await Assert.That(before).IsFalse();
        await Assert.That(after).IsTrue();
    }

    [Test]
    [Arguments("MyProvider", "myprovider")]
    [Arguments("  My Local  LLM! ", "my-local-llm")]
    [Arguments("!!!", "provider")]
    public async Task NewId_Slugifies(string name, string expected)
    {
        // Act
        var id = _sut.NewId(name);

        // Assert
        await Assert.That(id).IsEqualTo(expected);
    }

    [Test]
    public async Task NewId_TakenId_AppendsNumber(CancellationToken cancellationToken)
    {
        // Arrange
        await _sut.SaveAsync(Provider("myprovider", "m1"), null, cancellationToken);

        // Act
        var id = _sut.NewId("MyProvider");

        // Assert
        await Assert.That(id).IsEqualTo("myprovider-2");
    }

    private static ProviderConfig Provider(string id, params string[] models)
    {
        return new ProviderConfig
        {
            Id = id,
            DisplayName = id,
            BaseUrl = new Uri("https://api.example.com/v1"),
            Models = [.. models.Select(m => new ModelConfig { Id = m, ContextWindow = 8000, MaxOutputTokens = 1000 })],
        };
    }
}

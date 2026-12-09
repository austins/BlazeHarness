using BlazeHarness.Core.Providers;
using BlazeHarness.Core.Secrets;

namespace BlazeHarness.Core.Tests.Unit.Secrets;

internal sealed class ApiKeyResolverTests : IDisposable
{
#pragma warning disable S5332 // The URL is sample data; nothing connects to it.
    private static readonly ProviderConfig Provider = new() { Id = "p", DisplayName = "P", BaseUrl = new Uri("http://x/v1") };
#pragma warning restore S5332

    private readonly Mock<ISecretStore> _store = ISecretStore.Mock();

    public void Dispose()
    {
        _store.Object.Dispose();
    }

    [Test]
    public async Task ResolveAsync_NoRef_ReadsSecretStore(CancellationToken cancellationToken)
    {
        // Arrange
        _store.GetAsync("provider:p", Any<CancellationToken>()).Returns("secret");
        var sut = new ApiKeyResolver(_store.Object, _ => null);

        // Act
        var key = await sut.ResolveAsync(Provider, cancellationToken);

        // Assert
        await Assert.That(key).IsEqualTo("secret");
    }

    [Test]
    public async Task ResolveAsync_EnvRef_ReadsEnvironmentAndSkipsStore(CancellationToken cancellationToken)
    {
        // Arrange
        var sut = new ApiKeyResolver(_store.Object, name => name == "MY_KEY" ? "from-env" : null);

        // Act
        var key = await sut.ResolveAsync(Provider with { ApiKeyRef = "${MY_KEY}" }, cancellationToken);

        // Assert
        await Assert.That(key).IsEqualTo("from-env");
        _store.GetAsync(Any<string>(), Any<CancellationToken>()).WasNeverCalled();
    }

    [Test]
    public async Task ResolveAsync_LiteralRef_IsNotTreatedAsKey(CancellationToken cancellationToken)
    {
        // Arrange
        var sut = new ApiKeyResolver(_store.Object, _ => "x");

        // Act
        var key = await sut.ResolveAsync(Provider with { ApiKeyRef = "sk-literal" }, cancellationToken);

        // Assert
        await Assert.That(key).IsNull();
    }
}

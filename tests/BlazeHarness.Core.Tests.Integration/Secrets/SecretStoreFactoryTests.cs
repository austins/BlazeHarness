using BlazeHarness.Core.Providers;
using BlazeHarness.Core.Secrets;
using BlazeHarness.Tests.Shared;

namespace BlazeHarness.Core.Tests.Integration.Secrets;

internal sealed class SecretStoreFactoryTests : IDisposable
{
    private readonly TempFolder _temp = new("bh-factory-");

    [Test]
    public async Task CreateAsync_OnThisMachine_ChoosesTheStoreForTheOs(CancellationToken cancellationToken)
    {
        // Arrange
        var paths = new AppPaths(_temp.Root, _temp.Root);

        // Act
        using var store = await SecretStoreFactory.CreateAsync(paths, cancellationToken);

        // Assert
        if (OperatingSystem.IsWindows())
        {
            await Assert.That(store.Name).IsEqualTo("Windows DPAPI");
        }
        else if (OperatingSystem.IsMacOS())
        {
            await Assert.That(store).IsTypeOf<MacKeychainStore>();
        }
        else
        {
            await Assert.That(store).Satisfies(s => s is LibsecretStore || s is FileSecretStore);
        }

        await Assert.That(store.IsSecure).IsEqualTo(store is not FileSecretStore);
    }

    [Test]
    public async Task KeyFor_ProviderOrId_AreTheSame()
    {
        // Arrange
        var provider = new ProviderConfig { Id = "openai", DisplayName = "OpenAI", BaseUrl = new Uri("http://localhost") };

        // Act
        var fromProvider = SecretStoreFactory.KeyFor(provider);

        // Assert
        await Assert.That(fromProvider).IsEqualTo("provider:openai");
        await Assert.That(fromProvider).IsEqualTo(SecretStoreFactory.KeyFor("openai"));
    }

    public void Dispose()
    {
        _temp.Dispose();
    }
}

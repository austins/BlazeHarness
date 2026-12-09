using BlazeHarness.Core.Secrets;
using BlazeHarness.Tests.Shared;

namespace BlazeHarness.Core.Tests.Integration.Secrets;

internal sealed class MacKeychainStoreIntegrationTests
{
    private const string OptInVariable = "BLAZEHARNESS_TEST_KEYRING";

    /// <summary>
    /// Gets whether real login keychain tests have been explicitly enabled on macOS.
    /// </summary>
    /// <remarks>These tests write to the real login keychain.</remarks>
    public static bool IsEnabled => OperatingSystem.IsMacOS() && Environment.GetEnvironmentVariable(OptInVariable) == "1";

    [Test]

    [SkipUnless($"Needs macOS and {OptInVariable}=1 to run against the real Keychain.", nameof(IsEnabled))]
    public async Task SetGetDelete_RoundTripsThroughTheKeychain(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = new MacKeychainStore("blazeharness-test-" + Guid.NewGuid().ToString("N"));

        try
        {
            // Act
            await sut.SetAsync("k", "p@ss \"word\"", cancellationToken);
            var value = await sut.GetAsync("k", cancellationToken);
            await sut.DeleteAsync("k", cancellationToken);
            var after = await sut.GetAsync("k", cancellationToken);

            // Assert
            await Assert.That(value).IsEqualTo("p@ss \"word\"");
            await Assert.That(after).IsNull();
        }
        finally
        {
            await sut.DeleteAsync("k", cancellationToken);
        }
    }
}

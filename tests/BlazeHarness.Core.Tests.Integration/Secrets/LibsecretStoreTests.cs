using BlazeHarness.Core.Secrets;
using BlazeHarness.Tests.Shared;

namespace BlazeHarness.Core.Tests.Integration.Secrets;

internal sealed class LibsecretStoreTests
{
    private const string OptInVariable = "BLAZEHARNESS_TEST_KEYRING";

    /// <summary>
    /// Gets whether real user keyring tests have been explicitly enabled.
    /// </summary>
    /// <remarks>These tests write to the real user keyring.</remarks>
    public static bool IsEnabled => Environment.GetEnvironmentVariable(OptInVariable) == "1";

    [Test]

    [SkipUnless($"Set {OptInVariable}=1 to run against the real Secret Service.", nameof(IsEnabled))]
    public async Task SetGetDelete_RoundTripsThroughSecretService(CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = new LibsecretStore("blazeharness-test-" + Guid.NewGuid().ToString("N"));

        try
        {
            // Act
            await sut.SetAsync("k", "p@ss \"word\"\nline2", cancellationToken);
            var value = await sut.GetAsync("k", cancellationToken);
            await sut.DeleteAsync("k", cancellationToken);
            var after = await sut.GetAsync("k", cancellationToken);

            // Assert
            await Assert.That(value).IsEqualTo("p@ss \"word\"\nline2");
            await Assert.That(after).IsNull();
        }
        finally
        {
            await sut.DeleteAsync("k", cancellationToken);
        }
    }
}

using BlazeHarness.Core.Secrets;
using BlazeHarness.Core.Tests.Integration.Config;
using BlazeHarness.Tests.Shared;
using System.Runtime.Versioning;

namespace BlazeHarness.Core.Tests.Integration.Secrets;

[SupportedOSPlatform("windows")]
internal sealed class DpapiSecretStoreTests : IDisposable
{
    private readonly TempFolder _temp = new("bh-dpapi-");
    private readonly DpapiSecretStore? _sut;

    public DpapiSecretStoreTests()
    {
        if (OperatingSystem.IsWindows())
        {
            _sut = new DpapiSecretStore(Path.Combine(_temp.Root, "secrets.json"));
        }
    }

    public static bool IsNotWindows => !OperatingSystem.IsWindows();

    public void Dispose()
    {
        _sut?.Dispose();
        _temp.Dispose();
    }

    [Test]

    [SkipWhen("DPAPI exists only on Windows.", nameof(IsNotWindows))]
    public async Task SetAsync_Value_IsEncryptedOnDiskAndRoundTrips(CancellationToken cancellationToken)
    {
        // Arrange
        var path = Path.Combine(_temp.Root, "secrets.json");

        // Act
        await _sut!.SetAsync("k", "hunter2", cancellationToken);
        var value = await _sut.GetAsync("k", cancellationToken);

        // Assert
        await Assert.That(value).IsEqualTo("hunter2");
        await Assert.That(await File.ReadAllTextAsync(path, cancellationToken)).DoesNotContain("hunter2");
        await Assert.That(_sut.IsSecure).IsTrue();
        await new FileInfo(path).ShouldBeOwnerOnly();
    }
}

using BlazeHarness.Core.Secrets;
using BlazeHarness.Tests.Shared;
using System.Runtime.Versioning;

namespace BlazeHarness.Core.Tests.Integration.Secrets;

internal sealed class FileSecretStoreTests : IDisposable
{
    private static readonly string[] SecretsFileOnly = ["secrets.json"];

    private readonly TempFolder _temp = new("bh-secrets-");
    private readonly FileSecretStore _sut;

    public FileSecretStoreTests()
    {
        _sut = new FileSecretStore(Path.Combine(_temp.Root, "secrets.json"));
    }

    public static bool IsWindows => OperatingSystem.IsWindows();

    public void Dispose()
    {
        _sut.Dispose();
        _temp.Dispose();
    }

    [Test]
    public async Task SetAsync_ThenGet_ReturnsValue(CancellationToken cancellationToken)
    {
        // Act
        await _sut.SetAsync("k", "v", cancellationToken);

        // Assert
        await Assert.That(await _sut.GetAsync("k", cancellationToken)).IsEqualTo("v");
        await Assert.That(_sut.IsSecure).IsFalse();
    }

    [Test]
    public async Task DeleteAsync_RemovesValue(CancellationToken cancellationToken)
    {
        // Arrange
        await _sut.SetAsync("k", "v", cancellationToken);

        // Act
        await _sut.DeleteAsync("k", cancellationToken);

        // Assert
        await Assert.That(await _sut.GetAsync("k", cancellationToken)).IsNull();
    }

    [Test]
    public async Task GetAsync_CorruptFile_MovesItAsideAndTreatsItAsEmpty(CancellationToken cancellationToken)
    {
        // Arrange
        var path = Path.Combine(_temp.Root, "secrets.json");
        Directory.CreateDirectory(_temp.Root);
        await File.WriteAllTextAsync(path, "{ not json", cancellationToken);

        // Act
        var value = await _sut.GetAsync("k", cancellationToken);
        await _sut.SetAsync("k", "v", cancellationToken);

        // Assert
        await Assert.That(value).IsNull();
        await Assert.That(File.Exists(path + ".corrupt")).IsTrue();
        await Assert.That(await _sut.GetAsync("k", cancellationToken)).IsEqualTo("v");
    }

    [Test]
    public async Task SetAsync_Twice_LeavesNoTempFiles(CancellationToken cancellationToken)
    {
        // Act
        await _sut.SetAsync("a", "1", cancellationToken);
        await _sut.SetAsync("b", "2", cancellationToken);

        // Assert
        await Assert.That(Directory.GetFiles(_temp.Root).Select(f => Path.GetFileName(f))).IsEquivalentTo(SecretsFileOnly, CollectionOrdering.Matching);
    }

    [Test]

    [SkipWhen("Unix file modes only.", nameof(IsWindows))]
    [UnsupportedOSPlatform("windows")]
    public async Task SetAsync_OnUnix_FileIsOwnerOnly(CancellationToken cancellationToken)
    {
        // Act
        await _sut.SetAsync("k", "v", cancellationToken);

        // Assert
        await Assert.That(File.GetUnixFileMode(Path.Combine(_temp.Root, "secrets.json"))).IsEqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }

    [Test]
    public async Task GetAsync_UnprotectThrowsFormatOrCryptoFailure_ReturnsNull(CancellationToken cancellationToken)
    {
        // Arrange
        var path = Path.Combine(_temp.Root, "protected.json");
        await File.WriteAllTextAsync(path, """{"k":"not-base64!!!"}""", cancellationToken);
        using var sut = new ThrowingUnprotectStore(path);

        // Act
        var value = await sut.GetAsync("k", cancellationToken);

        // Assert
        await Assert.That(value).IsNull();
    }

    private sealed class ThrowingUnprotectStore(string path)
        : FileBackedSecretStore(path, v => v, _ => throw new FormatException("bad"))
    {
        public override string Name => "test";

        public override bool IsSecure => true;
    }
}

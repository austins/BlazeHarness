using BlazeHarness.Core.Secrets;
using BlazeHarness.Tests.Shared;

namespace BlazeHarness.Core.Tests.Unit.Secrets;

internal sealed class MacKeychainStoreTests
{
    [Test]
    [Arguments("a\nadd-generic-password -s x")]
    [Arguments("a\rb")]
    public async Task SetAsync_ValueWithLineBreak_ThrowsBeforeRunningAnything(string value, CancellationToken cancellationToken)
    {
        // Arrange
        using var sut = new MacKeychainStore();

        // Act
        var act = async () => await sut.SetAsync("k", value, cancellationToken);

        // Assert
        await Assert.That(act).Throws<ArgumentException>();
    }
}

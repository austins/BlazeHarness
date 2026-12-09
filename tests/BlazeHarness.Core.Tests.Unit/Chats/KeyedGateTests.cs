using BlazeHarness.Core.Chats;
using BlazeHarness.Tests.Shared;

namespace BlazeHarness.Core.Tests.Unit.Chats;

internal sealed class KeyedGateTests
{
    private readonly KeyedGate _sut = new();

    [Test]
    public async Task EnterAsync_DifferentKeys_DoNotWaitForEachOther(CancellationToken cancellationToken)
    {
        // Arrange
        using (await _sut.EnterAsync("a", cancellationToken))
        {
            // Act
            var other = _sut.EnterAsync("b", cancellationToken);

            // Assert
            await Assert.That(other.IsCompletedSuccessfully).IsTrue();
            using var lease = await other;
        }
    }

    [Test]
    public async Task EnterAsync_SameKey_WaitsUntilTheLeaseIsDisposed(CancellationToken cancellationToken)
    {
        // Arrange
        Task<KeyedGate.Lease> waiting;
        using (await _sut.EnterAsync("a", cancellationToken))
        {
            // Act
            waiting = _sut.EnterAsync("a", cancellationToken);

            // Assert
            await Assert.That(waiting.IsCompleted).IsFalse();
        }

        using var lease = await waiting.WaitAsync(TestTimeouts.Default, cancellationToken);
    }

    [Test]
    public async Task EnterAsync_CancelledWait_LeavesTheKeyUsable(CancellationToken cancellationToken)
    {
        // Arrange
        using (await _sut.EnterAsync("a", cancellationToken))
        {
            // Act
            var act = async () =>
            {
                using var lease = await _sut.EnterAsync("a", new CancellationToken(canceled: true));
            };

            // Assert
            await Assert.That(act).Throws<OperationCanceledException>();
        }

        var again = _sut.EnterAsync("a", cancellationToken);
        await Assert.That(again.IsCompletedSuccessfully).IsTrue();
        using var lease = await again;
    }
}

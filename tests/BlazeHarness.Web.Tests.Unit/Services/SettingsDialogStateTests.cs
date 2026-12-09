using BlazeHarness.Web.Services;

namespace BlazeHarness.Web.Tests.Unit.Services;

internal sealed class SettingsDialogStateTests
{
    private readonly SettingsDialogState _sut = new();
    private int _changes;

    public SettingsDialogStateTests()
    {
        _sut.Changed += () =>
        {
            _changes++;
            return Task.CompletedTask;
        };
    }

    [Test]
    public async Task OpenAsync_NoSection_ShowsGeneral()
    {
        // Act
        await _sut.OpenAsync();

        // Assert
        await Assert.That(_sut.Section).IsEqualTo(SettingsSection.General);
        await Assert.That(_changes).IsEqualTo(1);
    }

    [Test]
    public async Task OpenAsync_OtherSection_SwitchesSection()
    {
        // Arrange
        await _sut.OpenAsync();

        // Act
        await _sut.OpenAsync(SettingsSection.Mcp);

        // Assert
        await Assert.That(_sut.Section).IsEqualTo(SettingsSection.Mcp);
    }

    [Test]
    public async Task CloseAsync_WhileClosed_RaisesNothing()
    {
        // Act
        await _sut.CloseAsync();

        // Assert
        await Assert.That(_changes).IsEqualTo(0);
    }

    [Test]
    public async Task CloseAsync_WhileOpen_ClearsSection()
    {
        // Arrange
        await _sut.OpenAsync();

        // Act
        await _sut.CloseAsync();

        // Assert
        await Assert.That(_sut.Section).IsNull();
        await Assert.That(_changes).IsEqualTo(2);
    }

    [Test]
    public async Task OpenAsync_SlowHandler_CompletesAfterEveryHandler()
    {
        // Arrange
        var gate = new TaskCompletionSource();
        var secondRan = false;
#pragma warning disable VSTHRD003 // The test holds the handler open with its own gate.
        _sut.Changed += async () => await gate.Task;
#pragma warning restore VSTHRD003
        _sut.Changed += () =>
        {
            secondRan = true;
            return Task.CompletedTask;
        };

        // Act
        var open = _sut.OpenAsync();

        // Assert
        await Assert.That(secondRan).IsTrue();
        await Assert.That(open.IsCompleted).IsFalse();
        gate.SetResult();
        await open;
    }

    [Test]
    public async Task OpenAsync_HandlerThrows_FaultsTheReturnedTask()
    {
        // Arrange
        _sut.Changed += () => Task.FromException(new InvalidOperationException());

        // Act
        var open = () => _sut.OpenAsync();

        // Assert
        await Assert.That(open).Throws<InvalidOperationException>();
    }
}

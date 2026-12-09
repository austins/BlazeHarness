using BlazeHarness.Core.Agent;

namespace BlazeHarness.Core.Tests.Unit.Agent;

internal sealed class RepeatedFailuresTests
{
    private readonly RepeatedFailures _sut = new();

    [Test]
    public async Task Refuses_CallFailedTheMaximumTimes_ReturnsTrue()
    {
        // Arrange
        for (var i = 0; i < RepeatedFailures.MaxFailures; i++)
        {
            _sut.Record("read", """{"a":1,"b":[{"y":2,"x":1}]}""", failed: true, readOnly: true);
        }

        // Act
        var refused = _sut.Refuses("read", """{"b":[{"x":1,"y":2}],"a":1}""");

        // Assert
        await Assert.That(refused).IsTrue();
    }

    [Test]
    public async Task Refuses_OneFewerFailure_ReturnsFalse()
    {
        // Arrange
        for (var i = 1; i < RepeatedFailures.MaxFailures; i++)
        {
            _sut.Record("read", "{}", failed: true, readOnly: true);
        }

        // Act
        var refused = _sut.Refuses("read", "{}");

        // Assert
        await Assert.That(refused).IsFalse();
    }

    [Test]
    public async Task Refuses_OtherArguments_ReturnsFalse()
    {
        // Arrange
        for (var i = 0; i < RepeatedFailures.MaxFailures; i++)
        {
            _sut.Record("read", """{"a":1}""", failed: true, readOnly: true);
        }

        // Act
        var refused = _sut.Refuses("read", """{"a":2}""");

        // Assert
        await Assert.That(refused).IsFalse();
    }

    [Test]
    public async Task Refuses_AfterAWriteSucceeded_ReturnsFalse()
    {
        // Arrange
        for (var i = 0; i < RepeatedFailures.MaxFailures; i++)
        {
            _sut.Record("read", "{}", failed: true, readOnly: true);
        }

        _sut.Record("write", "{}", failed: false, readOnly: false);

        // Act
        var refused = _sut.Refuses("read", "{}");

        // Assert
        await Assert.That(refused).IsFalse();
    }

    [Test]
    public async Task Refuses_AfterAnotherReadSucceeded_ReturnsTrue()
    {
        // Arrange
        for (var i = 0; i < RepeatedFailures.MaxFailures; i++)
        {
            _sut.Record("read", "{}", failed: true, readOnly: true);
        }

        _sut.Record("list", "{}", failed: false, readOnly: true);

        // Act
        var refused = _sut.Refuses("read", "{}");

        // Assert
        await Assert.That(refused).IsTrue();
    }
}

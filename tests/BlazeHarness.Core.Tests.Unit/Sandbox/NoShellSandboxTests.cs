using BlazeHarness.Core.Sandbox;
using BlazeHarness.Core.Tools.Shell;

namespace BlazeHarness.Core.Tests.Unit.Sandbox;

internal sealed class NoShellSandboxTests
{
    private readonly NoShellSandbox _sut = new("No sandbox here.");

    [Test]
    public async Task Status_Always_IsUnavailableWithTheReason()
    {
        // Assert
        await Assert.That(_sut.Status.IsAvailable).IsFalse();
        await Assert.That(_sut.Status.Detail).IsEqualTo("No sandbox here.");
    }

    [Test]
    [Arguments(ShellMode.Writable)]
    [Arguments(ShellMode.ReadOnly)]
    public async Task StartAsync_ConfinedWithoutASandbox_Throws(ShellMode mode, CancellationToken cancellationToken)
    {
        // Arrange
        var launch = new ShellLaunch(new ShellInfo("sh", "/bin/sh", IsPowerShell: false), "true", "/work", mode, "/scratch", TimeSpan.FromSeconds(5));

        // Act
        Func<Task<IShellProcess?>> act = async () => await _sut.StartAsync(launch, cancellationToken);

        // Assert
        await Assert.That(act).Throws<InvalidOperationException>().WithMessage("No sandbox here.", StringComparison.Ordinal);
    }

    [Test]
    public async Task Constructor_BlankReason_Throws()
    {
        // Act
        var act = () => new NoShellSandbox(" ");

        // Assert
        await Assert.That(act).Throws<ArgumentException>();
    }
}

using BlazeHarness.Core.Tools.Shell;
using BlazeHarness.Tests.Shared;

namespace BlazeHarness.Core.Tests.Integration.Tools.Shell;

internal sealed class ShellInfoTests : IDisposable
{
    private readonly TempFolder _temp = new("bh-shell-");

    public ShellInfoTests()
    {
        Directory.CreateDirectory(_temp.Root);
    }

    public static bool IsWindows => OperatingSystem.IsWindows();

    public void Dispose()
    {
        _temp.Dispose();
    }

    [Test]
    public async Task Detect_WindowsWithPwshAndPowerShell_PrefersPwsh()
    {
        // Arrange
        var pwsh = Touch("pwsh.exe");
        Touch("powershell.exe");

        // Act
        var shell = ShellInfo.Detect(isWindows: true, shellVariable: null, _temp.Root);

        // Assert
        await Assert.That(shell).IsEqualTo(new ShellInfo("pwsh", pwsh, IsPowerShell: true));
    }

    [Test]
    public async Task Detect_WindowsWithOnlyPowerShell_FallsBackToIt()
    {
        // Arrange
        var legacy = Touch("powershell.exe");

        // Act
        var shell = ShellInfo.Detect(isWindows: true, shellVariable: null, _temp.Root);

        // Assert
        await Assert.That(shell).IsEqualTo(new ShellInfo("powershell", legacy, IsPowerShell: true));
    }

    [Test]
    public async Task Detect_WindowsWithOnlyAStorePwsh_FallsBackToPowerShell(CancellationToken cancellationToken)
    {
        // Arrange
        var store = Path.Combine(_temp.Root, "WindowsApps");
        Directory.CreateDirectory(store);
        await File.WriteAllTextAsync(Path.Combine(store, "pwsh.exe"), string.Empty, cancellationToken);
        var legacy = Touch("powershell.exe");

        // Act
        var shell = ShellInfo.Detect(isWindows: true, shellVariable: null, store + Path.PathSeparator + _temp.Root);

        // Assert
        await Assert.That(shell).IsEqualTo(new ShellInfo("powershell", legacy, IsPowerShell: true));
    }

    [Test]
    public async Task Detect_WindowsWithAStorePwshFirstOnPath_UsesTheInstalledPwsh(CancellationToken cancellationToken)
    {
        // Arrange
        var store = Path.Combine(_temp.Root, "windowsapps");
        Directory.CreateDirectory(store);
        await File.WriteAllTextAsync(Path.Combine(store, "pwsh.exe"), string.Empty, cancellationToken);
        var pwsh = Touch("pwsh.exe");

        // Act
        var shell = ShellInfo.Detect(isWindows: true, shellVariable: null, store + Path.PathSeparator + _temp.Root);

        // Assert
        await Assert.That(shell).IsEqualTo(new ShellInfo("pwsh", pwsh, IsPowerShell: true));
    }

    [Test]
    public async Task Detect_WindowsWithNoPowerShell_ReturnsNull()
    {
        // Act
        var shell = ShellInfo.Detect(isWindows: true, shellVariable: null, _temp.Root);

        // Assert
        await Assert.That(shell).IsNull();
    }

    [Test]
    public async Task Detect_PosixWithAKnownShellVariable_UsesIt()
    {
        // Arrange
        var zsh = Touch("zsh");

        // Act
        var shell = ShellInfo.Detect(isWindows: false, zsh, pathVariable: null);

        // Assert
        await Assert.That(shell).IsEqualTo(new ShellInfo("zsh", zsh, IsPowerShell: false));
    }

    [Test]

    [SkipWhen("Needs a POSIX fallback shell.", nameof(IsWindows))]
    public async Task Detect_PosixWithAnUnsupportedShellVariable_FallsBackToABourneShell()
    {
        // Arrange
        var fish = Touch("fish");

        // Act
        var shell = ShellInfo.Detect(isWindows: false, fish, pathVariable: null);

        // Assert
        await Assert.That(shell!.Name).IsIn("bash", "sh");
        await Assert.That(shell.IsPowerShell).IsFalse();
    }

    [Test]
    public async Task ArgumentsFor_PosixShell_RunsOneCommandString()
    {
        // Act
        var arguments = new ShellInfo("bash", "/bin/bash", IsPowerShell: false).ArgumentsFor("ls -la");

        // Assert
        await Assert.That(arguments).IsEquivalentTo(["-c", "ls -la"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task ArgumentsFor_PowerShell_SkipsTheProfileAndPrompts()
    {
        // Act
        var arguments = new ShellInfo("pwsh", "pwsh", IsPowerShell: true).ArgumentsFor("Get-ChildItem");

        // Assert
        await Assert.That(arguments).IsEquivalentTo(["-NoLogo", "-NoProfile", "-NonInteractive", "-Command", "Get-ChildItem"], CollectionOrdering.Matching);
    }

    private string Touch(string name)
    {
        var path = Path.Combine(_temp.Root, name);
        File.WriteAllText(path, string.Empty);
        return path;
    }
}

using BlazeHarness.Core.Sandbox;
using BlazeHarness.Core.Tools.Files;
using BlazeHarness.Core.Tools.Shell;
using BlazeHarness.Tests.Shared;
using System.Diagnostics;

namespace BlazeHarness.Core.Tests.Integration.Sandbox;

internal sealed class DirectShellProcessTests : IDisposable
{
    private static readonly ShellInfo Sh = new("sh", "/bin/sh", IsPowerShell: false);

    private readonly TempFolder _temp = new("bh-direct-");
    private readonly NoShellSandbox _sandbox = new("none");

    public DirectShellProcessTests()
    {
        Directory.CreateDirectory(_temp.Root);
    }

    public static bool IsWindows => OperatingSystem.IsWindows();

    public static bool CannotRunWindowsShell => !IsWindows || ShellInfo.DetectCurrent() is null;

    public static bool CannotRunTimeout => IsWindows || ShellInfo.FindOnPath("timeout", Environment.GetEnvironmentVariable("PATH")) is null;

    public void Dispose()
    {
        _temp.Dispose();
    }

    [Test]

    [SkipWhen("Needs /bin/sh.", nameof(IsWindows))]
    public async Task StartAsync_Unconfined_RunsInTheWorkingFolderAndCapturesBothStreams(CancellationToken cancellationToken)
    {
        // Arrange
        using var process = await _sandbox.StartAsync(Launch("pwd; echo oops >&2; exit 3"), cancellationToken);

        // Act
        using var stdoutReader = new StreamReader(process.Output);
        using var stderrReader = new StreamReader(process.Error);
        var stdout = await stdoutReader.ReadToEndAsync(cancellationToken).Bounded();
        var stderr = await stderrReader.ReadToEndAsync(cancellationToken).Bounded();
        var exit = await process.WaitAsync(cancellationToken).Bounded();

        // Assert
        await Assert.That(Path.GetFullPath(stdout.Trim())).IsEqualTo(RootedPath.CanonicalRoot(_temp.Root));
        await Assert.That(stderr.Trim()).IsEqualTo("oops");
        await Assert.That(exit).IsEqualTo(3);
    }

    [Test]

    [SkipWhen("Needs /bin/sh.", nameof(IsWindows))]
    public async Task WaitAsync_ExitedParent_StopsItsBackgroundChild(CancellationToken cancellationToken)
    {
        // Arrange
        using var process = await _sandbox.StartAsync(Launch("nohup sleep 300 & echo $!; echo done"), cancellationToken);
        using var stdoutReader = new StreamReader(process.Output);
        var pid = int.Parse((await stdoutReader.ReadLineAsync(cancellationToken).AsTask().Bounded())!, System.Globalization.CultureInfo.InvariantCulture);

        // Act
        var exit = await process.WaitAsync(cancellationToken).Bounded();
        var remaining = await stdoutReader.ReadToEndAsync(cancellationToken).Bounded();

        // Assert
        await Assert.That(exit).IsEqualTo(0);
        await Assert.That(remaining).IsEqualTo("done\n");
        await AssertChildExitedAsync(pid, cancellationToken);
    }

    [Test]

    [SkipWhen("Needs Windows with PowerShell.", nameof(CannotRunWindowsShell))]
    public async Task WaitAsync_ExitedWindowsParent_StopsItsBackgroundChild(CancellationToken cancellationToken)
    {
        // Arrange
        const string Command = "$child = Start-Process -FilePath (Get-Process -Id $PID).Path -ArgumentList '-NoLogo', '-NoProfile', '-NonInteractive', '-Command', '[Threading.ManualResetEvent]::new($false).WaitOne()' -NoNewWindow -PassThru; $child.Id; exit 0";
        using var process = await _sandbox.StartAsync(Launch(Command) with { Shell = ShellInfo.DetectCurrent()! }, cancellationToken);
        using var reader = new StreamReader(process.Output);
        var pid = int.Parse((await reader.ReadLineAsync(cancellationToken).AsTask().Bounded())!, System.Globalization.CultureInfo.InvariantCulture);

        // Act
        var exit = await process.WaitAsync(cancellationToken).Bounded();
        var remaining = await reader.ReadToEndAsync(cancellationToken).Bounded();

        // Assert
        await Assert.That(exit).IsEqualTo(0);
        await Assert.That(remaining).IsEmpty();
        await AssertChildExitedAsync(pid, cancellationToken);
    }

    [Test]

    [SkipWhen("Needs Windows with PowerShell.", nameof(CannotRunWindowsShell))]
    [Arguments("Get-Item nope", 1)]
    [Arguments("cmd.exe /c exit 5", 1)]
    [Arguments("exit 5", 5)]
    public async Task WaitAsync_FailingWindowsCommand_PreservesExitCode(string command, int expected, CancellationToken cancellationToken)
    {
        // Arrange
        using var process = await _sandbox.StartAsync(Launch(command) with { Shell = ShellInfo.DetectCurrent()! }, cancellationToken);
        using var stdoutReader = new StreamReader(process.Output);
        using var stderrReader = new StreamReader(process.Error);
        var stdout = stdoutReader.ReadToEndAsync(cancellationToken);
        var stderr = stderrReader.ReadToEndAsync(cancellationToken);

        // Act
        var exit = await process.WaitAsync(cancellationToken).Bounded();
        await Task.WhenAll(stdout, stderr).Bounded();

        // Assert
        await Assert.That(exit).IsEqualTo(expected);
    }

    [Test]

    [SkipWhen("Needs /bin/sh.", nameof(IsWindows))]
    public async Task Dispose_RunningParent_StopsTheWholeGroup(CancellationToken cancellationToken)
    {
        // Arrange
        using var process = await _sandbox.StartAsync(Launch("sleep 300 & echo $!; wait"), cancellationToken);
        using var stdoutReader = new StreamReader(process.Output);
        var pid = int.Parse((await stdoutReader.ReadLineAsync(cancellationToken).AsTask().Bounded())!, System.Globalization.CultureInfo.InvariantCulture);

        // Act
        var waiting = process.WaitAsync(cancellationToken);
#pragma warning disable IDISP017 // Explicit disposal while the exit wait is pending is the behavior under test.
        process.Dispose();
#pragma warning restore IDISP017
        var exit = await waiting.Bounded();

        // Assert
        await Assert.That(exit).IsNotEqualTo(0);
        await AssertChildExitedAsync(pid, cancellationToken);
    }

    [Test]

    [SkipWhen("Needs /bin/sh.", nameof(IsWindows))]
    public async Task StartAsync_StdinIsClosed_SoACommandThatReadsInputEnds(CancellationToken cancellationToken)
    {
        // Arrange
        using var process = await _sandbox.StartAsync(Launch("cat; echo done"), cancellationToken);

        // Act
        using var stdoutReader = new StreamReader(process.Output);
        var stdout = await stdoutReader.ReadToEndAsync(cancellationToken).Bounded();
        var exit = await process.WaitAsync(cancellationToken).Bounded();

        // Assert
        await Assert.That(stdout.Trim()).IsEqualTo("done");
        await Assert.That(exit).IsEqualTo(0);
    }

    [Test]

    [SkipWhen("Needs /bin/sh.", nameof(IsWindows))]
    public async Task Kill_RunningProcess_EndsItAndKillingAgainIsHarmless(CancellationToken cancellationToken)
    {
        // Arrange
        using var process = await _sandbox.StartAsync(Launch("exec sleep 300"), cancellationToken);

        // Act
        process.Kill();
        var exit = await process.WaitAsync(cancellationToken).Bounded();
        var again = process.Kill;

        // Assert
        await Assert.That(exit).IsNotEqualTo(0);
        await Assert.That(again).ThrowsNothing();
    }

    [Test]

    [SkipWhen("Needs a POSIX shell and timeout on PATH.", nameof(CannotRunTimeout))]
    [Arguments("echo start; timeout 300 sleep 300")]
    [Arguments("timeout 300 sh -c 'echo start; exec sleep 300'; :")]
    public async Task Kill_ChildInAnotherProcessGroup_ClosesItsOutput(string command, CancellationToken cancellationToken)
    {
        // Arrange
        using var process = await _sandbox.StartAsync(Launch(command), cancellationToken);
        using var reader = new StreamReader(process.Output);
        var started = await reader.ReadLineAsync(cancellationToken).AsTask().Bounded();

        // Act
        process.Kill();
        var exit = await process.WaitAsync(cancellationToken).Bounded();
        var remaining = await reader.ReadToEndAsync(cancellationToken).Bounded();

        // Assert
        await Assert.That(started).IsEqualTo("start");
        await Assert.That(exit).IsNotEqualTo(0);
        await Assert.That(remaining).IsEmpty();
    }

    [Test]
    public async Task StartAsync_MissingExecutable_ThrowsIOExceptionNamingTheShell(CancellationToken cancellationToken)
    {
        // Arrange
        var launch = Launch("true") with { Shell = new ShellInfo("ghost", Path.Combine(_temp.Root, "no-such-shell"), IsPowerShell: false) };

        // Act
        Func<Task<IShellProcess?>> act = async () => await _sandbox.StartAsync(launch, cancellationToken);

        // Assert
        var exception = await Assert.That(act).Throws<IOException>().WithMessageMatching(StringMatcher.AsWildcard("Could not start ghost: *"));
        await Assert.That(exception!.Message).Contains(exception.InnerException!.Message);
    }

    private static async Task AssertChildExitedAsync(int pid, CancellationToken cancellationToken)
    {
        Process child;
        try
        {
            child = Process.GetProcessById(pid);
        }
        catch (ArgumentException)
        {
            // The child has already been reaped.
            return;
        }

        using (child)
        {
            await child.WaitForExitAsync(cancellationToken).Bounded();
            await Assert.That(child.HasExited).IsTrue();
        }
    }

    private ShellLaunch Launch(string command)
    {
        return new ShellLaunch(Sh, command, _temp.Root, ShellMode.Unconfined, _temp.Root, TestTimeouts.Default);
    }
}

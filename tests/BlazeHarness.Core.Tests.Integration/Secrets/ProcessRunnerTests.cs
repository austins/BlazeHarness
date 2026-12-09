using BlazeHarness.Core.Secrets;
using BlazeHarness.Tests.Shared;
using System.Diagnostics;

namespace BlazeHarness.Core.Tests.Integration.Secrets;

internal sealed class ProcessRunnerTests : IDisposable
{
    private readonly TempFolder _temp = new("bh-proc-");
    private CancellationTokenSource _cts = new();

    public ProcessRunnerTests()
    {
        Directory.CreateDirectory(_temp.Root);
    }

    public static bool IsWindows => OperatingSystem.IsWindows();

    [Before(Test)]
    public void LinkCancellation(CancellationToken cancellationToken)
    {
        _cts.Dispose();
        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
    }

    public void Dispose()
    {
        _cts.Dispose();
        _temp.Dispose();
    }

    [Test]
    [SkipWhen("Needs a POSIX shell.", nameof(IsWindows))]
    public async Task RunAsync_Completes_ReturnsExitCodeAndBothStreams(CancellationToken cancellationToken)
    {
        // Act
        var result = await ProcessRunner.RunAsync("sh", ["-c", "echo out; echo err >&2; exit 4"], null, cancellationToken).Bounded();

        // Assert
        await Assert.That(result.ExitCode).IsEqualTo(4);
        await Assert.That(result.StdOut.Trim()).IsEqualTo("out");
        await Assert.That(result.StdErr.Trim()).IsEqualTo("err");
    }

    [Test]
    [SkipWhen("Needs a POSIX shell.", nameof(IsWindows))]
    public async Task RunAsync_WithStdin_PassesItToTheProcess(CancellationToken cancellationToken)
    {
        // Act
        var result = await ProcessRunner.RunAsync("sh", ["-c", "cat"], "p@ss \"word\"\nline2", cancellationToken).Bounded();

        // Assert
        await Assert.That(result.StdOut).IsEqualTo("p@ss \"word\"\nline2");
    }

    [Test]
    [SkipWhen("Needs a POSIX shell.", nameof(IsWindows))]
    public async Task RunAsync_ArgumentsWithSpacesAndQuotes_ArePassedVerbatim(CancellationToken cancellationToken)
    {
        // Act
        var result = await ProcessRunner.RunAsync("sh", ["-c", "printf '%s' \"$1\"", "sh", "a b \"c\" $HOME"], null, cancellationToken).Bounded();

        // Assert
        await Assert.That(result.StdOut).IsEqualTo("a b \"c\" $HOME");
    }

    [Test]
    [SkipWhen("Needs a POSIX shell.", nameof(IsWindows))]
    public async Task RunAsync_Cancelled_KillsTheProcess(CancellationToken cancellationToken)
    {
        // Arrange
        var pidFile = Path.Combine(_temp.Root, "pid");
        var run = Task.Run(async () => await ProcessRunner.RunAsync("sh", ["-c", "echo $$ > \"$1.tmp\" && mv \"$1.tmp\" \"$1\" && exec sleep 300", "sh", pidFile], null, _cts.Token), cancellationToken);
        using var pidWait = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        pidWait.CancelAfter(TestTimeouts.Default);
        while (!File.Exists(pidFile))
        {
            await Task.Delay(10, pidWait.Token);
        }

        var pid = int.Parse((await File.ReadAllTextAsync(pidFile, cancellationToken)).Trim(), System.Globalization.CultureInfo.InvariantCulture);
        using var shell = Process.GetProcessById(pid);

        // Act
        await _cts.CancelAsync();
        #pragma warning disable VSTHRD003 // The task was started by this test.
        var act = async () => await run.Bounded();
#pragma warning restore VSTHRD003

        // Assert
        await Assert.That(act).Throws<OperationCanceledException>();
        await shell.WaitForExitAsync(cancellationToken).WaitAsync(TestTimeouts.Default, cancellationToken);
        await Assert.That(shell.HasExited).IsTrue();
    }
}

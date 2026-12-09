using BlazeHarness.Core.Sandbox;
using BlazeHarness.Core.Sandbox.Ports;
using BlazeHarness.Core.Tools;
using BlazeHarness.Core.Tools.Shell;
using BlazeHarness.Tests.Shared;
using Microsoft.Extensions.Time.Testing;
using System.Globalization;

namespace BlazeHarness.Core.Tests.Integration.Tools.Shell;

internal sealed class BackgroundShellTests : IDisposable
{
    private static readonly TimeSpan Step = TimeSpan.FromSeconds(1);

    private readonly TempRoot _root = new();
    private readonly FakeTimeProvider _time = new();
    private readonly BackgroundShells _background;
    private readonly ShellTool _shell;
    private readonly ShellJobsTool _jobs;

    public BackgroundShellTests()
    {
        _background = new BackgroundShells(_time);
        _shell = new ShellTool(Sh, new NoShellSandbox("none"), _root.Root, _background, _time);
        _jobs = new ShellJobsTool(_background, _time);
    }

    public static bool IsWindows => OperatingSystem.IsWindows();

    private static ShellInfo Sh { get; } = new("sh", "/bin/sh", IsPowerShell: false);

    private ToolContext Context => _root.Context.WithShell(ShellMode.Unconfined);

    public void Dispose()
    {
        _background.Dispose();
        _root.Dispose();
    }

    [Test]
    [SkipWhen("These tests use POSIX shell syntax.", nameof(IsWindows))]
    public async Task ExecuteAsync_BackgroundCommandThatEndsRightAway_ReturnsItsOutputAndExitCode(CancellationToken cancellationToken)
    {
        // Act
        var result = await RunShellAsync(new { command = "echo hello; exit 3", background = true }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).StartsWith("hello").And.Contains("bg1 ended right after it started: exited with code 3");
        var listed = await Assert.That(_background.GetJobs()).HasSingleItem();
        await Assert.That(listed.Status).IsEqualTo(BackgroundShellStatus.Exited);
    }

    [Test]
    [SkipWhen("These tests use POSIX shell syntax.", nameof(IsWindows))]
    public async Task ExecuteAsync_BackgroundCommandThatKeepsRunning_ReturnsTheIdAndTheTimeLimit(CancellationToken cancellationToken)
    {
        // Act
        var result = await StartSleepAsync(cancellationToken, timeoutSeconds: 120);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(result.Output).StartsWith("up").And.Contains("Started in the background as bg1").And.Contains("120 seconds").And.DoesNotContain("own network");
        var listed = await Assert.That(_background.GetJobs()).HasSingleItem();
        await Assert.That(listed.Status).IsEqualTo(BackgroundShellStatus.Running);
    }

    [Test]
    public async Task ExecuteAsync_BackgroundCommandInTheSandboxWithoutForwarding_WarnsThatItsPortsAreNotReachable(CancellationToken cancellationToken)
    {
        // Act
        var result = await StartInFakeSandboxAsync(cancellationToken);

        // Assert
        await Assert.That(result.Output).Contains("own network").And.Contains("Unrestricted");
    }

    [Test]
    public async Task ExecuteAsync_BackgroundCommandInTheSandboxWithForwarding_SaysItsPortsAreForwarded(CancellationToken cancellationToken)
    {
        // Arrange
        _background.Ports = new SandboxPorts(new ForwardingTools("nsenter", "socat"), _time, Mock.Logger<SandboxPorts>());

        // Act
        var result = await StartInFakeSandboxAsync(cancellationToken);

        // Assert
        await Assert.That(result.Output).Contains("forwarded to localhost").And.DoesNotContain("own network");
    }

    [Test]
    [SkipWhen("These tests use POSIX shell syntax.", nameof(IsWindows))]
    public async Task ExecuteAsync_BackgroundCommandPastItsTimeLimit_IsStoppedAndReportedAsTimedOut(CancellationToken cancellationToken)
    {
        // Arrange
        await StartSleepAsync(cancellationToken, timeoutSeconds: 10);
        var job = _background.Find("bg1")!;

        // Act
        await _time.AdvanceUntilAsync(EndAsync(job), Step, cancellationToken);

        // Assert
        var listed = await Assert.That(_background.GetJobs()).HasSingleItem();
        await Assert.That(listed.Status).IsEqualTo(BackgroundShellStatus.TimedOut);
        await Assert.That(job.Describe()).Contains("10-second time limit");
    }

    [Test]
    [SkipWhen("These tests use POSIX shell syntax.", nameof(IsWindows))]
    public async Task ExecuteAsync_BackgroundWithTimeoutOutOfRange_Throws(CancellationToken cancellationToken)
    {
        // Act
        var act = async () => { await RunShellAsync(new { command = "true", background = true, timeout_seconds = 100000 }, cancellationToken); };

        // Assert
        await Assert.That(act).Throws<ToolArgumentException>();
    }

    [Test]
    [SkipWhen("These tests use POSIX shell syntax.", nameof(IsWindows))]
    public async Task ExecuteAsync_BackgroundWhenTheLimitIsReached_RefusesToStartAnother(CancellationToken cancellationToken)
    {
        // Arrange
        for (var i = 0; i < BackgroundShells.MaxRunning; i++)
        {
            await StartSleepAsync(cancellationToken);
        }

        // Act
        var result = await RunShellAsync(new { command = "true", background = true }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).Contains("This command was not run").And.Contains("shell_jobs");
        await Assert.That(_background.GetJobs()).Count().IsEqualTo(BackgroundShells.MaxRunning);
    }

    [Test]
    [SkipWhen("These tests use POSIX shell syntax.", nameof(IsWindows))]
    public async Task Dispose_WithRunningCommand_StopsIt(CancellationToken cancellationToken)
    {
        // Arrange
        await StartSleepAsync(cancellationToken);
        var job = _background.Find("bg1")!;

        // Act
        _background.Dispose();
        await _time.AdvanceUntilAsync(EndAsync(job), Step, cancellationToken);

        // Assert
        var listed = await Assert.That(_background.GetJobs()).HasSingleItem();
        await Assert.That(listed.Status).IsEqualTo(BackgroundShellStatus.Stopped);
    }

    [Test]
    [SkipWhen("These tests use POSIX shell syntax.", nameof(IsWindows))]
    public async Task Start_AfterDispose_RunsNothing(CancellationToken cancellationToken)
    {
        // Arrange
        _background.Dispose();

        // Act
        var result = await RunShellAsync(new { command = "sleep 300", background = true }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).Contains("closing");
        await Assert.That(_background.GetJobs()).IsEmpty();
    }

    [Test]
    [SkipWhen("These tests use POSIX shell syntax.", nameof(IsWindows))]
    public async Task Stop_RunningCommand_RaisesChangedWhenItEnds(CancellationToken cancellationToken)
    {
        // Arrange
        await StartSleepAsync(cancellationToken);
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _background.Changed += (_, _) =>
        {
            if (_background.GetJobs().Count == 1 && _background.GetJobs()[0].Status == BackgroundShellStatus.Stopped)
            {
                ended.TrySetResult();
            }
        };

        // Act
        var stopped = _background.Stop("bg1");
        await _time.AdvanceUntilAsync(ended.Task, Step, cancellationToken);

        // Assert
        await Assert.That(stopped).IsTrue();
        await Assert.That(_background.Stop("bg1")).IsFalse();
        await Assert.That(_background.Stop("nope")).IsFalse();
    }

    [Test]
    [SkipWhen("These tests use POSIX shell syntax.", nameof(IsWindows))]
    public async Task Start_MoreThanTheKeptLimit_DropsTheOldestFinishedCommands(CancellationToken cancellationToken)
    {
        // Arrange
        for (var i = 0; i < BackgroundShells.MaxKept + 3; i++)
        {
            await RunShellAsync(new { command = "true", background = true }, cancellationToken);
        }

        // Act
        var jobs = _background.GetJobs();

        // Assert
        await Assert.That(jobs).Count().IsEqualTo(BackgroundShells.MaxKept);
        await Assert.That(jobs[0].Id).IsEqualTo("bg4");
        await Assert.That(jobs[^1].Id).IsEqualTo("bg23");
    }

    [Test]
    [SkipWhen("These tests use POSIX shell syntax.", nameof(IsWindows))]
    public async Task ExecuteAsync_JobsList_ShowsStatusAndCommand(CancellationToken cancellationToken)
    {
        // Arrange
        await StartSleepAsync(cancellationToken);

        // Act
        var result = await RunJobsAsync(new { action = "list" }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(result.Output).StartsWith("bg1  running").And.Contains("sleep 300");
    }

    [Test]
    public async Task ExecuteAsync_JobsListWithNothingStarted_SaysSo(CancellationToken cancellationToken)
    {
        // Act
        var result = await RunJobsAsync(new { action = "list" }, cancellationToken);

        // Assert
        await Assert.That(result).IsEqualTo(ToolResult.Ok("No background commands."));
    }

    [Test]
    [SkipWhen("These tests use POSIX shell syntax.", nameof(IsWindows))]
    public async Task ExecuteAsync_JobsOutputOfRunningCommand_ReturnsWhatItPrintedSoFar(CancellationToken cancellationToken)
    {
        // Arrange
        await StartSleepAsync(cancellationToken);

        // Act
        var result = await RunJobsAsync(new { action = "output", id = "bg1" }, cancellationToken);

        // Assert
        await Assert.That(result.Output).StartsWith("up").And.EndsWith("[bg1: running]");
    }

    [Test]
    [SkipWhen("These tests use POSIX shell syntax.", nameof(IsWindows))]
    public async Task ExecuteAsync_JobsOutputWithWait_ReturnsWhenTheCommandEnds(CancellationToken cancellationToken)
    {
        // Arrange
        await StartSleepAsync(cancellationToken, timeoutSeconds: 20);

        // Act
        var run = RunJobsAsync(new { action = "output", id = "bg1", wait_seconds = 60 }, cancellationToken);
        var result = await _time.AdvanceUntilAsync(run, Step, cancellationToken);

        // Assert
        await Assert.That(result.Output).Contains("20-second time limit");
    }

    [Test]
    [SkipWhen("These tests use POSIX shell syntax.", nameof(IsWindows))]
    public async Task ExecuteAsync_JobsStop_StopsTheCommandAndReportsIt(CancellationToken cancellationToken)
    {
        // Arrange
        await StartSleepAsync(cancellationToken);

        // Act
        var run = RunJobsAsync(new { action = "stop", id = "bg1" }, cancellationToken);
        var result = await _time.AdvanceUntilAsync(run, Step, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(result.Output).StartsWith("Stopped bg1.").And.EndsWith("[bg1: stopped]");
        var listed = await Assert.That(_background.GetJobs()).HasSingleItem();
        await Assert.That(listed.Status).IsEqualTo(BackgroundShellStatus.Stopped);
    }

    [Test]
    [SkipWhen("These tests use POSIX shell syntax.", nameof(IsWindows))]
    public async Task ExecuteAsync_JobsStopOfEndedCommand_SaysItHadEnded(CancellationToken cancellationToken)
    {
        // Arrange
        await RunShellAsync(new { command = "true", background = true }, cancellationToken);

        // Act
        var result = await RunJobsAsync(new { action = "stop", id = "bg1" }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(result.Output).Contains("had already ended");
    }

    [Test]
    public async Task ExecuteAsync_JobsUnknownId_ReturnsAnErrorNamingTheKnownIds(CancellationToken cancellationToken)
    {
        // Act
        var result = await RunJobsAsync(new { action = "stop", id = "bg9" }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).Contains("no background command 'bg9'").And.Contains("none");
    }

    [Test]
    public async Task ExecuteAsync_JobsUnknownAction_ReturnsAnError(CancellationToken cancellationToken)
    {
        // Act
        var result = await RunJobsAsync(new { action = "restart" }, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
    }

    [Test]
    [SkipWhen("These tests use POSIX shell syntax.", nameof(IsWindows))]
    public async Task ExecuteAsync_JobsWaitOutOfRange_Throws(CancellationToken cancellationToken)
    {
        // Arrange
        await RunShellAsync(new { command = "true", background = true }, cancellationToken);

        // Act
        var act = async () => { await RunJobsAsync(new { action = "output", id = "bg1", wait_seconds = 1000 }, cancellationToken); };

        // Assert
        await Assert.That(act).Throws<ToolArgumentException>();
    }

    [Test]
    public async Task Properties_Always_AllowStoppingWithoutApproval()
    {
        // Assert
        await Assert.That(_jobs.Name).IsEqualTo("shell_jobs");
        await Assert.That(_jobs.IsReadOnly).IsTrue();
    }

    private static async Task EndAsync(BackgroundShell job)
    {
#pragma warning disable VSTHRD003 // The job's own task is the thing the test waits for.
        await job.Exit;
#pragma warning restore VSTHRD003
    }

    private async Task<ToolResult> StartInFakeSandboxAsync(CancellationToken cancellationToken)
    {
        var sandbox = IShellSandbox.Mock();
        var never = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var process = new SilentShellProcess(never);
        sandbox.StartAsync(Any<ShellLaunch>(), Any<CancellationToken>()).Returns(process);
        var sut = new ShellTool(Sh, sandbox.Object, _root.Root, _background, _time);
        var run = sut.ExecuteAsync(TempRoot.Args(new { command = "server", background = true }), _root.Context.WithShell(ShellMode.Writable), cancellationToken);
        var result = await _time.AdvanceUntilAsync(run, Step, cancellationToken);
        never.SetResult(0);
        return result;
    }

    private async Task<ToolResult> StartSleepAsync(CancellationToken cancellationToken, int timeoutSeconds = 3600)
    {
        var id = string.Create(CultureInfo.InvariantCulture, $"bg{_background.GetJobs().Count + 1}");
        var run = RunShellAsync(new { command = "echo up; sleep 300", background = true, timeout_seconds = timeoutSeconds }, cancellationToken);
        await WaitForOutputAsync(id);
        return await _time.AdvanceUntilAsync(run, Step, cancellationToken);
    }

    private async Task WaitForOutputAsync(string id)
    {
        using var giveUp = new CancellationTokenSource(TestTimeouts.Default);
        while (_background.Find(id)?.Output.ToString().Contains("up", StringComparison.Ordinal) != true)
        {
            await Task.Delay(10, giveUp.Token);
        }
    }

    private Task<ToolResult> RunShellAsync(object args, CancellationToken cancellationToken)
    {
        return _shell.ExecuteAsync(TempRoot.Args(args), Context, cancellationToken);
    }

    private Task<ToolResult> RunJobsAsync(object args, CancellationToken cancellationToken)
    {
        return _jobs.ExecuteAsync(TempRoot.Args(args), Context, cancellationToken);
    }

    /// <summary>
    /// A process that stays running until the test completes its exit task, so the background job outlives the start call.
    /// </summary>
    private sealed class SilentShellProcess(TaskCompletionSource<int> exit) : IShellProcess
    {
        public Stream Output { get; } = Stream.Null;

        public Stream Error { get; } = Stream.Null;

        public Task<int> WaitAsync(CancellationToken cancellationToken)
        {
            return exit.Task.WaitAsync(cancellationToken);
        }

        public void Kill()
        {
            // The test ends the process through its exit task, so killing it changes nothing here.
        }

        public void Dispose()
        {
            // Nothing is held open, so there is nothing to release.
        }
    }
}

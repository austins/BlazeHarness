using BlazeHarness.Core.Sandbox;
using BlazeHarness.Core.Tools;
using BlazeHarness.Core.Tools.Shell;
using BlazeHarness.Tests.Shared;
using Microsoft.Extensions.Time.Testing;
using System.Text;

namespace BlazeHarness.Core.Tests.Unit.Tools.Shell;

internal sealed class ShellToolSteerTests : IDisposable
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
    private readonly BackgroundShells _background;
    private readonly List<FakeShellProcess> _processes = [];

    public ShellToolSteerTests()
    {
        _background = new BackgroundShells(_time);
    }

    public void Dispose()
    {
        _background.Dispose();
        foreach (var process in _processes)
        {
            process.Dispose();
        }
    }

    [Test]
    public async Task ExecuteAsync_SteerCancelsForegroundCommand_MovesProcessToBackgroundWithoutKillingIt(CancellationToken cancellationToken)
    {
        // Arrange
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var process = Track(new FakeShellProcess(waiting));
        var sandbox = new FakeShellSandbox(process);
        var sut = CreateTool(sandbox);
        var lines = new List<string>();
        using var steer = new CancellationTokenSource();
        var context = new ToolContext(Path.GetTempPath())
            .WithOutputLine(lines.Add)
            .WithSteer(steer.Token);
        var task = sut.ExecuteAsync(ToolArguments.Parse("""{"command":"sleep 60"}"""), context, cancellationToken);
        await waiting.Task.Bounded();

        // Act
        await steer.CancelAsync();
        var result = await task.Bounded();

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(result.Output).Contains("Moved to the background as bg1");
        await Assert.That(result.Output).Contains("shell_jobs");
        await Assert.That(process.Killed).IsFalse();
        await Assert.That(process.Disposed).IsFalse();
        await Assert.That(_background.RunningCount).IsEqualTo(1);
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _background.Changed += (_, _) =>
        {
            if (_background.RunningCount == 0)
            {
                ended.TrySetResult();
            }
        };
        var job = _background.Find("bg1");
        await Assert.That(job).IsNotNull();
        await Assert.That(job!.IsRunning).IsTrue();
        process.Complete(0);
        await ended.Task.Bounded();
        await Assert.That(job.IsRunning).IsFalse();
    }

    [Test]
    public async Task ExecuteAsync_StopCancelsForegroundCommand_KillsProcessEvenWhenSteerIsWatched()
    {
        // Arrange
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var process = Track(new FakeShellProcess(waiting));
        var sandbox = new FakeShellSandbox(process);
        var sut = CreateTool(sandbox);
        using var stop = new CancellationTokenSource();
        using var steer = new CancellationTokenSource();
        var context = new ToolContext(Path.GetTempPath()).WithSteer(steer.Token);
        var task = sut.ExecuteAsync(ToolArguments.Parse("""{"command":"sleep 60"}"""), context, stop.Token);
        await waiting.Task.Bounded();

        // Act
        await stop.CancelAsync();
        var cancelled = false;
        try
        {
            await task.Bounded();
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }

        // Assert
        await Assert.That(cancelled).IsTrue();
        await Assert.That(process.Killed).IsTrue();
        await Assert.That(process.Disposed).IsTrue();
        await Assert.That(_background.RunningCount).IsEqualTo(0);
    }

    [Test]
    public async Task ExecuteAsync_SteerWhenBackgroundAtLimit_KeepsWaitingInForeground(CancellationToken cancellationToken)
    {
        // Arrange
        for (var i = 0; i < BackgroundShells.MaxRunning; i++)
        {
            var running = Track(new FakeShellProcess());
            var bg = _background.Start(running, $"bg-{i}", TimeSpan.FromMinutes(5), new ShellOutput(), Task.CompletedTask, cancellationToken: cancellationToken);
            await Assert.That(bg).IsNotNull();
        }

        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondWait = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var process = Track(new FakeShellProcess(waiting, secondWait));
        var sandbox = new FakeShellSandbox(process);
        var sut = CreateTool(sandbox);
        using var steer = new CancellationTokenSource();
        var context = new ToolContext(Path.GetTempPath()).WithSteer(steer.Token);
        var task = sut.ExecuteAsync(ToolArguments.Parse("""{"command":"long-run"}"""), context, cancellationToken);
        await waiting.Task.Bounded();

        // Act
        await steer.CancelAsync();
        await secondWait.Task.Bounded();
        await Assert.That(task.IsCompleted).IsFalse();
        process.Complete(0);
        var result = await task.Bounded();

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(result.Output).Contains("[exit code 0]");
        await Assert.That(result.Output).DoesNotContain("Moved to the background");
        await Assert.That(process.Killed).IsFalse();
        await Assert.That(_background.RunningCount).IsEqualTo(BackgroundShells.MaxRunning);
    }

    [Test]
    public async Task ExecuteAsync_StopFiresDuringBackgroundRegistration_KillsProcessAndThrows()
    {
        // Arrange
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var process = Track(new FakeShellProcess(waiting));
        var sandbox = new FakeShellSandbox(process);
        var sut = CreateTool(sandbox);
        using var stop = new CancellationTokenSource();
        using var steer = new CancellationTokenSource();
        _background.Changed += (_, _) => stop.Cancel();
        var context = new ToolContext(Path.GetTempPath()).WithSteer(steer.Token);
        var task = sut.ExecuteAsync(ToolArguments.Parse("""{"command":"sleep 60"}"""), context, stop.Token);
        await waiting.Task.Bounded();

        // Act
        await steer.CancelAsync();
        var cancelled = false;
        try
        {
            await task.Bounded();
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }

        // Assert
        await Assert.That(cancelled).IsTrue();
        await Assert.That(process.Killed).IsTrue();
        await Assert.That(process.Disposed).IsTrue();
        await Assert.That(_background.RunningCount).IsEqualTo(0);
    }

    [Test]
    public async Task ExecuteAsync_TimeoutFiresDuringBackgroundRegistration_KillsProcessAndReturnsTimeoutError(CancellationToken cancellationToken)
    {
        // Arrange
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var process = Track(new FakeShellProcess(waiting));
        var sandbox = new FakeShellSandbox(process);
        var sut = CreateTool(sandbox);
        using var steer = new CancellationTokenSource();
        _background.Changed += (_, _) => _time.Advance(TimeSpan.FromSeconds(10));
        var context = new ToolContext(Path.GetTempPath()).WithSteer(steer.Token);
        var task = sut.ExecuteAsync(ToolArguments.Parse("""{"command":"sleep 60","timeout_seconds":5}"""), context, cancellationToken);
        await waiting.Task.Bounded();

        // Act
        await steer.CancelAsync();
        var result = await task.Bounded();

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).Contains("ran longer than 5 seconds");
        await Assert.That(process.Killed).IsTrue();
        await Assert.That(process.Disposed).IsTrue();
        await Assert.That(_background.RunningCount).IsEqualTo(0);
    }

    private FakeShellProcess Track(FakeShellProcess process)
    {
        _processes.Add(process);
        return process;
    }

    private ShellTool CreateTool(IShellSandbox sandbox)
    {
        var shell = new ShellInfo("sh", "/bin/sh", IsPowerShell: false);
        return new ShellTool(shell, sandbox, Path.GetTempPath(), _background, _time);
    }

    private sealed class FakeShellSandbox(IShellProcess process) : IShellSandbox
    {
        public SandboxStatus Status => new(true, "fake", string.Empty);

        public Task<IShellProcess> StartAsync(ShellLaunch launch, CancellationToken cancellationToken)
        {
            return Task.FromResult(process);
        }
    }

    private sealed class FakeShellProcess(TaskCompletionSource? waiting = null, TaskCompletionSource? secondWait = null) : IShellProcess
    {
        private readonly TaskCompletionSource<int> _exit = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _waitCount;

        public Stream Output { get; } = new MemoryStream(Encoding.UTF8.GetBytes("hello\n"));

        public Stream Error { get; } = new MemoryStream();

        public bool Killed { get; private set; }

        public bool Disposed { get; private set; }

        public Task<int> WaitAsync(CancellationToken cancellationToken)
        {
            var count = Interlocked.Increment(ref _waitCount);
            if (count == 1)
            {
                waiting?.TrySetResult();
            }
            else if (count == 2)
            {
                secondWait?.TrySetResult();
            }

            return _exit.Task.WaitAsync(cancellationToken);
        }

        public void Complete(int code)
        {
            _exit.TrySetResult(code);
        }

        public void Kill()
        {
            Killed = true;
            _exit.TrySetResult(-1);
        }

        public void Dispose()
        {
            Disposed = true;
            Output.Dispose();
            Error.Dispose();
        }
    }
}

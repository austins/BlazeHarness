using BlazeHarness.Core.Sandbox;
using BlazeHarness.Core.Tools;
using BlazeHarness.Core.Tools.Shell;
using BlazeHarness.Tests.Shared;
using Microsoft.Extensions.Time.Testing;
using System.Collections.Concurrent;
using System.Text.Json;

namespace BlazeHarness.Core.Tests.Integration.Tools.Shell;

internal sealed class ShellToolTests : IDisposable
{
    private readonly TempRoot _root = new();
    private readonly FakeTimeProvider _time = new();
    private readonly BackgroundShells _background;
    private readonly ShellTool _sut;

    public ShellToolTests()
    {
        _background = new BackgroundShells(_time);
        _sut = new ShellTool(Sh, new NoShellSandbox("none"), _root.Root, _background, _time);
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
    public async Task ExecuteAsync_SuccessfulCommand_ReturnsOutputAndExitCode(CancellationToken cancellationToken)
    {
        // Act
        var result = await RunAsync(new { command = "echo hello" }, cancellationToken);

        // Assert
        await Assert.That(result).IsEqualTo(ToolResult.Ok("hello\n[exit code 0]"));
    }

    [Test]
    [SkipWhen("These tests use POSIX shell syntax.", nameof(IsWindows))]
    public async Task ExecuteAsync_FailingCommand_ReturnsAnErrorWithTheExitCode(CancellationToken cancellationToken)
    {
        // Act
        var result = await RunAsync(new { command = "echo oops >&2; exit 3" }, cancellationToken);

        // Assert
        await Assert.That(result).IsEqualTo(ToolResult.Error("oops\n[exit code 3]"));
    }

    [Test]
    [SkipWhen("These tests use POSIX shell syntax.", nameof(IsWindows))]
    public async Task ExecuteAsync_Command_RunsInTheWorkingFolder(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write("marker.txt", "x");

        // Act
        var result = await RunAsync(new { command = "pwd; ls" }, cancellationToken);

        // Assert
        await Assert.That(result.Output).Contains(_root.Root).And.Contains("marker.txt");
    }

    [Test]
    [SkipWhen("These tests use POSIX shell syntax.", nameof(IsWindows))]
    public async Task ExecuteAsync_CommandThatReadsInput_SeesEndOfInputInsteadOfWaiting(CancellationToken cancellationToken)
    {
        // Act
        var result = await RunAsync(new { command = "cat; echo done" }, cancellationToken);

        // Assert
        await Assert.That(result).IsEqualTo(ToolResult.Ok("done\n[exit code 0]"));
    }

    [Test]
    [SkipWhen("These tests use POSIX shell syntax.", nameof(IsWindows))]
    public async Task ExecuteAsync_LongRunningCommand_StopsAtTheTimeoutAndKeepsOutputSoFar(CancellationToken cancellationToken)
    {
        // Arrange
        var ready = Path.Combine(_root.Root, "ready.txt");

        // Act
        var run = RunAsync(new { command = $"echo started; echo ready > '{ready}'; sleep 30", timeout_seconds = 1 }, cancellationToken);
        await WaitForFileAsync(ready);
        var result = await _time.AdvanceUntilAsync(run, TimeSpan.FromSeconds(1), cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).StartsWith("started").And.Contains("ran longer than 1 seconds");
    }

    [Test]
    [SkipWhen("These tests use POSIX shell syntax.", nameof(IsWindows))]
    public async Task ExecuteAsync_Cancelled_KillsTheWholeProcessTree(CancellationToken cancellationToken)
    {
        // Arrange
        var ready = Path.Combine(_root.Root, "ready.txt");
        var command = $"sleep 300 & echo ready > '{ready}'; wait";

        // Act
        // The clock never advances, so the grace period for output can't end: the call only returns when the child that holds the output pipe is gone.
        var act = async () => { await RunUntilCancelledAsync(command, ready, cancellationToken); };

        // Assert
        await Assert.That(act).Throws<OperationCanceledException>();
    }

    [Test]
    [SkipWhen("These tests use POSIX shell syntax.", nameof(IsWindows))]
    public async Task ExecuteAsync_HugeOutput_KeepsTheStartAndTheEnd(CancellationToken cancellationToken)
    {
        // Act
        var result = await RunAsync(new { command = "seq 1 100000" }, cancellationToken);

        // Assert
        await Assert.That(result.Output.Length).IsLessThan(ToolSet.MaxOutputCharacters);
        await Assert.That(result.Output).StartsWith("1\n2\n").And.Contains("characters left out").And.EndsWith("100000\n[exit code 0]");
    }

    [Test]
    [SkipWhen("These tests use POSIX shell syntax.", nameof(IsWindows))]
    public async Task ExecuteAsync_TimeoutOutOfRange_Throws(CancellationToken cancellationToken)
    {
        // Act
        var act = async () => { await RunAsync(new { command = "true", timeout_seconds = 100000 }, cancellationToken); };

        // Assert
        await Assert.That(act).Throws<ToolArgumentException>();
    }

    [Test]
    [SkipWhen("These tests use POSIX shell syntax.", nameof(IsWindows))]
    public async Task ExecuteAsync_ShellThatCannotStart_ReturnsAnError(CancellationToken cancellationToken)
    {
        // Arrange
        var sut = new ShellTool(new ShellInfo("bash", Path.Combine(_root.Root, "missing-shell"), IsPowerShell: false), new NoShellSandbox("none"), _root.Root, _background, _time);

        // Act
        var result = await sut.ExecuteAsync(TempRoot.Args(new { command = "true" }), Context, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).StartsWith("Could not start bash");
    }

    [Test]
    public async Task Summarize_MultiLineCommand_ShowsTheFirstLine()
    {
        // Arrange
        using var document = JsonDocument.Parse("""{"command":"cd src\nmake"}""");

        // Act
        var summary = _sut.Summarize(document.RootElement);

        // Assert
        await Assert.That(summary).IsEqualTo("cd src …");
    }

    [Test]
    public async Task Properties_Always_RequireApprovalAndNameTheShell()
    {
        // Assert
        await Assert.That(_sut.IsReadOnly).IsFalse();
        await Assert.That(_sut.Name).IsEqualTo("shell");
        await Assert.That(_sut.Description).Contains(Sh.Name);
        using var schema = JsonDocument.Parse(_sut.InputSchema);
        await Assert.That(schema.RootElement.GetProperty("required")[0].GetString()).IsEqualTo("command");
    }

    [Test]
    [SkipWhen("These tests use POSIX shell syntax.", nameof(IsWindows))]
    public async Task ExecuteAsync_ContextWithLineReceiver_ReportsEachLineAsItIsPrinted(CancellationToken cancellationToken)
    {
        // Arrange
        ConcurrentQueue<string> seen = new();
        var context = Context.WithOutputLine(seen.Enqueue);

        // Act
        var result = await _sut.ExecuteAsync(TempRoot.Args(new { command = "echo one; echo two" }), context, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(seen).IsEquivalentTo(["one", "two"], CollectionOrdering.Matching);
    }

    private static async Task WaitForFileAsync(string path)
    {
        using var giveUp = new CancellationTokenSource(TestTimeouts.Default);
        while (!File.Exists(path))
        {
            await Task.Delay(10, giveUp.Token);
        }
    }

    private async Task<ToolResult> RunUntilCancelledAsync(string command, string readyFile, CancellationToken cancellationToken)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var run = _sut.ExecuteAsync(TempRoot.Args(new { command }), Context, cts.Token);
        await WaitForFileAsync(readyFile);
        await cts.CancelAsync();
        return await run.Bounded();
    }

    private Task<ToolResult> RunAsync(object args, CancellationToken cancellationToken)
    {
        return _sut.ExecuteAsync(TempRoot.Args(args), Context, cancellationToken);
    }
}

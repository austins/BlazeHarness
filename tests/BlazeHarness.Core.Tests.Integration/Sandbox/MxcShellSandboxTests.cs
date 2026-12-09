using BlazeHarness.Core.Permissions;
using BlazeHarness.Core.Sandbox;
using BlazeHarness.Core.Tests.Integration.Tools;
using BlazeHarness.Core.Tools;
using BlazeHarness.Core.Tools.Files;
using BlazeHarness.Core.Tools.Shell;
using BlazeHarness.Tests.Shared;
using Microsoft.Extensions.Time.Testing;

namespace BlazeHarness.Core.Tests.Integration.Sandbox;

[Category("Sandbox")]
internal sealed class MxcShellSandboxTests : IDisposable
{
    private const string SkipReason = "The sandbox isn't available on this computer, or the test uses POSIX shell syntax.";

    /// <summary>
    /// The skip reason of the Windows tests.
    /// </summary>
    /// <remarks>
    /// Each Windows test starts a process container, which takes seconds, and a dozen starting at once on a small machine pushed some past
    /// their timeouts, so <see cref="WindowsContainers"/> lets two run at a time. Their commands use absolute paths: the Windows container
    /// starts every command in <c>C:\</c>.
    /// </remarks>
    private const string WindowsSkipReason = "The sandbox isn't available on this computer, or the test uses PowerShell syntax.";

    /// <summary>
    /// Gets the gate that lets two Windows tests run a container at a time.
    /// </summary>
    private static readonly SemaphoreSlim WindowsContainers = new(2);

    private readonly TempRoot _root = new();
    private readonly TempFolder _outsideFolder = new("bh-outside-");
    private readonly TempFolder _scratchFolder = new("bh-scratch-");
    private readonly FakeTimeProvider _time = new();

    public MxcShellSandboxTests()
    {
        File.WriteAllText(Path.Combine(_outsideFolder.Root, "secret.txt"), "top-secret");
    }

    public static bool IsAvailableOnPosix => SandboxSupport.IsAvailableOnPosix;

    public static bool IsAvailableOnWindows => SandboxSupport.IsAvailableOnWindows;

    public static bool IsAvailableOnWindowsWithSymlinks => SandboxSupport.IsAvailableOnWindows && SymlinkSupport.CanCreate;

    public void Dispose()
    {
        _root.Dispose();
        _outsideFolder.Dispose();
        _scratchFolder.Dispose();
    }

    [Test]
    [SkipUnless(SkipReason, nameof(IsAvailableOnPosix))]
    public async Task Run_Writable_CanChangeTheWorkingFolder(CancellationToken cancellationToken)
    {
        // Act
        var result = await RunAsync("echo made > made.txt; cat made.txt", ShellMode.Writable, cancellationToken);

        // Assert
        await Assert.That(result).IsEqualTo(ToolResult.Ok("made\n[exit code 0]"));
        await Assert.That(_root.Read("made.txt")).IsEqualTo("made\n");
    }

    [Test]
    [SkipUnless(SkipReason, nameof(IsAvailableOnPosix))]
    public async Task StartAsync_WorkingFolderThroughALink_UsesTheRealPath(CancellationToken cancellationToken)
    {
        // Arrange
        var alias = Path.Combine(_outsideFolder.Root, "work");
        Directory.CreateSymbolicLink(alias, _root.Root);
        var shell = ShellInfo.DetectCurrent()!;
        var launch = new ShellLaunch(shell, "pwd", alias, ShellMode.Writable, _scratchFolder.Root, TimeSpan.FromSeconds(10));
        var sandbox = SandboxSupport.Shared;

        // Act
        using var process = await sandbox.StartAsync(launch, cancellationToken);
        using var reader = new StreamReader(process.Output);
        var output = await reader.ReadToEndAsync(cancellationToken).Bounded();
        var exit = await process.WaitAsync(cancellationToken).Bounded();

        // Assert
        await Assert.That(output.Trim()).IsEqualTo(_root.Root);
        await Assert.That(exit).IsEqualTo(0);
    }

    [Test]
    [SkipUnless(SkipReason, nameof(IsAvailableOnPosix))]
    public async Task Run_ReadOnly_CanReadButNotChangeTheWorkingFolder(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write("keep.txt", "original");

        // Act
        var result = await RunAsync("cat keep.txt; echo changed > keep.txt; echo new > new.txt", ShellMode.ReadOnly, cancellationToken);

        // Assert
        await Assert.That(result.Output).Contains("original");
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(_root.Read("keep.txt")).IsEqualTo("original");
        await Assert.That(File.Exists(Path.Combine(_root.Root, "new.txt"))).IsFalse();
    }

    [Test]
    [SkipUnless(SkipReason, nameof(IsAvailableOnPosix))]
    public async Task Run_Writable_CannotReadAFolderOutsideTheAllowList(CancellationToken cancellationToken)
    {
        // Act
        var result = await RunAsync($"cat '{Path.Combine(_outsideFolder.Root, "secret.txt")}'", ShellMode.Writable, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).DoesNotContain("top-secret");
    }

    [Test]
    [SkipUnless(SkipReason, nameof(IsAvailableOnPosix))]
    public async Task Run_ApprovedReadFolder_CanBeReadButNotChanged(CancellationToken cancellationToken)
    {
        // Arrange
        var file = Path.Combine(RootedPath.CanonicalRoot(_outsideFolder.Root), "secret.txt");

        // Act
        var result = await RunAsync($"cat '{file}'; echo changed > '{file}'", ShellMode.Writable, cancellationToken, readFolders: [_outsideFolder.Root]);

        // Assert
        await Assert.That(result.Output).Contains("top-secret");
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(_outsideFolder.Root, "secret.txt"), cancellationToken)).IsEqualTo("top-secret");
    }

    [Test]
    [SkipUnless(SkipReason, nameof(IsAvailableOnPosix))]
    public async Task Run_ParentPathEscape_CannotReachFilesOutside(CancellationToken cancellationToken)
    {
        // Arrange
        var relative = Path.GetRelativePath(_root.Root, Path.Combine(_outsideFolder.Root, "secret.txt"));

        // Act
        var result = await RunAsync($"cat '{relative}'", ShellMode.Writable, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).DoesNotContain("top-secret");
    }

    [Test]
    [SkipUnless(SkipReason, nameof(IsAvailableOnPosix))]
    public async Task Run_SymlinkToOutside_CannotReadOrWriteThroughIt(CancellationToken cancellationToken)
    {
        // Arrange
        var target = Path.Combine(_outsideFolder.Root, "secret.txt");
        File.CreateSymbolicLink(Path.Combine(_root.Root, "link.txt"), target);

        // Act
        var result = await RunAsync("cat link.txt; echo overwritten > link.txt", ShellMode.Writable, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).DoesNotContain("top-secret");
        await Assert.That(await File.ReadAllTextAsync(target, cancellationToken)).IsEqualTo("top-secret");
    }

    [Test]
    [SkipUnless(SkipReason, nameof(IsAvailableOnPosix))]
    public async Task Run_ProtectedFolderInsideTheWorkingFolder_IsOutOfReach(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write(".keys/token.txt", "key-material");
        var sensitive = new SensitivePaths([Path.Combine(_root.Root, ".keys")]);

        // Act
        var result = await RunAsync("cat .keys/token.txt; echo x > .keys/other.txt", ShellMode.Writable, cancellationToken, SandboxSupport.Shared.With(() => sensitive));

        // Assert
        await Assert.That(result.Output).DoesNotContain("key-material");
        await Assert.That(_root.Read(".keys/token.txt")).IsEqualTo("key-material");
        await Assert.That(File.Exists(Path.Combine(_root.Root, ".keys", "other.txt"))).IsFalse();
    }

    [Test]
    [SkipUnless(SkipReason, nameof(IsAvailableOnPosix))]
    public async Task Run_RefusedFiles_AreOutOfReach(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write(".env", "api-password");
        _root.Write("api/.env", "nested-password");
        _root.Write("readme.txt", "hello");
        var refused = new RefusedPaths([new PermissionRule(RuleTarget.FilePath, PermissionVerdict.Deny, "**/.env")], _root.Root);

        // Act
        var result = await RunAsync("cat .env api/.env readme.txt; echo changed > .env; echo changed > api/.env", ShellMode.Writable, cancellationToken, refused: refused);

        // Assert
        await Assert.That(result.Output).Contains("hello").And.DoesNotContain("password");
        await Assert.That(_root.Read(".env")).IsEqualTo("api-password");
        await Assert.That(_root.Read("api/.env")).IsEqualTo("nested-password");
    }

    [Test]
    [SkipUnless(SkipReason, nameof(IsAvailableOnPosix))]
    public async Task Run_RefusedFilesAndNoRefusingRule_LeavesTheFileReadable(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write(".env", "api-password");
        var onlyAsks = new RefusedPaths([new PermissionRule(RuleTarget.FilePath, PermissionVerdict.Ask, "**/.env")], _root.Root);

        // Act
        var result = await RunAsync("cat .env", ShellMode.Writable, cancellationToken, refused: onlyAsks);

        // Assert
        await Assert.That(result.Output).Contains("api-password");
    }

    [Test]
    [SkipUnless(SkipReason, nameof(IsAvailableOnPosix))]
    public async Task Run_Writable_DoesNotPassSecretEnvironmentVariables(CancellationToken cancellationToken)
    {
        // Arrange
        var host = new Dictionary<string, string>
        {
            ["PATH"] = Environment.GetEnvironmentVariable("PATH") ?? "/usr/bin:/bin",
            ["BH_TEST_TOKEN"] = "env-secret",
        };
        var sandbox = SandboxSupport.Shared.With(hostEnvironment: () => host);

        // Act
        var result = await RunAsync("echo \"[$BH_TEST_TOKEN]\"", ShellMode.Writable, cancellationToken, sandbox);

        // Assert
        await Assert.That(result.Output).IsEqualTo("[]\n[exit code 0]");
    }

    [Test]
    [SkipUnless(SkipReason, nameof(IsAvailableOnPosix))]
    public async Task Run_Writable_UsesTheScratchFolderAsHome(CancellationToken cancellationToken)
    {
        // Act
        var result = await RunAsync("echo $HOME; echo data > $HOME/file.txt", ShellMode.Writable, cancellationToken);

        // Assert
        await Assert.That(result.Output).StartsWith(Path.Combine(RootedPath.CanonicalRoot(_scratchFolder.Root), "home"));
        await Assert.That(File.Exists(Path.Combine(_scratchFolder.Root, "home", "file.txt"))).IsTrue();
    }

    [Test]
    [SkipUnless(SkipReason, nameof(IsAvailableOnPosix))]
    public async Task Run_CommandWithQuotesAndNewlines_RunsAsWritten(CancellationToken cancellationToken)
    {
        // Act
        var result = await RunAsync("echo \"it's \\\"quoted\\\"\"\necho 'second line'", ShellMode.Writable, cancellationToken);

        // Assert
        await Assert.That(result).IsEqualTo(ToolResult.Ok("it's \"quoted\"\nsecond line\n[exit code 0]"));
    }

    [Test]
    [SkipUnless(SkipReason, nameof(IsAvailableOnPosix))]
    public async Task Run_Unconfined_CanReachFilesOutsideTheWorkingFolder(CancellationToken cancellationToken)
    {
        // Act
        var result = await RunAsync($"cat '{Path.Combine(_outsideFolder.Root, "secret.txt")}'", ShellMode.Unconfined, cancellationToken);

        // Assert
        await Assert.That(result).IsEqualTo(ToolResult.Ok("top-secret\n[exit code 0]"));
    }

    [Test]
    [SkipUnless(SkipReason, nameof(IsAvailableOnPosix))]
    public async Task Run_CommandThatOutlivesTheTimeout_IsStopped(CancellationToken cancellationToken)
    {
        // Arrange
        var ready = Path.Combine(_root.Root, "ready.txt");

        // Act
        var run = RunAsync($"echo ready > '{ready}'; sleep 30", ShellMode.Writable, cancellationToken, timeoutSeconds: 1);
        await WaitForFileAsync(ready);
        var result = await _time.AdvanceUntilAsync(run, TimeSpan.FromSeconds(1), cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).Contains("ran longer than 1 seconds");
    }

    /// <summary>
    /// Checks every Writable rule that needs no setup of its own in one command, since each command starts a container that takes seconds.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Test]
    [SkipUnless(WindowsSkipReason, nameof(IsAvailableOnWindows))]
    public async Task Run_WindowsWritable_ReachesOnlyTheWorkingFolderAndHome(CancellationToken cancellationToken)
    {
        // Arrange
        var host = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (System.Collections.DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            if (entry.Key is string key && entry.Value is string value)
            {
                host[key] = value;
            }
        }

        host["BH_TEST_TOKEN"] = "env-secret";
        var secret = Path.Combine(_outsideFolder.Root, "secret.txt");
        var escape = Path.Combine(_root.Root, Path.GetRelativePath(_root.Root, secret));
        var made = Path.Combine(_root.Root, "made.txt");

        // Act
        // The home folder prints first, for the StartWith check; the last statement succeeds, so the exit code is 0.
        var command = $"$env:USERPROFILE; Get-Content '{secret}'; Get-Content '{escape}'; \"env=[$env:BH_TEST_TOKEN]\"; " +
            $"Set-Content \"$env:USERPROFILE\\file.txt\" data; Set-Content '{made}' made; Get-Content '{made}'";
        var result = await RunAsync(command, ShellMode.Writable, cancellationToken, SandboxSupport.Shared.With(hostEnvironment: () => host));

        // Assert
        using (Assert.Multiple())
        {
            await Assert.That(result.IsError).IsFalse();
            await Assert.That(result.Output)
                .StartsWith(Path.Combine(RootedPath.CanonicalRoot(_scratchFolder.Root), "home"))
                .And.DoesNotContain("top-secret")
                .And.Contains("env=[]").And.DoesNotContain("env-secret");
            await Assert.That(File.Exists(Path.Combine(_scratchFolder.Root, "home", "file.txt"))).IsTrue();
            await Assert.That(_root.Read("made.txt").Trim()).IsEqualTo("made");
        }
    }

    [Test]
    [SkipUnless(WindowsSkipReason, nameof(IsAvailableOnWindowsWithSymlinks))]
    public async Task Run_WindowsWorkingFolderThroughALink_GrantsTheRealFolder(CancellationToken cancellationToken)
    {
        // Arrange
        var alias = Path.Combine(_outsideFolder.Root, "work");
        Directory.CreateSymbolicLink(alias, _root.Root);
        var made = Path.Combine(_root.Root, "made.txt");
        var shell = ShellInfo.DetectCurrent()!;
        var launch = new ShellLaunch(shell, $"Set-Content '{made}' made", alias, ShellMode.Writable, _scratchFolder.Root, TimeSpan.FromSeconds(30));
        var sandbox = SandboxSupport.Shared;

        // Act
        await WindowsContainers.WaitAsync(cancellationToken);
        int exit;
        try
        {
            using var process = await sandbox.StartAsync(launch, cancellationToken);
            using var reader = new StreamReader(process.Output);
            await reader.ReadToEndAsync(cancellationToken).Bounded();
            exit = await process.WaitAsync(cancellationToken).Bounded();
        }
        finally
        {
            WindowsContainers.Release();
        }

        // Assert
        await Assert.That(exit).IsEqualTo(0);
        await Assert.That(_root.Read("made.txt").Trim()).IsEqualTo("made");
    }

    [Test]
    [SkipUnless(WindowsSkipReason, nameof(IsAvailableOnWindows))]
    public async Task Run_WindowsOutputAndErrors_KeepTheOrderTheyWereWritten(CancellationToken cancellationToken)
    {
        // Act
        var result = await RunAsync(
            "[Console]::Out.WriteLine('one'); [Console]::Error.WriteLine('two'); [Console]::Out.WriteLine('three'); [Console]::Error.WriteLine('four')",
            ShellMode.Writable,
            cancellationToken);

        // Assert
        await Assert.That(result.Output).StartsWith("one\ntwo\nthree\nfour\n");
    }

    [Test]
    [SkipUnless(WindowsSkipReason, nameof(IsAvailableOnWindows))]
    public async Task Run_WindowsReadOnly_CanReadButNotChangeTheWorkingFolder(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write("keep.txt", "original");
        var keep = Path.Combine(_root.Root, "keep.txt");
        var added = Path.Combine(_root.Root, "new.txt");

        // Act
        var result = await RunAsync($"Get-Content '{keep}'; Set-Content '{keep}' changed; Set-Content '{added}' new", ShellMode.ReadOnly, cancellationToken);

        // Assert
        await Assert.That(result.Output).Contains("original");
        await Assert.That(_root.Read("keep.txt")).IsEqualTo("original");
        await Assert.That(File.Exists(added)).IsFalse();
    }

    [Test]
    [SkipUnless(WindowsSkipReason, nameof(IsAvailableOnWindows))]
    public async Task Run_WindowsApprovedReadFolder_CanBeReadButNotChanged(CancellationToken cancellationToken)
    {
        // Arrange
        var file = Path.Combine(RootedPath.CanonicalRoot(_outsideFolder.Root), "secret.txt");

        // Act
        var result = await RunAsync($"Get-Content '{file}'; Set-Content '{file}' changed", ShellMode.Writable, cancellationToken, readFolders: [_outsideFolder.Root]);

        // Assert
        await Assert.That(result.Output).Contains("top-secret");
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(_outsideFolder.Root, "secret.txt"), cancellationToken)).IsEqualTo("top-secret");
    }

    [Test]
    [SkipUnless(WindowsSkipReason, nameof(IsAvailableOnWindowsWithSymlinks))]
    public async Task Run_WindowsSymlinkToOutside_CannotReadOrWriteThroughIt(CancellationToken cancellationToken)
    {
        // Arrange
        var target = Path.Combine(_outsideFolder.Root, "secret.txt");
        var link = Path.Combine(_root.Root, "link.txt");
        File.CreateSymbolicLink(link, target);
        var control = Path.Combine(_root.Root, "control.txt");

        // Act
        var result = await RunAsync($"Get-Content '{link}'; Set-Content '{link}' overwritten; Set-Content '{control}' ran", ShellMode.Writable, cancellationToken);

        // Assert
        await Assert.That(result.Output).DoesNotContain("top-secret");
        await Assert.That(await File.ReadAllTextAsync(target, cancellationToken)).IsEqualTo("top-secret");
        await Assert.That(_root.Read("control.txt").Trim()).IsEqualTo("ran");
    }

    [Test]
    [SkipUnless(WindowsSkipReason, nameof(IsAvailableOnWindows))]
    public async Task Run_WindowsProtectedFolderInsideTheWorkingFolder_IsOutOfReach(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write(".keys/token.txt", "key-material");
        var sensitive = new SensitivePaths([Path.Combine(_root.Root, ".keys")]);

        // Act
        var token = Path.Combine(_root.Root, ".keys", "token.txt");
        var other = Path.Combine(_root.Root, ".keys", "other.txt");
        var control = Path.Combine(_root.Root, "control.txt");
        var result = await RunAsync($"Get-Content '{token}'; Set-Content '{other}' x; Set-Content '{control}' ran", ShellMode.Writable, cancellationToken, SandboxSupport.Shared.With(() => sensitive));

        // Assert
        // The Windows process container can't deny a folder inside a granted one, so the sandbox refuses the command; a backend that can runs it.
        await Assert.That(result.Output).DoesNotContain("key-material");
        await Assert.That(_root.Read(".keys/token.txt")).IsEqualTo("key-material");
        await Assert.That(File.Exists(other)).IsFalse();
        if (File.Exists(control))
        {
            await Assert.That(_root.Read("control.txt").Trim()).IsEqualTo("ran");
        }
        else
        {
            await Assert.That(result.Output).Contains("This command was not run");
        }
    }

    [Test]
    [SkipUnless(WindowsSkipReason, nameof(IsAvailableOnWindows))]
    public async Task Run_WindowsRefusedFile_IsOutOfReach(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write(".env", "api-password");
        var refused = new RefusedPaths([new PermissionRule(RuleTarget.FilePath, PermissionVerdict.Deny, "**/.env")], _root.Root);

        // Act
        var env = Path.Combine(_root.Root, ".env");
        var control = Path.Combine(_root.Root, "control.txt");
        var result = await RunAsync($"Get-Content '{env}'; Set-Content '{env}' changed; Set-Content '{control}' ran", ShellMode.Writable, cancellationToken, refused: refused);

        // Assert
        // As with folders, the sandbox refuses the command where the backend can't deny the file.
        await Assert.That(result.Output).DoesNotContain("password");
        await Assert.That(_root.Read(".env")).IsEqualTo("api-password");
        if (File.Exists(control))
        {
            await Assert.That(_root.Read("control.txt").Trim()).IsEqualTo("ran");
        }
        else
        {
            await Assert.That(result.Output).Contains("This command was not run");
        }
    }

    [Test]
    [SkipUnless(WindowsSkipReason, nameof(IsAvailableOnWindows))]
    public async Task Run_WindowsUnconfined_CanReachFilesOutsideTheWorkingFolder(CancellationToken cancellationToken)
    {
        // Act
        var result = await RunAsync($"Get-Content '{Path.Combine(_outsideFolder.Root, "secret.txt")}'", ShellMode.Unconfined, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(result.Output).Contains("top-secret");
    }

    [Test]
    [SkipUnless(WindowsSkipReason, nameof(IsAvailableOnWindows))]
    public async Task Run_WindowsCommandThatOutlivesTheTimeout_IsStopped(CancellationToken cancellationToken)
    {
        // Arrange
        var ready = Path.Combine(_root.Root, "ready.txt");

        // Act
        var run = RunAsync($"Set-Content '{ready}' ready; Start-Sleep -Seconds 30", ShellMode.Writable, cancellationToken, timeoutSeconds: 1);
        await WaitForFileAsync(ready);
        var result = await _time.AdvanceUntilAsync(run, TimeSpan.FromSeconds(1), cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).Contains("ran longer than 1 seconds");
    }

    private static async Task WaitForFileAsync(string path)
    {
        // A Windows container can take over a minute to start while other tests start theirs.
        using var giveUp = new CancellationTokenSource(OperatingSystem.IsWindows() ? TestTimeouts.Default * 4 : TestTimeouts.Default);
        while (!File.Exists(path))
        {
            await Task.Delay(10, giveUp.Token);
        }
    }

    private async Task<ToolResult> RunAsync(string command, ShellMode mode, CancellationToken cancellationToken, IShellSandbox? sandbox = null, int timeoutSeconds = 30, IReadOnlyList<string>? readFolders = null, RefusedPaths? refused = null)
    {
        var shell = ShellInfo.DetectCurrent() ?? new ShellInfo("sh", "/bin/sh", IsPowerShell: false);
        using var background = new BackgroundShells(_time);
        var tool = new ShellTool(shell, sandbox ?? SandboxSupport.Shared, _scratchFolder.Root, background, _time);
        var context = _root.Context.WithShell(mode).WithShellReadFolders(readFolders ?? []).WithRefused(refused ?? RefusedPaths.None);
        var args = TempRoot.Args(new { command, timeout_seconds = timeoutSeconds });
        if (!OperatingSystem.IsWindows())
        {
            return await tool.ExecuteAsync(args, context, cancellationToken);
        }

        await WindowsContainers.WaitAsync(cancellationToken);
        try
        {
            return await tool.ExecuteAsync(args, context, cancellationToken);
        }
        finally
        {
            WindowsContainers.Release();
        }
    }
}

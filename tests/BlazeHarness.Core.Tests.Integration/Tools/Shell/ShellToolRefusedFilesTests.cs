using BlazeHarness.Core.Permissions;
using BlazeHarness.Core.Sandbox;
using BlazeHarness.Core.Tools;
using BlazeHarness.Core.Tools.Shell;
using Microsoft.Extensions.Time.Testing;

namespace BlazeHarness.Core.Tests.Integration.Tools.Shell;

internal sealed class ShellToolRefusedFilesTests : IDisposable
{
    private readonly TempRoot _root = new();
    private readonly Mock<IShellSandbox> _sandbox = IShellSandbox.Mock();
    private readonly BackgroundShells _background = new(TimeProvider.System);
    private readonly ShellTool _sut;
    private readonly Mock<IShellProcess> _process = IShellProcess.Mock();
    private ShellLaunch? _launch;

    public ShellToolRefusedFilesTests()
    {
        _sandbox.StartAsync(Any<ShellLaunch>(), Any<CancellationToken>()).Returns((ShellLaunch launch, CancellationToken token) =>
        {
            _launch = launch;
            _process.Output.Returns(Stream.Null);
            _process.Error.Returns(Stream.Null);
            _process.WaitAsync(Any<CancellationToken>()).Returns(0);
            return Task.FromResult(_process.Object);
        });
        _sut = new ShellTool(new ShellInfo("sh", "/bin/sh", IsPowerShell: false), _sandbox.Object, _root.Root, _background, new FakeTimeProvider());
    }

    public void Dispose()
    {
        _background.Dispose();
        _root.Dispose();
        _process.Dispose();
    }

    [Test]
    public async Task ExecuteAsync_SandboxedWithARefusingRule_StartsTheCommandWithTheRefusedFiles(CancellationToken cancellationToken)
    {
        // Arrange
        var env = _root.Write(Path.Combine("api", ".env"), "x");
        _root.Write("readme.txt", "x");

        // Act
        await RunAsync(ShellMode.Writable, RefuseEnv(), cancellationToken);

        // Assert
        var denied = await Assert.That(_launch!.DeniedPaths).HasSingleItem();
        await Assert.That(denied).IsEqualTo(env);
    }

    [Test]
    public async Task ExecuteAsync_Unconfined_StartsTheCommandWithoutLookingForRefusedFiles(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write(".env", "x");

        // Act
        await RunAsync(ShellMode.Unconfined, RefuseEnv(), cancellationToken);

        // Assert
        await Assert.That(_launch!.DeniedPaths).IsNull();
    }

    [Test]
    public async Task ExecuteAsync_NoRefusingRule_StartsTheCommandWithoutLookingForRefusedFiles(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write(".env", "x");

        // Act
        await RunAsync(ShellMode.Writable, RefusedPaths.None, cancellationToken);

        // Assert
        await Assert.That(_launch!.DeniedPaths).IsNull();
    }

    [Test]
    public async Task ExecuteAsync_TooManyRefusedFiles_ReturnsAnErrorNamingTheRuleWithoutStartingTheCommand(CancellationToken cancellationToken)
    {
        // Arrange
        for (var i = 0; i <= RefusedFiles.MaxPaths; i++)
        {
            _root.Write($"keys/{i}.env", "x");
        }

        var refused = new RefusedPaths([new PermissionRule(RuleTarget.FilePath, PermissionVerdict.Deny, "**/*.env")], _root.Root);

        // Act
        var result = await RunAsync(ShellMode.Writable, refused, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).Contains("**/*.env");
        await Assert.That(_launch).IsNull();
    }

    private RefusedPaths RefuseEnv()
    {
        return new([new PermissionRule(RuleTarget.FilePath, PermissionVerdict.Deny, "**/.env")], _root.Root);
    }

    private async Task<ToolResult> RunAsync(ShellMode mode, RefusedPaths refused, CancellationToken cancellationToken)
    {
        return await _sut.ExecuteAsync(TempRoot.Args(new { command = "true" }), _root.Context.WithShell(mode).WithRefused(refused), cancellationToken);
    }
}

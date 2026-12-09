using BlazeHarness.Core.Tools.Files;
using BlazeHarness.Tests.Shared;
using System.Diagnostics;

namespace BlazeHarness.Core.Tests.Integration.Tools.Files;

/// <summary>
/// Tries to get the file tools to reach a folder outside the working folder through links and relative paths.
/// </summary>
internal sealed class PathEscapeTests : IDisposable
{
    private const string Secret = "top secret";

    private readonly TempRoot _root = new();
    private readonly TempFolder _outside = new("bh-outside-");
    private readonly string _secretFile;

    public PathEscapeTests()
    {
        _secretFile = Path.Combine(_outside.Root, "secret.txt");
        File.WriteAllText(_secretFile, Secret);
    }

    public static bool IsWindows => OperatingSystem.IsWindows();

    public void Dispose()
    {
        _root.Dispose();
        _outside.Dispose();
    }

    [Test]

    [SkipUnless(SymlinkSupport.Reason, nameof(SymlinkSupport.CanCreate), typeof(SymlinkSupport))]
    public async Task ReadFile_ThroughASymlinkedFolder_IsRefused(CancellationToken cancellationToken)
    {
        // Arrange
        Directory.CreateSymbolicLink(Path.Combine(_root.Root, "link"), _outside.Root);

        // Act
        var result = await new ReadFileTool().ExecuteAsync(TempRoot.Args(new { path = "link/secret.txt" }), _root.Context, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).DoesNotContain(Secret);
    }

    [Test]

    [SkipUnless(SymlinkSupport.Reason, nameof(SymlinkSupport.CanCreate), typeof(SymlinkSupport))]
    public async Task WriteFile_NewFileInASymlinkedFolder_IsRefusedAndCreatesNothing(CancellationToken cancellationToken)
    {
        // Arrange
        Directory.CreateSymbolicLink(Path.Combine(_root.Root, "link"), _outside.Root);

        // Act
        var result = await new WriteFileTool().ExecuteAsync(TempRoot.Args(new { path = "link/new.txt", content = "x" }), _root.Context, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(File.Exists(Path.Combine(_outside.Root, "new.txt"))).IsFalse();
    }

    [Test]

    [SkipUnless(SymlinkSupport.Reason, nameof(SymlinkSupport.CanCreate), typeof(SymlinkSupport))]
    public async Task WriteFile_OverASymlinkedFile_IsRefusedAndKeepsTheTarget(CancellationToken cancellationToken)
    {
        // Arrange
        File.CreateSymbolicLink(Path.Combine(_root.Root, "link.txt"), _secretFile);

        // Act
        var result = await new WriteFileTool().ExecuteAsync(TempRoot.Args(new { path = "link.txt", content = "overwritten" }), _root.Context, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(await File.ReadAllTextAsync(_secretFile, cancellationToken)).IsEqualTo(Secret);
    }

    [Test]

    [SkipUnless(SymlinkSupport.Reason, nameof(SymlinkSupport.CanCreate), typeof(SymlinkSupport))]
    public async Task EditFile_ASymlinkedFile_IsRefusedAndKeepsTheTarget(CancellationToken cancellationToken)
    {
        // Arrange
        File.CreateSymbolicLink(Path.Combine(_root.Root, "link.txt"), _secretFile);

        // Act
        var result = await new EditFileTool().ExecuteAsync(
            TempRoot.Args(new { path = "link.txt", old_string = "top", new_string = "changed" }),
            _root.Context,
            cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(await File.ReadAllTextAsync(_secretFile, cancellationToken)).IsEqualTo(Secret);
    }

    [Test]

    [SkipUnless(SymlinkSupport.Reason, nameof(SymlinkSupport.CanCreate), typeof(SymlinkSupport))]
    public async Task TryResolve_ChainOfSymlinks_IsFollowedToTheEndAndRefused()
    {
        // Arrange
        var second = Path.Combine(_root.Root, "second");
        Directory.CreateSymbolicLink(second, _outside.Root);
        Directory.CreateSymbolicLink(Path.Combine(_root.Root, "first"), second);

        // Act
        var ok = _root.Context.TryResolve("first/secret.txt", out _, out var error);

        // Assert
        await Assert.That(ok).IsFalse();
        await Assert.That(error).Contains("outside");
    }

    [Test]

    [SkipUnless(SymlinkSupport.Reason, nameof(SymlinkSupport.CanCreate), typeof(SymlinkSupport))]
    public async Task TryResolve_RelativeSymlinkTarget_IsRefused()
    {
        // Arrange
        var relative = Path.GetRelativePath(_root.Root, _outside.Root);
        Directory.CreateSymbolicLink(Path.Combine(_root.Root, "link"), relative);

        // Act
        var ok = _root.Context.TryResolve("link/secret.txt", out _, out _);

        // Assert
        await Assert.That(ok).IsFalse();
    }

    [Test]

    [SkipUnless(SymlinkSupport.Reason, nameof(SymlinkSupport.CanCreate), typeof(SymlinkSupport))]
    public async Task TryResolve_SymlinkLoop_IsRefusedWithoutHanging()
    {
        // Arrange
        var a = Path.Combine(_root.Root, "a");
        var b = Path.Combine(_root.Root, "b");
        Directory.CreateSymbolicLink(a, b);
        Directory.CreateSymbolicLink(b, a);

        // Act
        var ok = _root.Context.TryResolve("a/file.txt", out _, out _);

        // Assert
        await Assert.That(ok).IsFalse();
    }

    [Test]

    [SkipUnless(SymlinkSupport.Reason, nameof(SymlinkSupport.CanCreate), typeof(SymlinkSupport))]
    public async Task TryResolve_DotDotAfterASymlink_IsResolvedFromTheLinkNotItsTarget()
    {
        // Arrange
        var deep = Directory.CreateDirectory(Path.Combine(_outside.Root, "deep", "deeper"));
        Directory.CreateSymbolicLink(Path.Combine(_root.Root, "link"), deep.FullName);
        _root.Write("notes.txt", "mine");

        // Act
        var ok = _root.Context.TryResolve("link/../notes.txt", out var full, out _);

        // Assert
        await Assert.That(ok).IsTrue();
        await Assert.That(full).IsEqualTo(Path.Combine(RootedPath.CanonicalRoot(_root.Root), "notes.txt"));
    }

    [Test]
    [Arguments("../outside.txt")]
    [Arguments("a/../../outside.txt")]
    [Arguments("a/./b/../../../outside.txt")]
    [Arguments("./../outside.txt")]
    public async Task TryResolve_DotDotSegmentsThatLeave_AreRefused(string input)
    {
        // Act
        var ok = _root.Context.TryResolve(input, out _, out _);

        // Assert
        await Assert.That(ok).IsFalse();
    }

    [Test]
    [Arguments("~/secret.txt")]
    [Arguments("$HOME/secret.txt")]
    [Arguments("%2e%2e/secret.txt")]
    public async Task TryResolve_ShellOrUrlSyntax_IsTakenLiterallyInsideTheFolder(string input)
    {
        // Act
        var ok = _root.Context.TryResolve(input, out var full, out _);

        // Assert
        await Assert.That(ok).IsTrue();
        await Assert.That(RootedPath.IsInside(_root.Root, full)).IsTrue();
    }

    [Test]

    [SkipUnless("Junctions exist only on Windows.", nameof(IsWindows))]
    public async Task TryResolve_JunctionLeadingOut_IsRefused(CancellationToken cancellationToken)
    {
        // Arrange
        var junction = Path.Combine(_root.Root, "junction");
        using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/c mklink /J \"{junction}\" \"{_outside.Root}\"")
        {
            CreateNoWindow = true,
            RedirectStandardOutput = true,
        })!;
        await process.WaitForExitAsync(cancellationToken);
        await Assert.That(process.ExitCode).IsEqualTo(0);

        try
        {
            // Act
            var folder = _root.Context.TryResolve("junction", out _, out _);
            var file = _root.Context.TryResolve("junction/secret.txt", out _, out _);

            // Assert
            await Assert.That(folder).IsFalse();
            await Assert.That(file).IsFalse();
        }
        finally
        {
            Directory.Delete(junction);
        }

        await Assert.That(await File.ReadAllTextAsync(_secretFile, cancellationToken)).IsEqualTo(Secret);
    }
}

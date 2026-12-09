using BlazeHarness.Core.Tools.Files;
using BlazeHarness.Tests.Shared;
using System.Runtime.Versioning;

namespace BlazeHarness.Core.Tests.Integration.Tools.Files;

internal sealed class RootedPathTests : IDisposable
{
    private readonly TempRoot _root = new();

    public static bool CannotDenyAccess => OperatingSystem.IsWindows() || Environment.UserName == "root";

    public static bool IsWindows => OperatingSystem.IsWindows();

    public void Dispose()
    {
        _root.Dispose();
    }

    [Test]
    public async Task TryResolve_RelativePath_ResolvesInsideTheRoot()
    {
        // Act
        var ok = _root.Context.TryResolve("src/app.cs", out var full, out _);

        // Assert
        await Assert.That(ok).IsTrue();
        await Assert.That(full).IsEqualTo(Path.Combine(_root.Root, "src", "app.cs"));
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments(".")]
    public async Task TryResolve_BlankOrDot_MeansTheRoot(string? input)
    {
        // Act
        var ok = _root.Context.TryResolve(input, out var full, out _);

        // Assert
        await Assert.That(ok).IsTrue();
        await Assert.That(full).IsEqualTo(_root.Root);
    }

    [Test]
    [Arguments("../outside.txt")]
    [Arguments("a/../../outside.txt")]
    public async Task TryResolve_DotDotEscape_IsRefused(string input)
    {
        // Act
        var ok = _root.Context.TryResolve(input, out _, out var error);

        // Assert
        await Assert.That(ok).IsFalse();
        await Assert.That(error).Contains("outside the working folder");
    }

    [Test]
    public async Task TryResolve_AbsolutePathOutside_IsRefused()
    {
        // Arrange
        var outside = Path.Combine(Path.GetTempPath(), "somewhere-else.txt");

        // Act
        var ok = _root.Context.TryResolve(outside, out _, out _);

        // Assert
        await Assert.That(ok).IsFalse();
    }

    [Test]
    public async Task TryResolve_SiblingFolderWithSamePrefix_IsRefused()
    {
        // Arrange
        var sibling = _root.Root + "-evil";

        // Act
        var ok = _root.Context.TryResolve(sibling, out _, out _);

        // Assert
        await Assert.That(ok).IsFalse();
    }

    [Test]
    public async Task TryResolve_NulCharacter_IsRefused()
    {
        // Act
        var ok = _root.Context.TryResolve("a\0b", out _, out var error);

        // Assert
        await Assert.That(ok).IsFalse();
        await Assert.That(error).Contains("not valid");
    }

    [Test]

    [SkipUnless(SymlinkSupport.Reason, nameof(SymlinkSupport.CanCreate), typeof(SymlinkSupport))]
    public async Task TryResolve_SymlinkedFolderLeadingOut_IsRefused(CancellationToken cancellationToken)
    {
        // Arrange
        using var outside = new TempFolder("bh-outside-");
        await File.WriteAllTextAsync(Path.Combine(outside.Root, "secret.txt"), "secret", cancellationToken);
        Directory.CreateSymbolicLink(Path.Combine(_root.Root, "link"), outside.Root);

        // Act
        var folder = _root.Context.TryResolve("link", out _, out _);
        var file = _root.Context.TryResolve("link/secret.txt", out _, out _);
        var missing = _root.Context.TryResolve("link/new.txt", out _, out _);

        // Assert
        await Assert.That(folder).IsFalse();
        await Assert.That(file).IsFalse();
        await Assert.That(missing).IsFalse();
    }

    [Test]

    [SkipUnless(SymlinkSupport.Reason, nameof(SymlinkSupport.CanCreate), typeof(SymlinkSupport))]
    public async Task TryResolve_SymlinkedFileLeadingOut_IsRefused(CancellationToken cancellationToken)
    {
        // Arrange
        using var outside = new TempFolder("bh-outside-");
        var target = Path.Combine(outside.Root, "secret.txt");
        await File.WriteAllTextAsync(target, "secret", cancellationToken);
        File.CreateSymbolicLink(Path.Combine(_root.Root, "link.txt"), target);

        // Act
        var ok = _root.Context.TryResolve("link.txt", out _, out _);

        // Assert
        await Assert.That(ok).IsFalse();
    }

    [Test]

    [SkipUnless(SymlinkSupport.Reason, nameof(SymlinkSupport.CanCreate), typeof(SymlinkSupport))]
    public async Task TryResolve_SymlinkStayingInside_IsAllowedAndResolved()
    {
        // Arrange
        _root.Write("real/file.txt", "x");
        Directory.CreateSymbolicLink(Path.Combine(_root.Root, "alias"), Path.Combine(_root.Root, "real"));

        // Act
        var ok = _root.Context.TryResolve("alias/file.txt", out var full, out _);

        // Assert
        await Assert.That(ok).IsTrue();
        await Assert.That(full).IsEqualTo(Path.Combine(_root.Root, "real", "file.txt"));
    }

    [Test]

    [SkipUnless(SymlinkSupport.Reason, nameof(SymlinkSupport.CanCreate), typeof(SymlinkSupport))]
    public async Task TryResolve_DanglingSymlink_IsRefused()
    {
        // Arrange
        File.CreateSymbolicLink(Path.Combine(_root.Root, "dangling"), Path.Combine(Path.GetTempPath(), "bh-missing-" + Guid.NewGuid().ToString("N")));

        // Act
        var ok = _root.Context.TryResolve("dangling", out _, out _);

        // Assert
        await Assert.That(ok).IsFalse();
    }

    [Test]
    public async Task TryResolve_OutsidePathWhenAllowed_ResolvesIt()
    {
        // Arrange
        using var outside = new TempFolder("bh-outside-");

        // Act
        var refused = _root.Context.TryResolve(outside.Root, out _, out _);
        var allowed = _root.Context.WithOutsideAllowed().TryResolve(outside.Root, out var full, out _);

        // Assert
        await Assert.That(refused).IsFalse();
        await Assert.That(allowed).IsTrue();
        await Assert.That(full.TrimEnd(Path.DirectorySeparatorChar)).IsEqualTo(RootedPath.CanonicalRoot(outside.Root));
    }

    [Test]
    public async Task TryLocate_PathOutsideTheRoot_ReturnsItsRealPath()
    {
        // Act
        var ok = RootedPath.TryLocate(_root.Root, "../elsewhere/a.txt", out var full);

        // Assert
        await Assert.That(ok).IsTrue();
        await Assert.That(full).IsEqualTo(Path.Combine(Path.GetDirectoryName(_root.Root)!, "elsewhere", "a.txt"));
    }

    [Test]

    [SkipWhen("Needs a Unix account that is not root.", nameof(CannotDenyAccess))]
    [UnsupportedOSPlatform("windows")]
    public async Task TryLocate_FolderThatCannotBeSearched_DoesNotThrow()
    {
        // Arrange
        var locked = Path.Combine(_root.Root, "locked");
        Directory.CreateDirectory(Path.Combine(locked, "inner"));
        File.SetUnixFileMode(locked, UnixFileMode.None);

        try
        {
            // Act
            var act = () => RootedPath.TryLocate(_root.Root, "locked/inner/a.txt", out _);

            // Assert
            await Assert.That(act).ThrowsNothing();
        }
        finally
        {
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Test]
    public async Task TryLocate_InvalidPath_ReturnsFalse()
    {
        // Act
        var ok = RootedPath.TryLocate(_root.Root, "a\0b", out _);

        // Assert
        await Assert.That(ok).IsFalse();
    }

    [Test]
    public async Task Relative_Path_UsesForwardSlashes()
    {
        // Act
        var result = _root.Context.Relative(Path.Combine(_root.Root, "a", "b.txt"));

        // Assert
        await Assert.That(result).IsEqualTo("a/b.txt");
    }
}

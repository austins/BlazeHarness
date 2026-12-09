using BlazeHarness.Core.Diff;
using BlazeHarness.Core.Permissions;
using BlazeHarness.Core.Tools;
using BlazeHarness.Core.Tools.Files;
using BlazeHarness.Tests.Shared;
using System.Runtime.Versioning;

namespace BlazeHarness.Core.Tests.Integration.Tools.Files;

internal sealed class WriteFileToolTests : IDisposable
{
    private readonly TempRoot _root = new();
    private readonly WriteFileTool _sut = new();

    public static bool IsWindows => OperatingSystem.IsWindows();

    public void Dispose()
    {
        _root.Dispose();
    }

    [Test]
    public async Task ExecuteAsync_NewFileInNewFolders_CreatesIt()
    {
        // Act
        var result = await RunAsync(new { path = "a/b/new.txt", content = "hello\nworld\n" });

        // Assert
        await Assert.That(result).IsEqualTo(ToolResult.Ok("Created a/b/new.txt (2 lines, 12 bytes)."));
        await Assert.That(_root.Read("a/b/new.txt")).IsEqualTo("hello\nworld\n");
    }

    [Test]
    public async Task ExecuteAsync_ExistingFile_ReplacesItAndLeavesNoTemporaryFile()
    {
        // Arrange
        _root.Write("a.txt", "old content that is longer");

        // Act
        var result = await RunAsync(new { path = "a.txt", content = "new" });

        // Assert
        await Assert.That(result.Output).StartsWith("Replaced a.txt");
        await Assert.That(_root.Read("a.txt")).IsEqualTo("new");
        await Assert.That(Directory.GetFileSystemEntries(_root.Root)).HasSingleItem();
    }

    [Test]
    public async Task ExecuteAsync_ExistingCrlfFileAndLfContent_KeepsCrlf()
    {
        // Arrange
        _root.Write("win.txt", "one\r\ntwo\r\n");

        // Act
        await RunAsync(new { path = "win.txt", content = "a\nb\nc\n" });

        // Assert
        await Assert.That(_root.Read("win.txt")).IsEqualTo("a\r\nb\r\nc\r\n");
    }

    [Test]
    public async Task ExecuteAsync_ExistingLfFileAndCrlfContent_WritesTheContentAsGiven()
    {
        // Arrange
        _root.Write("unix.txt", "one\ntwo\n");

        // Act
        await RunAsync(new { path = "unix.txt", content = "a\r\nb\r\n" });

        // Assert
        await Assert.That(_root.Read("unix.txt")).IsEqualTo("a\r\nb\r\n");
    }

    [Test]
    public async Task ExecuteAsync_NewFile_UsesTheLineEndingsGiven()
    {
        // Act
        await RunAsync(new { path = "new.txt", content = "a\nb\n" });

        // Assert
        await Assert.That(_root.Read("new.txt")).IsEqualTo("a\nb\n");
    }

    [Test]
    public async Task ExecuteAsync_ExistingFileWithBom_KeepsTheBom(CancellationToken cancellationToken)
    {
        // Arrange
        await File.WriteAllBytesAsync(Path.Combine(_root.Root, "bom.txt"), [0xEF, 0xBB, 0xBF, (byte)'a'], cancellationToken);

        // Act
        await RunAsync(new { path = "bom.txt", content = "b" });

        // Assert
        byte[] expected = [0xEF, 0xBB, 0xBF, (byte)'b'];
        await Assert.That(await File.ReadAllBytesAsync(Path.Combine(_root.Root, "bom.txt"), cancellationToken)).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    [Test]

    [SkipWhen("Unix file modes only.", nameof(IsWindows))]
    [UnsupportedOSPlatform("windows")]
    public async Task ExecuteAsync_ExistingExecutable_KeepsItsPermissions()
    {
        // Arrange
        var path = _root.Write("run.sh", "#!/bin/sh\n");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        // Act
        await RunAsync(new { path = "run.sh", content = "#!/bin/sh\necho hi\n" });

        // Assert
        await Assert.That(File.GetUnixFileMode(path)).HasFlag(UnixFileMode.UserExecute);
    }

    [Test]
    public async Task ExecuteAsync_EmptyContent_CreatesAnEmptyFile()
    {
        // Act
        var result = await RunAsync(new { path = "empty.txt", content = string.Empty });

        // Assert
        await Assert.That(result.Output).Contains("0 lines, 0 bytes");
        await Assert.That(_root.Read("empty.txt")).IsEmpty();
    }

    [Test]
    [Arguments("../escape.txt")]
    [Arguments("/etc/blazeharness-test.txt")]
    public async Task ExecuteAsync_OutsideTheFolder_IsRefusedAndWritesNothing(string path)
    {
        // Act
        var result = await RunAsync(new { path, content = "x" });

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(File.Exists(Path.GetFullPath(Path.Combine(_root.Root, path)))).IsFalse();
    }

    [Test]
    public async Task ExecuteAsync_PathIsAFolder_IsAnError()
    {
        // Arrange
        Directory.CreateDirectory(Path.Combine(_root.Root, "dir"));

        // Act
        var result = await RunAsync(new { path = "dir", content = "x" });

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Output).Contains("is a folder");
    }

    [Test]
    public async Task ExecuteAsync_MissingContent_ThrowsAnArgumentError()
    {
        // Act
        var act = async () => { await RunAsync(new { path = "a.txt" }); };

        // Assert
        await Assert.That(act).Throws<ToolArgumentException>();
    }

    [Test]
    public async Task PreviewChange_ExistingFile_ComparesItWithTheNewContentWithoutWriting()
    {
        // Arrange
        _root.Write("notes.txt", "first\r\nsecond\r\nthird");

        // Act
        var lines = Preview(new { path = "notes.txt", content = "first\nchanged\nthird" });

        // Assert
        await Assert.That(lines).IsEquivalentTo(
            [
                new DiffLine(DiffKind.Same, "first"),
                new DiffLine(DiffKind.Removed, "second"),
                new DiffLine(DiffKind.Added, "changed"),
                new DiffLine(DiffKind.Same, "third"),
            ],
            CollectionOrdering.Matching);
        await Assert.That(_root.Read("notes.txt")).IsEqualTo("first\r\nsecond\r\nthird");
    }

    [Test]
    public async Task PreviewChange_NewFile_ShowsEveryLineAsAdded()
    {
        // Act
        var lines = Preview(new { path = "sub/new.txt", content = "one\ntwo" });

        // Assert
        await Assert.That(lines).IsEquivalentTo([new DiffLine(DiffKind.Added, "one"), new DiffLine(DiffKind.Added, "two")], CollectionOrdering.Matching);
        await Assert.That(File.Exists(Path.Combine(_root.Root, "sub", "new.txt"))).IsFalse();
    }

    [Test]
    public async Task PreviewChange_BinaryFile_HasNoPreview()
    {
        // Arrange
        _root.Write("data.bin", [1, 0, 2, 0]);

        // Act
        var lines = Preview(new { path = "data.bin", content = "text" });

        // Assert
        await Assert.That(lines).IsNull();
    }

    [Test]
    public async Task PreviewChange_ProtectedFile_HasNoPreview()
    {
        // Arrange
        var secret = _root.Write("secret.txt", "private");
        var context = _root.Context.WithSensitive(new SensitivePaths([secret]));

        // Act
        var lines = ((IPreviewsChange)_sut).PreviewChange(TempRoot.Args(new { path = "secret.txt", content = "x" }), context);

        // Assert
        await Assert.That(lines).IsNull();
    }

    [Test]
    public async Task PreviewChange_ContentOverTheLimit_HasNoPreview()
    {
        // Act
        var lines = Preview(new { path = "big.txt", content = new string('x', WriteFileTool.MaxPreviewCharacters + 1) });

        // Assert
        await Assert.That(lines).IsNull();
    }

    private IReadOnlyList<DiffLine>? Preview(object args)
    {
        return ((IPreviewsChange)_sut).PreviewChange(TempRoot.Args(args), _root.Context);
    }

    private Task<ToolResult> RunAsync(object args)
    {
        return _sut.ExecuteAsync(TempRoot.Args(args), _root.Context, TestContext.Current!.Execution.CancellationToken);
    }
}

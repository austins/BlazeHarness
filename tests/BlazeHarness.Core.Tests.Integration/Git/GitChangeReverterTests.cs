using BlazeHarness.Core.Git;
using BlazeHarness.Tests.Shared;
using System.Runtime.Versioning;

namespace BlazeHarness.Core.Tests.Integration.Git;

internal sealed class GitChangeReverterTests : IDisposable
{
    private const string Reason = "git is not installed.";
    private const string SymlinkReason = "git is not installed, or symbolic links can't be created here.";

    private readonly TempFolder _folder = new("bh-git-revert-");
    private readonly GitChangeReverter _sut = new(TimeProvider.System);
    private readonly GitChangesReader _reader = new(TimeProvider.System);

    public static bool CanUseUnixMode => TestGit.IsAvailable && !OperatingSystem.IsWindows();

    public static bool CanUseSymlinks => TestGit.IsAvailable && SymlinkSupport.CanCreate;

    public void Dispose()
    {
        _folder.Dispose();
    }

    [Test]
    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task RevertFileAsync_UntrackedFile_DeletesIt(CancellationToken cancellationToken)
    {
        // Arrange
        await TestGit.InitAsync(_folder.Root);
        await WriteAsync("new.txt", "x\n", cancellationToken);
        var (status, file) = await StatusOfAsync("new.txt", cancellationToken);

        // Act
        var result = await _sut.RevertFileAsync(status.Root, GitChangeScope.All, file, cancellationToken).Bounded();

        // Assert
        await Assert.That(result).IsEqualTo(GitRevertResult.Reverted);
        await Assert.That(File.Exists(_folder.Combine("new.txt"))).IsFalse();
    }

    [Test]
    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task RevertFileAsync_UntrackedFileAlreadyGone_ReturnsChanged(CancellationToken cancellationToken)
    {
        // Arrange
        await TestGit.InitAsync(_folder.Root);
        await WriteAsync("new.txt", "x\n", cancellationToken);
        var (status, file) = await StatusOfAsync("new.txt", cancellationToken);
        File.Delete(_folder.Combine("new.txt"));

        // Act
        var result = await _sut.RevertFileAsync(status.Root, GitChangeScope.All, file, cancellationToken).Bounded();

        // Assert
        await Assert.That(result).IsEqualTo(GitRevertResult.Changed);
    }

    [Test]
    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    [Arguments(GitChangeScope.All)]
    [Arguments(GitChangeScope.Unstaged)]
    public async Task RevertFileAsync_ModifiedFile_RestoresIt(GitChangeScope scope, CancellationToken cancellationToken)
    {
        // Arrange
        await TestGit.InitAsync(_folder.Root);
        await WriteAsync("a.txt", "one\nTWO\nthree\n", cancellationToken);
        var (status, file) = await StatusOfAsync("a.txt", cancellationToken, scope);

        // Act
        var result = await _sut.RevertFileAsync(status.Root, scope, file, cancellationToken).Bounded();

        // Assert
        await Assert.That(result).IsEqualTo(GitRevertResult.Reverted);
        await Assert.That(await ReadAsync("a.txt", cancellationToken)).IsEqualTo("one\ntwo\nthree\n");
        await Assert.That((await StatusAsync(GitChangeScope.All, cancellationToken)).Files).IsEmpty();
    }

    [Test]
    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task RevertFileAsync_PartlyStagedFileInAllScope_EndsIdenticalToHead(CancellationToken cancellationToken)
    {
        // Arrange
        await TestGit.InitAsync(_folder.Root);
        await WriteAsync("a.txt", "one\nTWO\nthree\n", cancellationToken);
        await TestGit.RunAsync(_folder.Root, "add", "a.txt");
        await WriteAsync("a.txt", "one\nTWO\nTHREE\nfour\n", cancellationToken);
        var (status, file) = await StatusOfAsync("a.txt", cancellationToken);

        // Act
        var result = await _sut.RevertFileAsync(status.Root, GitChangeScope.All, file, cancellationToken).Bounded();

        // Assert
        await Assert.That(result).IsEqualTo(GitRevertResult.Reverted);
        await Assert.That(await ReadAsync("a.txt", cancellationToken)).IsEqualTo("one\ntwo\nthree\n");
        await Assert.That((await StatusAsync(GitChangeScope.All, cancellationToken)).Files).IsEmpty();
    }

    [Test]
    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task RevertFileAsync_UnstagedScopeOfPartlyStagedFile_KeepsTheStagedVersion(CancellationToken cancellationToken)
    {
        // Arrange
        await TestGit.InitAsync(_folder.Root);
        await WriteAsync("a.txt", "one\nTWO\nthree\n", cancellationToken);
        await TestGit.RunAsync(_folder.Root, "add", "a.txt");
        await WriteAsync("a.txt", "one\nTWO\nTHREE\n", cancellationToken);
        var (status, file) = await StatusOfAsync("a.txt", cancellationToken, GitChangeScope.Unstaged);

        // Act
        var result = await _sut.RevertFileAsync(status.Root, GitChangeScope.Unstaged, file, cancellationToken).Bounded();

        // Assert
        await Assert.That(result).IsEqualTo(GitRevertResult.Reverted);
        await Assert.That(await ReadAsync("a.txt", cancellationToken)).IsEqualTo("one\nTWO\nthree\n");
        await Assert.That((await StatusAsync(GitChangeScope.Unstaged, cancellationToken)).Files).IsEmpty();
        await Assert.That((await StatusAsync(GitChangeScope.Staged, cancellationToken)).Files).HasSingleItem();
    }

    [Test]
    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task RevertFileAsync_DeletedFile_RestoresIt(CancellationToken cancellationToken)
    {
        // Arrange
        await TestGit.InitAsync(_folder.Root);
        File.Delete(_folder.Combine("a.txt"));
        var (status, file) = await StatusOfAsync("a.txt", cancellationToken);

        // Act
        var result = await _sut.RevertFileAsync(status.Root, GitChangeScope.All, file, cancellationToken).Bounded();

        // Assert
        await Assert.That(result).IsEqualTo(GitRevertResult.Reverted);
        await Assert.That(await ReadAsync("a.txt", cancellationToken)).IsEqualTo("one\ntwo\nthree\n");
    }

    [Test]
    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task RevertFileAsync_StagedNewFileInAllScope_RemovesIt(CancellationToken cancellationToken)
    {
        // Arrange
        await TestGit.InitAsync(_folder.Root);
        await WriteAsync("new.txt", "x\n", cancellationToken);
        await TestGit.RunAsync(_folder.Root, "add", "new.txt");
        var (status, file) = await StatusOfAsync("new.txt", cancellationToken);

        // Act
        var result = await _sut.RevertFileAsync(status.Root, GitChangeScope.All, file, cancellationToken).Bounded();

        // Assert
        await Assert.That(result).IsEqualTo(GitRevertResult.Reverted);
        await Assert.That(File.Exists(_folder.Combine("new.txt"))).IsFalse();
        await Assert.That((await StatusAsync(GitChangeScope.All, cancellationToken)).Files).IsEmpty();
    }

    [Test]
    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task RevertFileAsync_StagedNewFileInRepositoryWithoutCommits_RemovesIt(CancellationToken cancellationToken)
    {
        // Arrange
        await TestGit.InitEmptyAsync(_folder.Root);
        await WriteAsync("new.txt", "x\n", cancellationToken);
        await TestGit.RunAsync(_folder.Root, "add", "new.txt");
        var (status, file) = await StatusOfAsync("new.txt", cancellationToken);

        // Act
        var result = await _sut.RevertFileAsync(status.Root, GitChangeScope.All, file, cancellationToken).Bounded();

        // Assert
        await Assert.That(result).IsEqualTo(GitRevertResult.Reverted);
        await Assert.That(File.Exists(_folder.Combine("new.txt"))).IsFalse();
    }

    [Test]
    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task RevertFileAsync_StagedScope_IsNotAllowed(CancellationToken cancellationToken)
    {
        // Arrange
        await TestGit.InitAsync(_folder.Root);
        await WriteAsync("a.txt", "one\nTWO\nthree\n", cancellationToken);
        await TestGit.RunAsync(_folder.Root, "add", "a.txt");
        var (status, file) = await StatusOfAsync("a.txt", cancellationToken, GitChangeScope.Staged);

        // Act
        var result = await _sut.RevertFileAsync(status.Root, GitChangeScope.Staged, file, cancellationToken).Bounded();

        // Assert
        await Assert.That(result).IsEqualTo(GitRevertResult.NotAllowed);
        await Assert.That(await ReadAsync("a.txt", cancellationToken)).IsEqualTo("one\nTWO\nthree\n");
    }

    [Test]
    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task RevertFileAsync_ConflictedFile_IsNotAllowed(CancellationToken cancellationToken)
    {
        // Arrange
        await TestGit.InitAsync(_folder.Root);
        await WriteAsync("a.txt", "one\nTWO\nthree\n", cancellationToken);
        var file = new GitChangedFile("a.txt", GitChangeKind.Conflicted, true, true, null, null, false, string.Empty);

        // Act
        var result = await _sut.RevertFileAsync(_folder.Root, GitChangeScope.All, file, cancellationToken).Bounded();

        // Assert
        await Assert.That(result).IsEqualTo(GitRevertResult.NotAllowed);
        await Assert.That(await ReadAsync("a.txt", cancellationToken)).IsEqualTo("one\nTWO\nthree\n");
    }

    [Test]
    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    [Arguments("../outside.txt")]
    [Arguments("sub/../../outside.txt")]
    [Arguments("")]
    [Arguments("sub//x.txt")]
    public async Task RevertFileAsync_PathEscapingTheRoot_IsNotAllowed(string path, CancellationToken cancellationToken)
    {
        // Arrange
        using var outside = new TempFolder("bh-git-outside-");
        var repo = _folder.CreateDirectory("repo");
        await TestGit.InitAsync(repo);
        var target = outside.Combine("outside.txt");
        await File.WriteAllTextAsync(target, "keep\n", cancellationToken);
        var file = new GitChangedFile(path, GitChangeKind.Untracked, false, true, null, null, false, string.Empty);
        var absolute = new GitChangedFile(target, GitChangeKind.Untracked, false, true, null, null, false, string.Empty);

        // Act
        var result = await _sut.RevertFileAsync(repo, GitChangeScope.All, file, cancellationToken).Bounded();
        var absoluteResult = await _sut.RevertFileAsync(repo, GitChangeScope.All, absolute, cancellationToken).Bounded();

        // Assert
        await Assert.That(result).IsEqualTo(GitRevertResult.NotAllowed);
        await Assert.That(absoluteResult).IsEqualTo(GitRevertResult.NotAllowed);
        await Assert.That(File.Exists(target)).IsTrue();
    }

    [Test]
    [SkipUnless(SymlinkReason, nameof(CanUseSymlinks))]
    public async Task RevertFileAsync_FileBehindASymlinkedFolder_IsNotAllowed(CancellationToken cancellationToken)
    {
        // Arrange
        using var outside = new TempFolder("bh-git-outside-");
        var repo = _folder.CreateDirectory("repo");
        await TestGit.InitAsync(repo);
        await File.WriteAllTextAsync(outside.Combine("victim.txt"), "keep\n", cancellationToken);
        Directory.CreateSymbolicLink(Path.Combine(repo, "link"), outside.Root);
        var file = new GitChangedFile("link/victim.txt", GitChangeKind.Untracked, false, true, null, null, false, string.Empty);

        // Act
        var result = await _sut.RevertFileAsync(repo, GitChangeScope.All, file, cancellationToken).Bounded();

        // Assert
        await Assert.That(result).IsEqualTo(GitRevertResult.NotAllowed);
        await Assert.That(File.Exists(outside.Combine("victim.txt"))).IsTrue();
    }

    [Test]
    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task RevertFileAsync_ConfiguredSmudgeFilter_DoesNotExecuteHelpers(CancellationToken cancellationToken)
    {
        // Arrange
        await TestGit.InitAsync(_folder.Root);
        await WriteAsync(".gitattributes", "*.txt filter=external\n", cancellationToken);
        await TestGit.RunAsync(_folder.Root, "config", "filter.external.smudge", "echo helper-ran > helper.txt; cat");
        await TestGit.RunAsync(_folder.Root, "config", "filter.external.required", "true");
        await WriteAsync("a.txt", "changed contents\n", cancellationToken);
        var (status, file) = await StatusOfAsync("a.txt", cancellationToken);

        // Act
        var result = await _sut.RevertFileAsync(status.Root, GitChangeScope.All, file, cancellationToken).Bounded();

        // Assert
        await Assert.That(result).IsEqualTo(GitRevertResult.Reverted);
        await Assert.That(await ReadAsync("a.txt", cancellationToken)).IsEqualTo("one\ntwo\nthree\n");
        await Assert.That(File.Exists(_folder.Combine("helper.txt"))).IsFalse();
    }

    [Test]
    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task RevertHunkAsync_TwoHunks_RestoresOnlyTheChosenOne(CancellationToken cancellationToken)
    {
        // Arrange
        await CommitLinesAsync("\n", cancellationToken);
        await WriteAsync("a.txt", Edited("\n", [3, 27]), cancellationToken);
        var (status, file, diff) = await DiffOfAsync("a.txt", cancellationToken);

        // Act
        var result = await _sut.RevertHunkAsync(status.Root, GitChangeScope.All, file, diff.Hunks[0], cancellationToken).Bounded();

        // Assert
        await Assert.That(diff.Hunks).Count().IsEqualTo(2);
        await Assert.That(result).IsEqualTo(GitRevertResult.Reverted);
        await Assert.That(await ReadAsync("a.txt", cancellationToken)).IsEqualTo(Edited("\n", [27]));
    }

    [Test]
    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task RevertHunkAsync_OneChangeOfAWholeFileHunk_RestoresOnlyThatChange(CancellationToken cancellationToken)
    {
        // Arrange
        await CommitLinesAsync("\n", cancellationToken);
        await WriteAsync("a.txt", Edited("\n", [3, 27]), cancellationToken);
        var (status, file, diff) = await DiffOfAsync("a.txt", cancellationToken, contextLines: GitChangesReader.WholeFileContext);
        var changes = diff.Hunks.Single().SplitChanges();

        // Act
        var result = await _sut.RevertHunkAsync(status.Root, GitChangeScope.All, file, changes[1].Change, cancellationToken).Bounded();

        // Assert
        await Assert.That(changes).Count().IsEqualTo(2);
        await Assert.That(result).IsEqualTo(GitRevertResult.Reverted);
        await Assert.That(await ReadAsync("a.txt", cancellationToken)).IsEqualTo(Edited("\n", [3]));
    }

    [Test]
    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task RevertHunkAsync_UnstagedScope_RestoresTheChosenHunk(CancellationToken cancellationToken)
    {
        // Arrange
        await CommitLinesAsync("\n", cancellationToken);
        await WriteAsync("a.txt", Edited("\n", [3, 27]), cancellationToken);
        var (status, file, diff) = await DiffOfAsync("a.txt", cancellationToken, GitChangeScope.Unstaged);

        // Act
        var result = await _sut.RevertHunkAsync(status.Root, GitChangeScope.Unstaged, file, diff.Hunks[1], cancellationToken).Bounded();

        // Assert
        await Assert.That(result).IsEqualTo(GitRevertResult.Reverted);
        await Assert.That(await ReadAsync("a.txt", cancellationToken)).IsEqualTo(Edited("\n", [3]));
    }

    [Test]
    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task RevertHunkAsync_FileWithCrLfLines_KeepsCrLf(CancellationToken cancellationToken)
    {
        // Arrange
        await CommitLinesAsync("\r\n", cancellationToken);
        await WriteAsync("a.txt", Edited("\r\n", [3, 27]), cancellationToken);
        var (status, file, diff) = await DiffOfAsync("a.txt", cancellationToken);

        // Act
        var result = await _sut.RevertHunkAsync(status.Root, GitChangeScope.All, file, diff.Hunks[0], cancellationToken).Bounded();

        // Assert
        await Assert.That(result).IsEqualTo(GitRevertResult.Reverted);
        await Assert.That(await ReadAsync("a.txt", cancellationToken)).IsEqualTo(Edited("\r\n", [27]));
    }

    [Test]
    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task RevertHunkAsync_FileWithoutFinalNewline_KeepsItWithout(CancellationToken cancellationToken)
    {
        // Arrange
        await CommitLinesAsync("\n", cancellationToken, finalNewline: false);
        await WriteAsync("a.txt", Edited("\n", [3, 30], finalNewline: false), cancellationToken);
        var (status, file, diff) = await DiffOfAsync("a.txt", cancellationToken);

        // Act
        var first = await _sut.RevertHunkAsync(status.Root, GitChangeScope.All, file, diff.Hunks[0], cancellationToken).Bounded();
        var afterFirst = await ReadAsync("a.txt", cancellationToken);
        var (_, _, second) = await DiffOfAsync("a.txt", cancellationToken);
        var last = await _sut.RevertHunkAsync(status.Root, GitChangeScope.All, file, second.Hunks.Single(), cancellationToken).Bounded();

        // Assert
        await Assert.That(first).IsEqualTo(GitRevertResult.Reverted);
        await Assert.That(afterFirst).IsEqualTo(Edited("\n", [30], finalNewline: false));
        await Assert.That(last).IsEqualTo(GitRevertResult.Reverted);
        await Assert.That(await ReadAsync("a.txt", cancellationToken)).IsEqualTo(Lines("\n", finalNewline: false));
        await Assert.That((await StatusAsync(GitChangeScope.All, cancellationToken)).Files).IsEmpty();
    }

    [Test]
    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task RevertHunkAsync_FileChangedSinceTheDiff_ReturnsChangedAndLeavesItAlone(CancellationToken cancellationToken)
    {
        // Arrange
        await CommitLinesAsync("\n", cancellationToken);
        await WriteAsync("a.txt", Edited("\n", [3, 27]), cancellationToken);
        var (status, file, diff) = await DiffOfAsync("a.txt", cancellationToken);
        var changedSince = Edited("\n", [3, 27]).Replace("line3 changed", "someone else was here", StringComparison.Ordinal);
        await WriteAsync("a.txt", changedSince, cancellationToken);

        // Act
        var result = await _sut.RevertHunkAsync(status.Root, GitChangeScope.All, file, diff.Hunks[0], cancellationToken).Bounded();

        // Assert
        await Assert.That(result).IsEqualTo(GitRevertResult.Changed);
        await Assert.That(await ReadAsync("a.txt", cancellationToken)).IsEqualTo(changedSince);
    }

    [Test]
    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task RevertHunkAsync_FileShorterThanTheDiff_ReturnsChanged(CancellationToken cancellationToken)
    {
        // Arrange
        await CommitLinesAsync("\n", cancellationToken);
        await WriteAsync("a.txt", Edited("\n", [27]), cancellationToken);
        var (status, file, diff) = await DiffOfAsync("a.txt", cancellationToken);
        await WriteAsync("a.txt", "line1\n", cancellationToken);

        // Act
        var result = await _sut.RevertHunkAsync(status.Root, GitChangeScope.All, file, diff.Hunks.Single(), cancellationToken).Bounded();

        // Assert
        await Assert.That(result).IsEqualTo(GitRevertResult.Changed);
        await Assert.That(await ReadAsync("a.txt", cancellationToken)).IsEqualTo("line1\n");
    }

    [Test]
    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task RevertHunkAsync_PureRemovalWithoutContext_PutsTheLinesBack(CancellationToken cancellationToken)
    {
        // Arrange
        await TestGit.InitAsync(_folder.Root);
        await WriteAsync("a.txt", "one\nthree\n", cancellationToken);
        var (status, file, diff) = await DiffOfAsync("a.txt", cancellationToken, contextLines: 0);

        // Act
        var result = await _sut.RevertHunkAsync(status.Root, GitChangeScope.All, file, diff.Hunks.Single(), cancellationToken).Bounded();

        // Assert
        await Assert.That(diff.Hunks.Single().Header).StartsWith("@@ -2 +1,0 @@");
        await Assert.That(result).IsEqualTo(GitRevertResult.Reverted);
        await Assert.That(await ReadAsync("a.txt", cancellationToken)).IsEqualTo("one\ntwo\nthree\n");
    }

    [Test]
    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task RevertHunkAsync_PureRemovalAtTheStart_PutsTheLinesBack(CancellationToken cancellationToken)
    {
        // Arrange
        await TestGit.InitAsync(_folder.Root);
        await WriteAsync("a.txt", "two\nthree\n", cancellationToken);
        var (status, file, diff) = await DiffOfAsync("a.txt", cancellationToken, contextLines: 0);

        // Act
        var result = await _sut.RevertHunkAsync(status.Root, GitChangeScope.All, file, diff.Hunks.Single(), cancellationToken).Bounded();

        // Assert
        await Assert.That(result).IsEqualTo(GitRevertResult.Reverted);
        await Assert.That(await ReadAsync("a.txt", cancellationToken)).IsEqualTo("one\ntwo\nthree\n");
    }

    [Test]
    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task RevertHunkAsync_PureAdditionWithoutContext_RemovesTheLines(CancellationToken cancellationToken)
    {
        // Arrange
        await TestGit.InitAsync(_folder.Root);
        await WriteAsync("a.txt", "one\nnew1\nnew2\ntwo\nthree\n", cancellationToken);
        var (status, file, diff) = await DiffOfAsync("a.txt", cancellationToken, contextLines: 0);

        // Act
        var result = await _sut.RevertHunkAsync(status.Root, GitChangeScope.All, file, diff.Hunks.Single(), cancellationToken).Bounded();

        // Assert
        await Assert.That(result).IsEqualTo(GitRevertResult.Reverted);
        await Assert.That(await ReadAsync("a.txt", cancellationToken)).IsEqualTo("one\ntwo\nthree\n");
    }

    [Test]
    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task RevertHunkAsync_AddedFileHunk_EmptiesTheFile(CancellationToken cancellationToken)
    {
        // Arrange
        await TestGit.InitAsync(_folder.Root);
        await WriteAsync("new.txt", "x\ny\n", cancellationToken);
        await TestGit.RunAsync(_folder.Root, "add", "new.txt");
        var (status, file, diff) = await DiffOfAsync("new.txt", cancellationToken);

        // Act
        var result = await _sut.RevertHunkAsync(status.Root, GitChangeScope.All, file, diff.Hunks.Single(), cancellationToken).Bounded();

        // Assert
        await Assert.That(file.Kind).IsEqualTo(GitChangeKind.Added);
        await Assert.That(result).IsEqualTo(GitRevertResult.Reverted);
        await Assert.That(await ReadAsync("new.txt", cancellationToken)).IsEmpty();
    }

    [UnsupportedOSPlatform("windows")]
    [Test]
    [SkipUnless("Needs git and a file system with Unix file modes.", nameof(CanUseUnixMode), typeof(GitChangeReverterTests))]
    public async Task RevertHunkAsync_ExecutableFile_KeepsItsMode(CancellationToken cancellationToken)
    {
        // Arrange
        await TestGit.InitAsync(_folder.Root);
        await WriteAsync("a.txt", "one\nTWO\nthree\n", cancellationToken);
        File.SetUnixFileMode(_folder.Combine("a.txt"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var (status, file, diff) = await DiffOfAsync("a.txt", cancellationToken);

        // Act
        var result = await _sut.RevertHunkAsync(status.Root, GitChangeScope.All, file, diff.Hunks.Single(), cancellationToken).Bounded();

        // Assert
        await Assert.That(result).IsEqualTo(GitRevertResult.Reverted);
        await Assert.That(File.GetUnixFileMode(_folder.Combine("a.txt"))).HasFlag(UnixFileMode.UserExecute);
        await Assert.That(Directory.GetFiles(_folder.Root, "*.tmp")).IsEmpty();
    }

    [Test]
    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task RevertHunkAsync_StagedScope_IsNotAllowed(CancellationToken cancellationToken)
    {
        // Arrange
        await TestGit.InitAsync(_folder.Root);
        await WriteAsync("a.txt", "one\nTWO\nthree\n", cancellationToken);
        await TestGit.RunAsync(_folder.Root, "add", "a.txt");
        var (status, file, diff) = await DiffOfAsync("a.txt", cancellationToken, GitChangeScope.Staged);

        // Act
        var result = await _sut.RevertHunkAsync(status.Root, GitChangeScope.Staged, file, diff.Hunks.Single(), cancellationToken).Bounded();

        // Assert
        await Assert.That(result).IsEqualTo(GitRevertResult.NotAllowed);
        await Assert.That(await ReadAsync("a.txt", cancellationToken)).IsEqualTo("one\nTWO\nthree\n");
    }

    [Test]
    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task RevertHunkAsync_UntrackedFile_IsNotAllowed(CancellationToken cancellationToken)
    {
        // Arrange
        await TestGit.InitAsync(_folder.Root);
        await WriteAsync("new.txt", "x\n", cancellationToken);
        var (status, file, diff) = await DiffOfAsync("new.txt", cancellationToken);

        // Act
        var result = await _sut.RevertHunkAsync(status.Root, GitChangeScope.All, file, diff.Hunks.Single(), cancellationToken).Bounded();

        // Assert
        await Assert.That(result).IsEqualTo(GitRevertResult.NotAllowed);
        await Assert.That(await ReadAsync("new.txt", cancellationToken)).IsEqualTo("x\n");
    }

    [Test]
    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task RevertHunkAsync_PathEscapingTheRoot_IsNotAllowed(CancellationToken cancellationToken)
    {
        // Arrange
        using var outside = new TempFolder("bh-git-outside-");
        var repo = _folder.CreateDirectory("repo");
        await TestGit.InitAsync(repo);
        await File.WriteAllTextAsync(outside.Combine("outside.txt"), "x\n", cancellationToken);
        var file = new GitChangedFile("../" + Path.GetFileName(outside.Root) + "/outside.txt", GitChangeKind.Modified, false, true, 1, 1, false, string.Empty);
        var hunk = new GitDiffHunk("@@ -1 +1 @@", [new GitDiffLine(Core.Diff.DiffKind.Removed, 1, null, "y"), new GitDiffLine(Core.Diff.DiffKind.Added, null, 1, "x")]);

        // Act
        var result = await _sut.RevertHunkAsync(repo, GitChangeScope.All, file, hunk, cancellationToken).Bounded();

        // Assert
        await Assert.That(result).IsEqualTo(GitRevertResult.NotAllowed);
        await Assert.That(await File.ReadAllTextAsync(outside.Combine("outside.txt"), cancellationToken)).IsEqualTo("x\n");
    }

    [Test]
    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task RevertHunkAsync_HunkWhoseCountsDoNotMatchItsLines_IsNotAllowed(CancellationToken cancellationToken)
    {
        // Arrange
        await TestGit.InitAsync(_folder.Root);
        await WriteAsync("a.txt", "one\nTWO\nthree\n", cancellationToken);
        var (status, file, _) = await DiffOfAsync("a.txt", cancellationToken);
        var hunk = new GitDiffHunk("@@ -1,9 +1,9 @@", [new GitDiffLine(Core.Diff.DiffKind.Same, 1, 1, "one")]);

        // Act
        var result = await _sut.RevertHunkAsync(status.Root, GitChangeScope.All, file, hunk, cancellationToken).Bounded();

        // Assert
        await Assert.That(result).IsEqualTo(GitRevertResult.NotAllowed);
    }

    private static string Lines(string ending, bool finalNewline = true)
    {
        var text = string.Join(ending, Enumerable.Range(1, 30).Select(i => $"line{i}"));
        return finalNewline ? text + ending : text;
    }

    private static string Edited(string ending, int[] lineNumbers, bool finalNewline = true)
    {
        var text = string.Join(ending, Enumerable.Range(1, 30).Select(i => lineNumbers.Contains(i) ? $"line{i} changed" : $"line{i}"));
        return finalNewline ? text + ending : text;
    }

    private async Task CommitLinesAsync(string ending, CancellationToken cancellationToken, bool finalNewline = true)
    {
        await TestGit.InitEmptyAsync(_folder.Root);
        await WriteAsync("a.txt", Lines(ending, finalNewline), cancellationToken);
        await TestGit.RunAsync(_folder.Root, "add", "-A");
        await TestGit.RunAsync(_folder.Root, "commit", "-q", "-m", "lines");
    }

    private Task WriteAsync(string path, string content, CancellationToken cancellationToken)
    {
        return File.WriteAllTextAsync(_folder.Combine(path), content, cancellationToken);
    }

    private async Task<string> ReadAsync(string path, CancellationToken cancellationToken)
    {
        return await File.ReadAllTextAsync(_folder.Combine(path), cancellationToken);
    }

    private async Task<GitStatus> StatusAsync(GitChangeScope scope, CancellationToken cancellationToken)
    {
        return (await _reader.GetStatusAsync(_folder.Root, scope, cancellationToken).Bounded())!;
    }

    private async Task<(GitStatus Status, GitChangedFile File)> StatusOfAsync(string path, CancellationToken cancellationToken, GitChangeScope scope = GitChangeScope.All)
    {
        var status = await StatusAsync(scope, cancellationToken);
        return (status, status.Files.Single(file => file.Path == path));
    }

    private async Task<(GitStatus Status, GitChangedFile File, GitFileDiff Diff)> DiffOfAsync(string path, CancellationToken cancellationToken, GitChangeScope scope = GitChangeScope.All, int contextLines = 3)
    {
        var (status, file) = await StatusOfAsync(path, cancellationToken, scope);
        var diff = await _reader.GetDiffAsync(status.Root, scope, file, contextLines, cancellationToken).Bounded();
        return (status, file, diff!);
    }
}

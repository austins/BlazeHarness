using BlazeHarness.Core.Diff;
using BlazeHarness.Core.Git;
using BlazeHarness.Core.Tools.Files;
using BlazeHarness.Tests.Shared;

namespace BlazeHarness.Core.Tests.Integration.Git;

internal sealed class GitChangesReaderTests : IDisposable
{
    private const string Reason = "git is not installed.";

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0];

    private readonly TempFolder _folder = new("bh-git-");
    private readonly GitChangesReader _sut = new(TimeProvider.System);

    public void Dispose()
    {
        _folder.Dispose();
    }

    [Test]

    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task GetStatusAsync_FolderOutsideARepository_ReturnsNull(CancellationToken cancellationToken)
    {
        // Act
        var result = await _sut.GetStatusAsync(_folder.Root, GitChangeScope.All, cancellationToken).Bounded();

        // Assert
        await Assert.That(result).IsNull();
    }

    [Test]

    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task GetStatusAsync_RepositoryCreatedLater_IsNoticedOnTheNextCall(CancellationToken cancellationToken)
    {
        // Arrange
        var before = await _sut.GetStatusAsync(_folder.Root, GitChangeScope.All, cancellationToken).Bounded();

        // Act
        await TestGit.InitAsync(_folder.Root);
        await File.WriteAllTextAsync(_folder.Combine("new.txt"), "x\n", cancellationToken);
        var after = await _sut.GetStatusAsync(_folder.Root, GitChangeScope.All, cancellationToken).Bounded();

        // Assert
        await Assert.That(before).IsNull();
        var file = await Assert.That(after!.Files).HasSingleItem();
        await Assert.That(file.Path).IsEqualTo("new.txt");
    }

    [Test]

    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    [Arguments("clean")]
    [Arguments("process")]
    public async Task GetStatusAsync_ConfiguredFilters_DoesNotExecuteHelpers(string filter, CancellationToken cancellationToken)
    {
        // Arrange
        await TestGit.InitAsync(_folder.Root);
        await File.WriteAllTextAsync(_folder.Combine(".gitattributes"), "*.txt filter=external\n", cancellationToken);
        await TestGit.RunAsync(_folder.Root, "config", $"filter.external.{filter}", "echo helper-ran > helper.txt");
        await TestGit.RunAsync(_folder.Root, "config", "filter.external.required", "true");
        await File.WriteAllTextAsync(_folder.Combine("a.txt"), "changed contents\n", cancellationToken);

        // Act
        var status = await _sut.GetStatusAsync(_folder.Root, GitChangeScope.All, cancellationToken).Bounded();
        var diff = await _sut.GetDiffAsync(_folder.Root, GitChangeScope.All, status!.Files.Single(file => file.Path == "a.txt"), cancellationToken: cancellationToken).Bounded();

        // Assert
        await Assert.That(diff).IsNotNull();
        await Assert.That(File.Exists(_folder.Combine("helper.txt"))).IsFalse();
    }

    [Test]

    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task GetStatusAsync_CleanRepository_ListsNothing(CancellationToken cancellationToken)
    {
        // Arrange
        await TestGit.InitAsync(_folder.Root);

        // Act
        var result = await _sut.GetStatusAsync(_folder.Root, GitChangeScope.All, cancellationToken).Bounded();

        // Assert
        await Assert.That(result!.Files).IsEmpty();
        await Assert.That(result.AllCount).IsEqualTo(0);
    }

    [Test]

    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task GetStatusAsync_StagedUnstagedAndUntracked_FiltersByScope(CancellationToken cancellationToken)
    {
        // Arrange
        await TestGit.InitAsync(_folder.Root);
        await File.WriteAllTextAsync(_folder.Combine("staged.txt"), "s\n", cancellationToken);
        await TestGit.RunAsync(_folder.Root, "add", "staged.txt");
        await File.WriteAllTextAsync(_folder.Combine("a.txt"), "one\nTWO\nthree\nfour\n", cancellationToken);
        await File.WriteAllTextAsync(_folder.Combine("loose.txt"), "l\n", cancellationToken);

        // Act
        var all = await _sut.GetStatusAsync(_folder.Root, GitChangeScope.All, cancellationToken).Bounded();
        var staged = await _sut.GetStatusAsync(_folder.Root, GitChangeScope.Staged, cancellationToken).Bounded();
        var unstaged = await _sut.GetStatusAsync(_folder.Root, GitChangeScope.Unstaged, cancellationToken).Bounded();

        // Assert
        string[] allExpected = ["a.txt", "loose.txt", "staged.txt"];
        string[] stagedExpected = ["staged.txt"];
        string[] unstagedExpected = ["a.txt", "loose.txt"];
        await Assert.That(all!.Files.Select(f => f.Path)).IsEquivalentTo(allExpected, CollectionOrdering.Matching);
        await Assert.That(staged!.Files.Select(f => f.Path)).IsEquivalentTo(stagedExpected, CollectionOrdering.Matching);
        await Assert.That(unstaged!.Files.Select(f => f.Path)).IsEquivalentTo(unstagedExpected, CollectionOrdering.Matching);
        await Assert.That((all.AllCount, all.StagedCount, all.UnstagedCount)).IsEqualTo((3, 1, 2));
        await Assert.That(all.Files.Single(f => f.Path == "a.txt")).Satisfies(f => f is not null && f.Added == 2 && f.Removed == 1 && f.Kind == GitChangeKind.Modified);
        await Assert.That(all.Files.Single(f => f.Path == "loose.txt").Kind).IsEqualTo(GitChangeKind.Untracked);
        await Assert.That(all.Files.Single(f => f.Path == "staged.txt").Kind).IsEqualTo(GitChangeKind.Added);
    }

    [Test]

    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task GetStatusAsync_SubfolderOfARepository_UsesTheRepositoryRoot(CancellationToken cancellationToken)
    {
        // Arrange
        await TestGit.InitAsync(_folder.Root);
        var sub = _folder.CreateDirectory("src", "deep");
        await File.WriteAllTextAsync(Path.Combine(sub, "x.cs"), "class X {}\n", cancellationToken);

        // Act
        var result = await _sut.GetStatusAsync(sub, GitChangeScope.All, cancellationToken).Bounded();

        // Assert
        await Assert.That(result!.Root).IsEqualTo(RootedPath.CanonicalRoot(_folder.Root));
        var file = await Assert.That(result.Files).HasSingleItem();
        await Assert.That(file.Path).IsEqualTo("src/deep/x.cs");
    }

    [Test]

    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task GetStatusAsync_RepositoryWithoutCommits_ListsStagedAndUntracked(CancellationToken cancellationToken)
    {
        // Arrange
        await TestGit.InitEmptyAsync(_folder.Root);
        await File.WriteAllTextAsync(_folder.Combine("a.txt"), "a\n", cancellationToken);
        await TestGit.RunAsync(_folder.Root, "add", "a.txt");
        await File.WriteAllTextAsync(_folder.Combine("b.txt"), "b\n", cancellationToken);

        // Act
        var result = await _sut.GetStatusAsync(_folder.Root, GitChangeScope.All, cancellationToken).Bounded();

        // Assert
        string[] expected = ["a.txt", "b.txt"];
        await Assert.That(result!.Files.Select(f => f.Path)).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    [Test]

    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task GetDiffAsync_ModifiedFile_ReturnsNumberedHunk(CancellationToken cancellationToken)
    {
        // Arrange
        await TestGit.InitAsync(_folder.Root);
        await File.WriteAllTextAsync(_folder.Combine("a.txt"), "one\nTWO\nthree\n", cancellationToken);
        var status = (await _sut.GetStatusAsync(_folder.Root, GitChangeScope.All, cancellationToken).Bounded())!;

        // Act
        var diff = await _sut.GetDiffAsync(status.Root, GitChangeScope.All, status.Files.Single(), cancellationToken: cancellationToken).Bounded();

        // Assert
        await Assert.That(diff!.Hunks.Single().Lines).IsEquivalentTo(
            [
                new GitDiffLine(DiffKind.Same, 1, 1, "one"),
                new GitDiffLine(DiffKind.Removed, 2, null, "two"),
                new GitDiffLine(DiffKind.Added, null, 2, "TWO"),
                new GitDiffLine(DiffKind.Same, 3, 3, "three"),
            ],
            CollectionOrdering.Matching);
    }

    [Test]

    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task GetDiffAsync_StagedScope_IgnoresLaterUnstagedEdits(CancellationToken cancellationToken)
    {
        // Arrange
        await TestGit.InitAsync(_folder.Root);
        await File.WriteAllTextAsync(_folder.Combine("a.txt"), "one\ntwo\nthree\nfour\n", cancellationToken);
        await TestGit.RunAsync(_folder.Root, "add", "a.txt");
        await File.WriteAllTextAsync(_folder.Combine("a.txt"), "one\ntwo\nthree\nfour\nfive\n", cancellationToken);
        var status = (await _sut.GetStatusAsync(_folder.Root, GitChangeScope.Staged, cancellationToken).Bounded())!;

        // Act
        var diff = await _sut.GetDiffAsync(status.Root, GitChangeScope.Staged, status.Files.Single(), cancellationToken: cancellationToken).Bounded();

        // Assert
        string[] expected = ["four"];
        await Assert.That(diff!.Hunks.Single().Lines.Where(l => l.Kind == DiffKind.Added).Select(l => l.Text)).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    [Test]

    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task GetDiffAsync_UntrackedTextFile_ShowsEveryLineAsAdded(CancellationToken cancellationToken)
    {
        // Arrange
        await TestGit.InitAsync(_folder.Root);
        await File.WriteAllTextAsync(_folder.Combine("new.txt"), "x\ny\n", cancellationToken);
        var status = (await _sut.GetStatusAsync(_folder.Root, GitChangeScope.All, cancellationToken).Bounded())!;

        // Act
        var diff = await _sut.GetDiffAsync(status.Root, GitChangeScope.All, status.Files.Single(), cancellationToken: cancellationToken).Bounded();

        // Assert
        await Assert.That(diff!.Hunks.Single().Lines).IsEquivalentTo(
            [
                new GitDiffLine(DiffKind.Added, null, 1, "x"),
                new GitDiffLine(DiffKind.Added, null, 2, "y"),
            ],
            CollectionOrdering.Matching);
    }

    [Test]

    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task GetDiffAsync_UntrackedBinaryFile_IsMarkedBinary(CancellationToken cancellationToken)
    {
        // Arrange
        await TestGit.InitAsync(_folder.Root);
        await File.WriteAllBytesAsync(_folder.Combine("data.bin"), [1, 2, 0, 3], cancellationToken);
        var status = (await _sut.GetStatusAsync(_folder.Root, GitChangeScope.All, cancellationToken).Bounded())!;

        // Act
        var diff = await _sut.GetDiffAsync(status.Root, GitChangeScope.All, status.Files.Single(), cancellationToken: cancellationToken).Bounded();

        // Assert
        await Assert.That(diff!.IsBinary).IsTrue();
    }

    [Test]

    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task GetDiffAsync_TrackedBinaryFile_IsMarkedBinaryInListAndDiff(CancellationToken cancellationToken)
    {
        // Arrange
        await TestGit.InitAsync(_folder.Root);
        await File.WriteAllBytesAsync(_folder.Combine("data.bin"), [1, 2, 0, 3], cancellationToken);
        await TestGit.RunAsync(_folder.Root, "add", "data.bin");
        await TestGit.RunAsync(_folder.Root, "commit", "-q", "-m", "bin");
        await File.WriteAllBytesAsync(_folder.Combine("data.bin"), [9, 9, 0, 9], cancellationToken);
        var status = (await _sut.GetStatusAsync(_folder.Root, GitChangeScope.All, cancellationToken).Bounded())!;

        // Act
        var diff = await _sut.GetDiffAsync(status.Root, GitChangeScope.All, status.Files.Single(), cancellationToken: cancellationToken).Bounded();

        // Assert
        await Assert.That(status.Files.Single().IsBinary).IsTrue();
        await Assert.That(diff!.IsBinary).IsTrue();
    }

    [Test]

    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task GetDiffAsync_PathWithGlobCharacters_IsTakenLiterally(CancellationToken cancellationToken)
    {
        // Arrange
        await TestGit.InitAsync(_folder.Root);
        await File.WriteAllTextAsync(_folder.Combine("[a].txt"), "1\n", cancellationToken);
        await TestGit.RunAsync(_folder.Root, "add", "-A");
        await TestGit.RunAsync(_folder.Root, "commit", "-q", "-m", "glob");
        await File.WriteAllTextAsync(_folder.Combine("[a].txt"), "2\n", cancellationToken);
        var status = (await _sut.GetStatusAsync(_folder.Root, GitChangeScope.All, cancellationToken).Bounded())!;

        // Act
        var diff = await _sut.GetDiffAsync(status.Root, GitChangeScope.All, status.Files.Single(), cancellationToken: cancellationToken).Bounded();

        // Assert
        string[] expected = ["1", "2"];
        await Assert.That(diff!.Hunks.Single().Lines.Select(l => l.Text)).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    [Test]

    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task GetDiffAsync_UntrackedPathEscapingTheRoot_ReturnsNull(CancellationToken cancellationToken)
    {
        // Arrange
        await TestGit.InitAsync(_folder.Root);
        var file = new GitChangedFile("../outside.txt", GitChangeKind.Untracked, false, true, null, null, false, string.Empty);

        // Act
        var diff = await _sut.GetDiffAsync(Path.GetFullPath(_folder.Root), GitChangeScope.All, file, cancellationToken: cancellationToken).Bounded();

        // Assert
        await Assert.That(diff).IsNull();
    }

    [Test]

    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task GetDiffAsync_ZeroContext_ShowsOnlyChangedLines(CancellationToken cancellationToken)
    {
        // Arrange
        await TestGit.InitAsync(_folder.Root);
        await File.WriteAllTextAsync(_folder.Combine("a.txt"), "one\nTWO\nthree\n", cancellationToken);
        var status = (await _sut.GetStatusAsync(_folder.Root, GitChangeScope.All, cancellationToken).Bounded())!;

        // Act
        var diff = await _sut.GetDiffAsync(status.Root, GitChangeScope.All, status.Files.Single(), contextLines: 0, cancellationToken).Bounded();

        // Assert
        DiffKind[] expected = [DiffKind.Removed, DiffKind.Added];
        await Assert.That(diff!.Hunks.Single().Lines.Select(l => l.Kind)).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    [Test]

    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task GetDiffAsync_WholeFileContext_ShowsEveryLineInOneHunk(CancellationToken cancellationToken)
    {
        // Arrange
        await TestGit.InitAsync(_folder.Root);
        var old = string.Concat(Enumerable.Range(1, 40).Select(i => $"line{i}\n"));
        await File.WriteAllTextAsync(_folder.Combine("a.txt"), old, cancellationToken);
        await TestGit.RunAsync(_folder.Root, "add", "-A");
        await TestGit.RunAsync(_folder.Root, "commit", "-q", "-m", "long");
        await File.WriteAllTextAsync(_folder.Combine("a.txt"), old.Replace("line2\n", "two\n", StringComparison.Ordinal).Replace("line39\n", "x\n", StringComparison.Ordinal), cancellationToken);
        var status = (await _sut.GetStatusAsync(_folder.Root, GitChangeScope.All, cancellationToken).Bounded())!;

        // Act
        var diff = await _sut.GetDiffAsync(status.Root, GitChangeScope.All, status.Files.Single(), GitChangesReader.WholeFileContext, cancellationToken).Bounded();

        // Assert
        var hunk = await Assert.That(diff!.Hunks).HasSingleItem();
        await Assert.That(hunk.Lines.Count(l => l.Kind != DiffKind.Added)).IsEqualTo(40);
    }

    [Test]

    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task GetStatusAsync_NothingChangedBetweenCalls_ReturnsTheSameStatus(CancellationToken cancellationToken)
    {
        // Arrange
        await TestGit.InitAsync(_folder.Root);
        await File.WriteAllTextAsync(_folder.Combine("a.txt"), "one\nTWO\nthree\n", cancellationToken);
        await File.WriteAllTextAsync(_folder.Combine("new.txt"), "n\n", cancellationToken);

        // Act
        var first = await _sut.GetStatusAsync(_folder.Root, GitChangeScope.All, cancellationToken).Bounded();
        var second = await _sut.GetStatusAsync(_folder.Root, GitChangeScope.All, cancellationToken).Bounded();

        // Assert
        await Assert.That(first!.IsSameAs(second)).IsTrue();
        await Assert.That(first.Files).All(file => file.Stamp.Length > 0);
    }

    [Test]

    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task GetStatusAsync_FileEditedAgainWithSameCounts_ChangesTheStamp(CancellationToken cancellationToken)
    {
        // Arrange
        await TestGit.InitAsync(_folder.Root);
        await File.WriteAllTextAsync(_folder.Combine("a.txt"), "one\nTWO\nthree\n", cancellationToken);
        var before = (await _sut.GetStatusAsync(_folder.Root, GitChangeScope.All, cancellationToken).Bounded())!;

        // Act
        await File.WriteAllTextAsync(_folder.Combine("a.txt"), "one\nTWOO\nthree\n", cancellationToken);
        var after = (await _sut.GetStatusAsync(_folder.Root, GitChangeScope.All, cancellationToken).Bounded())!;

        // Assert
        await Assert.That(after.Files.Single().Stamp).IsNotEqualTo(before.Files.Single().Stamp);
        await Assert.That(after.IsSameAs(before)).IsFalse();
    }

    [Test]

    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task GetStatusAsync_DeletedFile_HasADeletedStamp(CancellationToken cancellationToken)
    {
        // Arrange
        await TestGit.InitAsync(_folder.Root);
        File.Delete(_folder.Combine("a.txt"));

        // Act
        var status = await _sut.GetStatusAsync(_folder.Root, GitChangeScope.All, cancellationToken).Bounded();

        // Assert
        await Assert.That(status!.Files.Single().Stamp).StartsWith("deleted:");
    }

    [Test]
    [Arguments("image/png", new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2 })]
    [Arguments("image/jpeg", new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 1, 2 })]
    [Arguments("image/gif", new byte[] { 0x47, 0x49, 0x46, 0x38, 0x39, 0x61, 1, 2 })]
    [Arguments("image/webp", new byte[] { 0x52, 0x49, 0x46, 0x46, 4, 0, 0, 0, 0x57, 0x45, 0x42, 0x50, 1 })]
    public async Task GetImageAsync_PictureFile_ReturnsItsBytesAndTypeFromTheContent(string mediaType, byte[] content, CancellationToken cancellationToken)
    {
        // Arrange
        await File.WriteAllBytesAsync(_folder.Combine("picture.dat"), content, cancellationToken);

        // Act
        var image = await _sut.GetImageAsync(_folder.Root, Changed("picture.dat"), cancellationToken).Bounded();

        // Assert
        await Assert.That(image).IsNotNull();
        await Assert.That(image!.MediaType).IsEqualTo(mediaType);
        await Assert.That(image.Content).IsEquivalentTo(content, CollectionOrdering.Matching);
    }

    [Test]
    public async Task GetImageAsync_TextFileNamedPng_ReturnsNull(CancellationToken cancellationToken)
    {
        // Arrange
        await File.WriteAllTextAsync(_folder.Combine("fake.png"), "not a picture", cancellationToken);

        // Act
        var image = await _sut.GetImageAsync(_folder.Root, Changed("fake.png"), cancellationToken).Bounded();

        // Assert
        await Assert.That(image).IsNull();
    }

    [Test]
    public async Task GetImageAsync_SvgFile_ReturnsNull(CancellationToken cancellationToken)
    {
        // Arrange
        await File.WriteAllTextAsync(_folder.Combine("a.svg"), "<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>", cancellationToken);

        // Act
        var image = await _sut.GetImageAsync(_folder.Root, Changed("a.svg"), cancellationToken).Bounded();

        // Assert
        await Assert.That(image).IsNull();
    }

    [Test]
    public async Task GetImageAsync_FileOverOneMebibyte_ReturnsNull(CancellationToken cancellationToken)
    {
        // Arrange
        var content = new byte[(1024 * 1024) + 1];
        PngSignature.CopyTo(content, 0);
        await File.WriteAllBytesAsync(_folder.Combine("big.png"), content, cancellationToken);

        // Act
        var image = await _sut.GetImageAsync(_folder.Root, Changed("big.png"), cancellationToken).Bounded();

        // Assert
        await Assert.That(image).IsNull();
    }

    [Test]
    public async Task GetImageAsync_FileOfExactlyOneMebibyte_IsReturned(CancellationToken cancellationToken)
    {
        // Arrange
        var content = new byte[1024 * 1024];
        PngSignature.CopyTo(content, 0);
        await File.WriteAllBytesAsync(_folder.Combine("max.png"), content, cancellationToken);

        // Act
        var image = await _sut.GetImageAsync(_folder.Root, Changed("max.png"), cancellationToken).Bounded();

        // Assert
        await Assert.That(image).IsNotNull();
    }

    [Test]
    [Arguments(GitChangeKind.Deleted)]
    [Arguments(GitChangeKind.Conflicted)]
    public async Task GetImageAsync_DeletedOrConflictedFile_ReturnsNull(GitChangeKind kind, CancellationToken cancellationToken)
    {
        // Arrange
        await File.WriteAllBytesAsync(_folder.Combine("a.png"), PngSignature, cancellationToken);

        // Act
        var image = await _sut.GetImageAsync(_folder.Root, Changed("a.png", kind), cancellationToken).Bounded();

        // Assert
        await Assert.That(image).IsNull();
    }

    [Test]
    public async Task GetImageAsync_MissingFile_ReturnsNull(CancellationToken cancellationToken)
    {
        // Act
        var image = await _sut.GetImageAsync(_folder.Root, Changed("missing.png"), cancellationToken).Bounded();

        // Assert
        await Assert.That(image).IsNull();
    }

    [Test]
    public async Task GetImageAsync_PathOutsideTheRoot_ReturnsNull(CancellationToken cancellationToken)
    {
        // Arrange
        using var outside = new TempFolder("bh-git-outside-");
        await File.WriteAllBytesAsync(outside.Combine("a.png"), PngSignature, cancellationToken);
        var inside = _folder.CreateDirectory("repo");
        var relative = Path.GetRelativePath(inside, outside.Combine("a.png")).Replace('\\', '/');

        // Act
        var traversal = await _sut.GetImageAsync(inside, Changed(relative), cancellationToken).Bounded();
        var rooted = await _sut.GetImageAsync(inside, Changed(outside.Combine("a.png")), cancellationToken).Bounded();

        // Assert
        await Assert.That(traversal).IsNull();
        await Assert.That(rooted).IsNull();
    }

    [Test]

    [SkipUnless(SymlinkSupport.Reason, nameof(SymlinkSupport.CanCreate), typeof(SymlinkSupport))]
    public async Task GetImageAsync_SymlinkedFile_ReturnsNull(CancellationToken cancellationToken)
    {
        // Arrange
        using var outside = new TempFolder("bh-git-outside-");
        await File.WriteAllBytesAsync(outside.Combine("a.png"), PngSignature, cancellationToken);
        File.CreateSymbolicLink(_folder.Combine("link.png"), outside.Combine("a.png"));

        // Act
        var image = await _sut.GetImageAsync(_folder.Root, Changed("link.png"), cancellationToken).Bounded();

        // Assert
        await Assert.That(image).IsNull();
    }

    [Test]

    [SkipUnless(SymlinkSupport.Reason, nameof(SymlinkSupport.CanCreate), typeof(SymlinkSupport))]
    public async Task GetImageAsync_FileBehindASymlinkedFolder_ReturnsNull(CancellationToken cancellationToken)
    {
        // Arrange
        using var outside = new TempFolder("bh-git-outside-");
        await File.WriteAllBytesAsync(outside.Combine("a.png"), PngSignature, cancellationToken);
        Directory.CreateSymbolicLink(_folder.Combine("folder-link"), outside.Root);

        // Act
        var image = await _sut.GetImageAsync(_folder.Root, Changed("folder-link/a.png"), cancellationToken).Bounded();

        // Assert
        await Assert.That(image).IsNull();
    }

    private static GitChangedFile Changed(string path, GitChangeKind kind = GitChangeKind.Untracked)
    {
        return new(path, kind, false, true, null, null, false, string.Empty);
    }
}

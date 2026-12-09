using BlazeHarness.Core.Git;
using BlazeHarness.Core.Tools.Files;
using BlazeHarness.Tests.Shared;

namespace BlazeHarness.Core.Tests.Integration.Git;

internal sealed class GitWorktreesTests : IDisposable
{
    private const string Reason = "git is not installed.";

    private readonly TempFolder _folder = new("bh-git-worktree-");
    private readonly GitWorktrees _sut = new(TimeProvider.System);
    private readonly GitBranches _branches = new(TimeProvider.System);
    private readonly string _repo;
    private readonly string _path;

    public GitWorktreesTests()
    {
        _repo = _folder.CreateDirectory("repo");
        _path = _folder.Combine("chat", "worktree");
    }

    public void Dispose()
    {
        _folder.Dispose();
    }

    [Test]

    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task AddAsync_FromSubfolder_ReturnsSameSubfolderInWorktree(CancellationToken cancellationToken)
    {
        // Arrange
        await InitAsync();
        var sub = _folder.CreateDirectory("repo", "sub");
        await File.WriteAllTextAsync(Path.Combine(sub, "b.txt"), "b\n", cancellationToken);
        await TestGit.RunAsync(_repo, "add", "-A");
        await TestGit.RunAsync(_repo, "commit", "-q", "-m", "sub");

        // Act
        var (result, worktree) = await _sut.AddAsync(sub, _path, "feature", "main", cancellationToken).Bounded();

        // Assert
        await Assert.That(result).IsEqualTo(GitBranchResult.Done);
        await Assert.That(worktree).IsNotNull();
        await Assert.That(File.Exists(Path.Combine(worktree!.FolderPath, "b.txt"))).IsTrue();
        await Assert.That(Path.GetFileName(worktree.FolderPath)).IsEqualTo("sub");
        await Assert.That(Directory.Exists(Path.Combine(worktree.GitDirectory, "worktrees"))).IsTrue();
        await Assert.That((await _branches.ListAsync(worktree.FolderPath, cancellationToken))!.Current).IsEqualTo("feature");
    }

    [Test]

    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    [Arguments("main", "main", GitBranchResult.Exists)]
    [Arguments("-x", "main", GitBranchResult.InvalidName)]
    [Arguments("feature", "missing", GitBranchResult.NotAllowed)]
    public async Task AddAsync_BadBranch_CreatesNothing(string branch, string baseBranch, GitBranchResult expected, CancellationToken cancellationToken)
    {
        // Arrange
        await InitAsync();

        // Act
        var (result, worktree) = await _sut.AddAsync(_repo, _path, branch, baseBranch, cancellationToken).Bounded();

        // Assert
        await Assert.That(result).IsEqualTo(expected);
        await Assert.That(worktree).IsNull();
        await Assert.That(Directory.Exists(_path)).IsFalse();
    }

    [Test]

    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task InspectAsync_NewWorktree_IsClean(CancellationToken cancellationToken)
    {
        // Arrange
        await InitAsync();
        await _sut.AddAsync(_repo, _path, "feature", "main", cancellationToken).Bounded();

        // Act
        var state = await _sut.InspectAsync(_path, "feature", cancellationToken).Bounded();

        // Assert
        await Assert.That(state).IsEqualTo(new GitWorktreeState(0, 0));
    }

    [Test]

    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task InspectAsync_CommitAndNewFile_CountsBoth(CancellationToken cancellationToken)
    {
        // Arrange
        await InitAsync();
        await _sut.AddAsync(_repo, _path, "feature", "main", cancellationToken).Bounded();
        await File.WriteAllTextAsync(Path.Combine(_path, "a.txt"), "changed\n", cancellationToken);
        await TestGit.RunAsync(_path, "commit", "-q", "-am", "change");
        await File.WriteAllTextAsync(Path.Combine(_path, "new.txt"), "x\n", cancellationToken);

        // Act
        var state = await _sut.InspectAsync(_path, "feature", cancellationToken).Bounded();

        // Assert
        await Assert.That(state).IsEqualTo(new GitWorktreeState(1, 1));
    }

    [Test]

    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task InspectAsync_SwitchedToAnotherBranch_StillCountsCommitsOnlyOnTheWorktreeBranch(CancellationToken cancellationToken)
    {
        // Arrange
        await InitAsync();
        await _sut.AddAsync(_repo, _path, "feature", "main", cancellationToken).Bounded();
        await File.WriteAllTextAsync(Path.Combine(_path, "a.txt"), "changed\n", cancellationToken);
        await TestGit.RunAsync(_path, "commit", "-q", "-am", "change");
        await TestGit.RunAsync(_path, "switch", "-q", "-c", "other", "main");

        // Act
        var state = await _sut.InspectAsync(_path, "feature", cancellationToken).Bounded();

        // Assert
        await Assert.That(state).IsEqualTo(new GitWorktreeState(0, 1));
    }

    [Test]

    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task AddAsync_FilterOnlyOnNewBranch_DoesNotRunIt(CancellationToken cancellationToken)
    {
        // Arrange
        await InitAsync();
        await File.WriteAllTextAsync(Path.Combine(_repo, ".gitattributes"), "* filter=probe\n", cancellationToken);
        await TestGit.RunAsync(_repo, "add", "-A");
        await TestGit.RunAsync(_repo, "commit", "-q", "-m", "attributes");
        var marker = _folder.Combine("ran");
        var include = _folder.Combine("branch.gitconfig");
        await File.WriteAllTextAsync(include, $"[filter \"probe\"]\n\tsmudge = \"touch '{marker.Replace('\\', '/')}' && cat\"\n", cancellationToken);
        await TestGit.RunAsync(_repo, "config", "includeIf.onbranch:feature.path", include.Replace('\\', '/'));

        // Act
        var (result, worktree) = await _sut.AddAsync(_repo, _path, "feature", "main", cancellationToken).Bounded();

        // Assert
        await Assert.That(result).IsEqualTo(GitBranchResult.Done);
        await Assert.That(worktree).IsNotNull();
        await Assert.That(File.Exists(Path.Combine(worktree!.FolderPath, "a.txt"))).IsTrue();
        await Assert.That(File.Exists(marker)).IsFalse();
    }

    [Test]

    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task RepairAsync_RepositoryMoved_ReconnectsWorktree(CancellationToken cancellationToken)
    {
        // Arrange
        await InitAsync();
        await _sut.AddAsync(_repo, _path, "feature", "main", cancellationToken).Bounded();
        var moved = _folder.Combine("moved");
        Directory.Move(_repo, moved);

        // Act
        var gitDirectory = await _sut.RepairAsync(moved, _path, cancellationToken).Bounded();

        // Assert
        await Assert.That(gitDirectory).IsEqualTo(Path.Combine(RootedPath.CanonicalRoot(moved), ".git"));
        await Assert.That(await _sut.InspectAsync(_path, "feature", cancellationToken).Bounded()).IsEqualTo(new GitWorktreeState(0, 0));
    }

    [Test]

    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    [Arguments(true)]
    [Arguments(false)]
    public async Task RemoveAsync_WithChanges_RemovesWorktreeAndChosenBranch(bool deleteBranch, CancellationToken cancellationToken)
    {
        // Arrange
        await InitAsync();
        await _sut.AddAsync(_repo, _path, "feature", "main", cancellationToken).Bounded();
        await File.WriteAllTextAsync(Path.Combine(_path, "new.txt"), "x\n", cancellationToken);

        // Act
        var removed = await _sut.RemoveAsync(_repo, _path, "feature", deleteBranch, cancellationToken).Bounded();

        // Assert
        await Assert.That(removed).IsTrue();
        await Assert.That(Directory.Exists(_path)).IsFalse();
        var list = await _branches.ListAsync(_repo, cancellationToken);
        string[] expected = deleteBranch ? ["main"] : ["feature", "main"];
        await Assert.That(list!.Branches.Select(b => b.Name)).IsEquivalentTo(expected);
    }

    [Test]

    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task RemoveAsync_FolderAlreadyGone_ForgetsWorktreeFromGitDirectory(CancellationToken cancellationToken)
    {
        // Arrange
        await InitAsync();
        var (_, worktree) = await _sut.AddAsync(_repo, _path, "feature", "main", cancellationToken).Bounded();
        await Assert.That(worktree).IsNotNull();
        Directory.Delete(_path, recursive: true);

        // Act
        var removed = await _sut.RemoveAsync(worktree!.GitDirectory, _path, "feature", deleteBranch: true, cancellationToken).Bounded();

        // Assert
        await Assert.That(removed).IsTrue();
        var list = await _branches.ListAsync(_repo, cancellationToken);
        string[] expected = ["main"];
        await Assert.That(list!.Branches.Select(b => b.Name)).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    private async Task InitAsync()
    {
        await TestGit.InitAsync(_repo);
        await TestGit.RunAsync(_repo, "branch", "-M", "main");
    }
}

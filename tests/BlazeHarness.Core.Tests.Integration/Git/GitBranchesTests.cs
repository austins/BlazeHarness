using BlazeHarness.Core.Git;
using BlazeHarness.Tests.Shared;

namespace BlazeHarness.Core.Tests.Integration.Git;

internal sealed class GitBranchesTests : IDisposable
{
    private const string Reason = "git is not installed.";

    private readonly TempFolder _folder = new("bh-git-branches-");
    private readonly GitBranches _sut = new(TimeProvider.System);

    public void Dispose()
    {
        _folder.Dispose();
    }

    [Test]

    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task ListAsync_BranchInOtherWorktree_ReportsItsPath(CancellationToken cancellationToken)
    {
        // Arrange
        await InitAsync();
        await TestGit.RunAsync(_folder.Root, "branch", "other");
        await TestGit.RunAsync(_folder.Root, "worktree", "add", "-q", "-b", "elsewhere", Path.Combine(Path.GetTempPath(), Path.GetFileName(_folder.Root) + "-wt"), "main");

        try
        {
            // Act
            var list = await _sut.ListAsync(_folder.Root, cancellationToken).Bounded();

            // Assert
            await Assert.That(list!.Current).IsEqualTo("main");
            await Assert.That(list.HasChanges).IsFalse();
            string[] expected = ["elsewhere", "main", "other"];
            await Assert.That(list.Branches.Select(b => b.Name)).IsEquivalentTo(expected, CollectionOrdering.Matching);
            await Assert.That(list.Branches.Single(b => b.Name == "elsewhere").WorktreePath).IsNotNull();
            await Assert.That(list.Branches.Single(b => b.Name == "other").WorktreePath).IsNull();
        }
        finally
        {
            await TestGit.RunAsync(_folder.Root, "worktree", "remove", "--force", Path.Combine(Path.GetTempPath(), Path.GetFileName(_folder.Root) + "-wt"));
        }
    }

    [Test]

    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task ListAsync_DetachedHead_ReportsCommit(CancellationToken cancellationToken)
    {
        // Arrange
        await InitAsync();
        await TestGit.RunAsync(_folder.Root, "switch", "-q", "--detach");

        // Act
        var list = await _sut.ListAsync(_folder.Root, cancellationToken).Bounded();

        // Assert
        await Assert.That(list!.Current).IsNull();
        await Assert.That(list.DetachedAt).IsNotNullOrEmpty();
    }

    [Test]

    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task ListAsync_NotARepository_ReturnsNull(CancellationToken cancellationToken)
    {
        // Act
        var list = await _sut.ListAsync(_folder.Root, cancellationToken).Bounded();

        // Assert
        await Assert.That(list).IsNull();
    }

    [Test]

    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task SwitchAsync_Clean_ChecksOutBranch(CancellationToken cancellationToken)
    {
        // Arrange
        await InitAsync();
        await TestGit.RunAsync(_folder.Root, "branch", "other");

        // Act
        var result = await _sut.SwitchAsync(_folder.Root, "other", cancellationToken).Bounded();

        // Assert
        await Assert.That(result).IsEqualTo(GitBranchResult.Done);
        await Assert.That((await _sut.ListAsync(_folder.Root, cancellationToken))!.Current).IsEqualTo("other");
    }

    [Test]

    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task SwitchAsync_TrackedChanges_IsNotAllowed(CancellationToken cancellationToken)
    {
        // Arrange
        await InitAsync();
        await TestGit.RunAsync(_folder.Root, "branch", "other");
        await File.WriteAllTextAsync(_folder.Combine("a.txt"), "changed\n", cancellationToken);

        // Act
        var result = await _sut.SwitchAsync(_folder.Root, "other", cancellationToken).Bounded();

        // Assert
        await Assert.That(result).IsEqualTo(GitBranchResult.NotAllowed);
        await Assert.That((await _sut.ListAsync(_folder.Root, cancellationToken))!.Current).IsEqualTo("main");
    }

    [Test]

    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task CreateAsync_WithChanges_ChecksOutNewBranchAndKeepsChanges(CancellationToken cancellationToken)
    {
        // Arrange
        await InitAsync();
        await File.WriteAllTextAsync(_folder.Combine("a.txt"), "changed\n", cancellationToken);

        // Act
        var result = await _sut.CreateAsync(_folder.Root, "feature/x", cancellationToken).Bounded();

        // Assert
        await Assert.That(result).IsEqualTo(GitBranchResult.Done);
        var list = await _sut.ListAsync(_folder.Root, cancellationToken);
        await Assert.That(list!.Current).IsEqualTo("feature/x");
        await Assert.That(list.HasChanges).IsTrue();
    }

    [Test]

    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    [Arguments("main", GitBranchResult.Exists)]
    [Arguments("--orphan", GitBranchResult.InvalidName)]
    public async Task CreateAsync_BadName_LeavesBranch(string name, GitBranchResult expected, CancellationToken cancellationToken)
    {
        // Arrange
        await InitAsync();

        // Act
        var result = await _sut.CreateAsync(_folder.Root, name, cancellationToken).Bounded();

        // Assert
        await Assert.That(result).IsEqualTo(expected);
        await Assert.That((await _sut.ListAsync(_folder.Root, cancellationToken))!.Current).IsEqualTo("main");
    }

    private async Task InitAsync()
    {
        await TestGit.InitAsync(_folder.Root);
        await TestGit.RunAsync(_folder.Root, "branch", "-M", "main");
    }
}

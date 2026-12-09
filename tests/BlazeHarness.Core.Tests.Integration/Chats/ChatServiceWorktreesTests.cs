using BlazeHarness.Core.Git;
using BlazeHarness.Core.Tests.Integration.Git;
using BlazeHarness.Core.Tools.Files;
using BlazeHarness.Tests.Shared;
using ChatService = BlazeHarness.Core.Chats.ChatService;

namespace BlazeHarness.Core.Tests.Integration.Chats;

internal sealed class ChatServiceWorktreesTests : IDisposable
{
    private const string Reason = "git is not installed.";
    private static readonly string[] FeatureAndMainBranches = ["feature", "main"];
    private static readonly string[] MainBranchOnly = ["main"];

    private readonly ChatServiceRig _rig = new("bh-svc-worktrees-", "ok");
    private readonly GitBranches _branches = new(TimeProvider.System);

    public ChatServiceWorktreesTests()
    {
        _rig.Build();
    }

    private ChatService Sut => _rig.Service;

    public void Dispose()
    {
        _rig.Dispose();
    }

    [Test]

    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task MoveToWorktreeAsync_ThenLeave_ReturnsChatToFolderAndKeepsBranch(CancellationToken cancellationToken)
    {
        // Arrange
        await InitAsync();
        var info = await Sut.CreateAsync(_rig.Work, cancellationToken);
        var worktree = _rig.Paths.ChatWorktreeDirectory(info.Id);

        // Act
        var moved = await Sut.MoveToWorktreeAsync(info.Id, "feature", "main", cancellationToken).Bounded();
        var during = Sut.Store.Find(info.Id)!;
        var left = await Sut.LeaveWorktreeAsync(info.Id, deleteBranch: false).Bounded();

        // Assert
        await Assert.That(moved).IsEqualTo(GitBranchResult.Done);
        await Assert.That(during.FolderPath).IsEqualTo(worktree);
        await Assert.That(during.Worktree!.RepositoryPath).IsEqualTo(_rig.Work);
        await Assert.That(during.HomeFolder).IsEqualTo(_rig.Work);
        await Assert.That(left).IsTrue();
        await Assert.That(Sut.Store.Find(info.Id)).Satisfies(c => c is not null && c.FolderPath == _rig.Work && c.Worktree == null);
        await Assert.That(Directory.Exists(worktree)).IsFalse();
        await Assert.That((await _branches.ListAsync(_rig.Work, cancellationToken))!.Branches.Select(b => b.Name)).IsEquivalentTo(FeatureAndMainBranches, CollectionOrdering.Matching);
    }

    [Test]

    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task DeleteAsync_WorktreeChat_RemovesWorktreeAndBranch(CancellationToken cancellationToken)
    {
        // Arrange
        await InitAsync();
        var info = await Sut.CreateAsync(_rig.Work, cancellationToken);
        await Sut.MoveToWorktreeAsync(info.Id, "feature", "main", cancellationToken).Bounded();

        // Act
        var deleted = await Sut.DeleteAsync(info.Id, deleteBranch: true, cancellationToken).Bounded();

        // Assert
        await Assert.That(deleted).IsTrue();
        await Assert.That(Directory.Exists(_rig.Paths.ChatDirectory(info.Id))).IsFalse();
        await Assert.That((await _branches.ListAsync(_rig.Work, cancellationToken))!.Branches.Select(b => b.Name)).IsEquivalentTo(MainBranchOnly, CollectionOrdering.Matching);
    }

    [Test]

    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task LeaveWorktreeAsync_ChatHeldByAnotherChange_LeavesWorktreeAlone(CancellationToken cancellationToken)
    {
        // Arrange
        await InitAsync();
        var info = await Sut.CreateAsync(_rig.Work, cancellationToken);
        await Sut.MoveToWorktreeAsync(info.Id, "feature", "main", cancellationToken).Bounded();
        var chat = (await Sut.OpenAsync(info.Id, cancellationToken))!;
        await Assert.That(chat.TryHold()).IsTrue();

        // Act
        var left = await Sut.LeaveWorktreeAsync(info.Id, deleteBranch: true).Bounded();
        var deleted = await Sut.DeleteAsync(info.Id, cancellationToken: cancellationToken).Bounded();

        // Assert
        await Assert.That(left).IsFalse();
        await Assert.That(deleted).IsFalse();
        await Assert.That(Directory.Exists(_rig.Paths.ChatWorktreeDirectory(info.Id))).IsTrue();
        chat.Release();
    }

    [Test]

    [SkipUnless(Reason, nameof(TestGit.IsAvailable), typeof(TestGit))]
    public async Task RelocateFolderAsync_RepositoryMoved_ReconnectsWorktree(CancellationToken cancellationToken)
    {
        // Arrange
        await InitAsync();
        var info = await Sut.CreateAsync(_rig.Work, cancellationToken);
        await Sut.MoveToWorktreeAsync(info.Id, "feature", "main", cancellationToken).Bounded();
        var moved = Path.Combine(Path.GetDirectoryName(_rig.Work)!, "moved");
        Directory.Move(_rig.Work, moved);

        // Act
        await Sut.RelocateFolderAsync(_rig.Work, moved).Bounded();

        // Assert
        var worktree = Sut.Store.Find(info.Id)!.Worktree!;
        await Assert.That(worktree.RepositoryPath).IsEqualTo(moved);
        await Assert.That(worktree.GitDirectory).IsEqualTo(Path.Combine(RootedPath.CanonicalRoot(moved), ".git"));
        await Assert.That(await Sut.InspectWorktreeAsync(info.Id, cancellationToken).Bounded()).IsEqualTo(new GitWorktreeState(0, 0));
    }

    [Test]
    public async Task MoveToWorktreeAsync_GeneralChat_IsNotAllowed(CancellationToken cancellationToken)
    {
        // Arrange
        var info = await Sut.CreateAsync(cancellationToken: cancellationToken);

        // Act
        var result = await Sut.MoveToWorktreeAsync(info.Id, "feature", "main", cancellationToken);

        // Assert
        await Assert.That(result).IsEqualTo(GitBranchResult.NotAllowed);
    }

    private async Task InitAsync()
    {
        await TestGit.InitAsync(_rig.Work);
        await TestGit.RunAsync(_rig.Work, "branch", "-M", "main");
    }
}

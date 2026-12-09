using BlazeHarness.Core.Git;

namespace BlazeHarness.Core.Tests.Unit.Git;

internal sealed class GitStatusTests
{
    private static readonly GitChangedFile A = new("a.txt", GitChangeKind.Modified, false, true, 1, 1, false, "1:2");

    private static readonly GitChangedFile B = new("b.txt", GitChangeKind.Added, true, false, 3, 0, false, "3:4");

    [Test]
    public async Task IsSameAs_EqualStatusesWithSeparateLists_ReturnsTrue()
    {
        // Arrange
        var first = new GitStatus("/repo", [A, B], 2, 1, 1);
        var second = new GitStatus("/repo", [A with { }, B with { }], 2, 1, 1);

        // Act
        var result = first.IsSameAs(second);

        // Assert
        await Assert.That(result).IsTrue();
    }

    [Test]
    public async Task IsSameAs_Null_ReturnsFalse()
    {
        // Arrange
        var status = new GitStatus("/repo", [A], 1, 0, 1);

        // Act
        var result = status.IsSameAs(null);

        // Assert
        await Assert.That(result).IsFalse();
    }

    [Test]
    public async Task IsSameAs_DifferentRoot_ReturnsFalse()
    {
        // Act
        var result = new GitStatus("/repo", [A], 1, 0, 1).IsSameAs(new GitStatus("/other", [A], 1, 0, 1));

        // Assert
        await Assert.That(result).IsFalse();
    }

    [Test]
    [Arguments(2, 0, 1)]
    [Arguments(1, 1, 1)]
    [Arguments(1, 0, 2)]
    public async Task IsSameAs_DifferentCount_ReturnsFalse(int all, int staged, int unstaged)
    {
        // Act
        var result = new GitStatus("/repo", [A], 1, 0, 1).IsSameAs(new GitStatus("/repo", [A], all, staged, unstaged));

        // Assert
        await Assert.That(result).IsFalse();
    }

    [Test]
    public async Task IsSameAs_FileWithDifferentStamp_ReturnsFalse()
    {
        // Act
        var result = new GitStatus("/repo", [A], 1, 0, 1).IsSameAs(new GitStatus("/repo", [A with { Stamp = "9:9" }], 1, 0, 1));

        // Assert
        await Assert.That(result).IsFalse();
    }

    [Test]
    public async Task IsSameAs_SameFilesInAnotherOrder_ReturnsFalse()
    {
        // Act
        var result = new GitStatus("/repo", [A, B], 2, 1, 1).IsSameAs(new GitStatus("/repo", [B, A], 2, 1, 1));

        // Assert
        await Assert.That(result).IsFalse();
    }

    [Test]
    public async Task IsSameAs_FewerFiles_ReturnsFalse()
    {
        // Act
        var result = new GitStatus("/repo", [A, B], 2, 1, 1).IsSameAs(new GitStatus("/repo", [A], 2, 1, 1));

        // Assert
        await Assert.That(result).IsFalse();
    }

    [Test]
    public async Task IsSameAs_DifferentTruncation_ReturnsFalse()
    {
        // Act
        var result = new GitStatus("/repo", [A], 1, 0, 1, IsTruncated: false)
            .IsSameAs(new GitStatus("/repo", [A], 1, 0, 1, IsTruncated: true));

        // Assert
        await Assert.That(result).IsFalse();
    }

    [Test]
    public async Task StampOf_WithoutStat_UsesGitFieldsWithoutDiskLookup()
    {
        // Arrange
        var entry = new GitStatusEntry("missing/file.cs", 'M', ' ');

        // Act
        var stamp = GitChangesReader.StampOf("/nonexistent-root", entry, GitChangeKind.Modified, (4, 2), statFile: false);

        // Assert
        await Assert.That(stamp)
            .StartsWith("git:")
            .And.Contains("Modified")
            .And.Contains(":4:2");
    }

    [Test]
    public async Task EnsureDiskStamp_GitOnlyStamp_UpgradesToMatchStatStamp()
    {
        // Arrange
        var entry = new GitStatusEntry("missing/file.cs", 'M', ' ');
        var gitStamp = GitChangesReader.StampOf("/nonexistent-root", entry, GitChangeKind.Modified, (4, 2), statFile: false);
        var expected = GitChangesReader.StampOf("/nonexistent-root", entry, GitChangeKind.Modified, (4, 2), statFile: true);
        var file = new GitChangedFile("missing/file.cs", GitChangeKind.Modified, true, false, 4, 2, false, gitStamp);

        // Act
        var upgraded = GitChangesReader.EnsureDiskStamp("/nonexistent-root", file);
        var alreadyStated = GitChangesReader.EnsureDiskStamp("/nonexistent-root", upgraded);

        // Assert
        await Assert.That(upgraded.Stamp).IsEqualTo(expected);
        await Assert.That(alreadyStated).IsSameReferenceAs(upgraded);
    }

    [Test]
    public async Task GetStatusAsync_RequestsLargerOutputLimitForStatusAndNumstat(CancellationToken cancellationToken)
    {
        // Arrange
        var folder = Environment.CurrentDirectory;
        var git = IGitRunner.Mock();
        int? statusLimit = null;
        int? numstatLimit = null;
        git.RunAsync(Any<string>(), Any<IReadOnlyList<string>>(), Any<CancellationToken>(), Any<TimeSpan?>(), Any<int?>())
            .Returns((string _, IReadOnlyList<string> args, CancellationToken _, TimeSpan? _, int? limit) =>
            {
                if (args[0] == "rev-parse" && args.Contains("--show-toplevel"))
                {
                    return Task.FromResult(new GitResult(0, folder + "\n", false));
                }

                if (args[0] == "status")
                {
                    statusLimit = limit;
                    return Task.FromResult(new GitResult(0, " M a.txt\0", false));
                }

                if (args[0] == "rev-parse" && args.Contains("HEAD"))
                {
                    return Task.FromResult(new GitResult(0, string.Empty, false));
                }

                if (args.Contains("--numstat"))
                {
                    numstatLimit = limit;
                    return Task.FromResult(new GitResult(0, "1\t0\ta.txt\0", false));
                }

                return Task.FromResult(GitResult.Unavailable);
            });
        var reader = new GitChangesReader(git.Object);

        // Act
        var result = await reader.GetStatusAsync(folder, GitChangeScope.All, cancellationToken);

        // Assert
        await Assert.That(result).IsNotNull();
        await Assert.That(result.Files.Where(f => f.Path == "a.txt")).HasSingleItem();
        await Assert.That(statusLimit).IsEqualTo(GitChangesReader.StatusMaxOutputBytes);
        await Assert.That(numstatLimit).IsEqualTo(GitChangesReader.StatusMaxOutputBytes);
    }
}

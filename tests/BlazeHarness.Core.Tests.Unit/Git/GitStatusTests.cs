using BlazeHarness.Core.Git;

namespace BlazeHarness.Core.Tests.Unit.Git;

public sealed class GitStatusTests
{
    private static readonly GitChangedFile A = new("a.txt", GitChangeKind.Modified, false, true, 1, 1, false, "1:2");

    private static readonly GitChangedFile B = new("b.txt", GitChangeKind.Added, true, false, 3, 0, false, "3:4");

    [Fact]
    public void IsSameAs_EqualStatusesWithSeparateLists_ReturnsTrue()
    {
        // Arrange
        var first = new GitStatus("/repo", [A, B], 2, 1, 1);
        var second = new GitStatus("/repo", [A with { }, B with { }], 2, 1, 1);

        // Act
        var result = first.IsSameAs(second);

        // Assert
        result.Should().BeTrue();
    }

    [Fact]
    public void IsSameAs_Null_ReturnsFalse()
    {
        // Arrange
        var status = new GitStatus("/repo", [A], 1, 0, 1);

        // Act
        var result = status.IsSameAs(null);

        // Assert
        result.Should().BeFalse();
    }

    [Fact]
    public void IsSameAs_DifferentRoot_ReturnsFalse()
    {
        // Act
        var result = new GitStatus("/repo", [A], 1, 0, 1).IsSameAs(new GitStatus("/other", [A], 1, 0, 1));

        // Assert
        result.Should().BeFalse();
    }

    [Theory]
    [InlineData(2, 0, 1)]
    [InlineData(1, 1, 1)]
    [InlineData(1, 0, 2)]
    public void IsSameAs_DifferentCount_ReturnsFalse(int all, int staged, int unstaged)
    {
        // Act
        var result = new GitStatus("/repo", [A], 1, 0, 1).IsSameAs(new GitStatus("/repo", [A], all, staged, unstaged));

        // Assert
        result.Should().BeFalse();
    }

    [Fact]
    public void IsSameAs_FileWithDifferentStamp_ReturnsFalse()
    {
        // Act
        var result = new GitStatus("/repo", [A], 1, 0, 1).IsSameAs(new GitStatus("/repo", [A with { Stamp = "9:9" }], 1, 0, 1));

        // Assert
        result.Should().BeFalse();
    }

    [Fact]
    public void IsSameAs_SameFilesInAnotherOrder_ReturnsFalse()
    {
        // Act
        var result = new GitStatus("/repo", [A, B], 2, 1, 1).IsSameAs(new GitStatus("/repo", [B, A], 2, 1, 1));

        // Assert
        result.Should().BeFalse();
    }

    [Fact]
    public void IsSameAs_FewerFiles_ReturnsFalse()
    {
        // Act
        var result = new GitStatus("/repo", [A, B], 2, 1, 1).IsSameAs(new GitStatus("/repo", [A], 2, 1, 1));

        // Assert
        result.Should().BeFalse();
    }

    [Fact]
    public void IsSameAs_DifferentTruncation_ReturnsFalse()
    {
        // Act
        var result = new GitStatus("/repo", [A], 1, 0, 1, IsTruncated: false)
            .IsSameAs(new GitStatus("/repo", [A], 1, 0, 1, IsTruncated: true));

        // Assert
        result.Should().BeFalse();
    }

    [Fact]
    public void StampOf_WithoutStat_UsesGitFieldsWithoutDiskLookup()
    {
        // Arrange
        var entry = new GitStatusEntry("missing/file.cs", 'M', ' ');

        // Act
        var stamp = GitChangesReader.StampOf("/nonexistent-root", entry, GitChangeKind.Modified, (4, 2), statFile: false);

        // Assert
        stamp.Should().StartWith("git:");
        stamp.Should().Contain("Modified");
        stamp.Should().Contain(":4:2");
    }

    [Fact]
    public void EnsureDiskStamp_GitOnlyStamp_UpgradesToMatchStatStamp()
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
        upgraded.Stamp.Should().Be(expected);
        alreadyStated.Should().BeSameAs(upgraded);
    }

    [Fact]
    public async Task GetStatusAsync_RequestsLargerOutputLimitForStatusAndNumstat()
    {
        // Arrange
        var folder = Environment.CurrentDirectory;
        var git = Substitute.For<IGitRunner>();
        int? statusLimit = null;
        int? numstatLimit = null;
        git.RunAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>(), Arg.Any<TimeSpan?>(), Arg.Any<int?>())
            .Returns(call =>
            {
                var args = call.Arg<IReadOnlyList<string>>();
                var limit = call.Arg<int?>();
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
        var reader = new GitChangesReader(git);

        // Act
        var result = await reader.GetStatusAsync(folder, GitChangeScope.All, TestContext.Current.CancellationToken);

        // Assert
        result.Should().NotBeNull();
        result.Files.Should().ContainSingle(f => f.Path == "a.txt");
        statusLimit.Should().Be(GitChangesReader.StatusMaxOutputBytes);
        numstatLimit.Should().Be(GitChangesReader.StatusMaxOutputBytes);
    }
}

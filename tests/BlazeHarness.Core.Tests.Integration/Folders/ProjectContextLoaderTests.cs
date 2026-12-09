using BlazeHarness.Core.Folders;
using BlazeHarness.Tests.Shared;

namespace BlazeHarness.Core.Tests.Integration.Folders;

internal sealed class ProjectContextLoaderTests : IDisposable
{
    private readonly TempFolder _temp = new("bh-agents-");

    public static bool IsWindows => OperatingSystem.IsWindows();

    public void Dispose()
    {
        _temp.Dispose();
    }

    [Test]
    public async Task LoadAsync_NoGitRepoAndFileInFolder_LoadsIt(CancellationToken cancellationToken)
    {
        // Arrange
        var folder = Dir("app");
        Write(folder, "AGENTS.md", "rules");

        // Act
        var context = await ProjectContextLoader.LoadAsync(folder, cancellationToken);

        // Assert
        await Assert.That(context.Files).HasSingleItem();
        await Assert.That(context.Files[0]).IsEqualTo(new ProjectFile(Path.Combine(folder, "AGENTS.md"), "rules", false));
    }

    [Test]
    public async Task LoadAsync_NoGitRepoAndFileOnlyInParent_LoadsNothing(CancellationToken cancellationToken)
    {
        // Arrange
        Write(Dir("parent"), "AGENTS.md", "parent rules");
        var folder = Dir("parent/app");

        // Act
        var context = await ProjectContextLoader.LoadAsync(folder, cancellationToken);

        // Assert
        await Assert.That(context.Files).IsEmpty();
    }

    [Test]
    public async Task LoadAsync_InsideGitRepo_LoadsFromRepoRootDownToTheFolderWithTheNearestLast(CancellationToken cancellationToken)
    {
        // Arrange
        var repo = Dir("repo");
        Dir("repo/.git");
        Write(repo, "AGENTS.md", "root rules");
        Write(Dir("repo/packages"), "AGENTS.md", "packages rules");
        var folder = Dir("repo/packages/web");
        Write(folder, "AGENTS.md", "web rules");

        // Act
        var context = await ProjectContextLoader.LoadAsync(folder, cancellationToken);

        // Assert
        string[] expected = ["root rules", "packages rules", "web rules"];
        await Assert.That(context.Files.Select(f => f.Content)).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    [Test]
    public async Task LoadAsync_NestedRepoWithAGitFile_StopsAtTheNearestRoot(CancellationToken cancellationToken)
    {
        // Arrange
        Dir("outer/.git");
        Write(Dir("outer"), "AGENTS.md", "outer rules");
        var inner = Dir("outer/vendor/lib");
        Write(inner, ".git", "gitdir: ../../.git/modules/lib");
        Write(inner, "AGENTS.md", "lib rules");

        // Act
        var context = await ProjectContextLoader.LoadAsync(inner, cancellationToken);

        // Assert
        string[] expected = ["lib rules"];
        await Assert.That(context.Files.Select(f => f.Content)).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    [Test]
    public async Task LoadAsync_EmptyFile_IsSkipped(CancellationToken cancellationToken)
    {
        // Arrange
        var folder = Dir("app");
        Write(folder, "AGENTS.md", "  \n");

        // Act
        var context = await ProjectContextLoader.LoadAsync(folder, cancellationToken);

        // Assert
        await Assert.That(context.Files).IsEmpty();
    }

    [Test]
    public async Task LoadAsync_FileLargerThanTheCap_IsCutOff(CancellationToken cancellationToken)
    {
        // Arrange
        var folder = Dir("app");
        Write(folder, "AGENTS.md", new string('a', ProjectContextLoader.MaxBytes + 100));

        // Act
        var context = await ProjectContextLoader.LoadAsync(folder, cancellationToken);

        // Assert
        var file = await Assert.That(context.Files).HasSingleItem();
        await Assert.That(file.Truncated).IsTrue();
        await Assert.That(file.Content.Length).IsEqualTo(ProjectContextLoader.MaxBytes);
    }

    [Test]
    public async Task LoadAsync_NearestFileUsesTheWholeBudget_OuterFileIsListedWithoutText(CancellationToken cancellationToken)
    {
        // Arrange
        Dir("repo/.git");
        Write(Dir("repo"), "AGENTS.md", "outer");
        var folder = Dir("repo/app");
        Write(folder, "AGENTS.md", new string('a', ProjectContextLoader.MaxBytes));

        // Act
        var context = await ProjectContextLoader.LoadAsync(folder, cancellationToken);

        // Assert
        await Assert.That(context.Files).Count().IsEqualTo(2);
        await Assert.That(context.Files[0]).IsEqualTo(new ProjectFile(Path.Combine(_temp.Root, "repo", "AGENTS.md"), string.Empty, true));
        await Assert.That(context.Files[1].Truncated).IsFalse();
    }

    [Test]

    [SkipUnless(SymlinkSupport.Reason, nameof(SymlinkSupport.CanCreate), typeof(SymlinkSupport))]
    public async Task LoadAsync_LinkToAFileInsideTheRepo_IsFollowed(CancellationToken cancellationToken)
    {
        // Arrange
        var repo = Dir("repo");
        Dir("repo/.git");
        Write(repo, "CLAUDE.md", "shared rules");
        File.CreateSymbolicLink(Path.Combine(repo, "AGENTS.md"), Path.Combine(repo, "CLAUDE.md"));

        // Act
        var context = await ProjectContextLoader.LoadAsync(repo, cancellationToken);

        // Assert
        await Assert.That(context.Files).HasSingleItem();
        await Assert.That(context.Files[0].Content).IsEqualTo("shared rules");
    }

    [Test]

    [SkipUnless(SymlinkSupport.Reason, nameof(SymlinkSupport.CanCreate), typeof(SymlinkSupport))]
    public async Task LoadAsync_LinkToAFileOutsideTheRepo_IsIgnored(CancellationToken cancellationToken)
    {
        // Arrange
        var secret = Dir("elsewhere");
        Write(secret, "notes.md", "private");
        var repo = Dir("repo");
        Dir("repo/.git");
        File.CreateSymbolicLink(Path.Combine(repo, "AGENTS.md"), Path.Combine(secret, "notes.md"));

        // Act
        var context = await ProjectContextLoader.LoadAsync(repo, cancellationToken);

        // Assert
        await Assert.That(context.Files).IsEmpty();
    }

    [Test]

    [SkipUnless(SymlinkSupport.Reason, nameof(SymlinkSupport.CanCreate), typeof(SymlinkSupport))]
    public async Task LoadAsync_BrokenLink_IsIgnored(CancellationToken cancellationToken)
    {
        // Arrange
        var folder = Dir("app");
        File.CreateSymbolicLink(Path.Combine(folder, "AGENTS.md"), Path.Combine(folder, "missing.md"));

        // Act
        var context = await ProjectContextLoader.LoadAsync(folder, cancellationToken);

        // Assert
        await Assert.That(context.Files).IsEmpty();
    }

    [Test]
    [SkipWhen("Named pipes are a Unix feature.", nameof(IsWindows))]
    [Timeout(10_000)]
    public async Task LoadAsync_NamedPipeNamedAgentsMd_IsIgnoredWithoutBlocking(CancellationToken cancellationToken)
    {
        // Arrange
        var folder = Dir("app");
        using var mkfifo = System.Diagnostics.Process.Start("/usr/bin/mkfifo", Path.Combine(folder, "AGENTS.md"));
        await mkfifo.WaitForExitAsync(cancellationToken);

        // Act
        var context = await ProjectContextLoader.LoadAsync(folder, cancellationToken);

        // Assert
        await Assert.That(context.Files).IsEmpty();
    }

    private static void Write(string directory, string name, string content)
    {
        File.WriteAllText(Path.Combine(directory, name), content);
    }

    private string Dir(string relative)
    {
        var path = Path.Combine(_temp.Root, relative);
        Directory.CreateDirectory(path);
        return path;
    }
}

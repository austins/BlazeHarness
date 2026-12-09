using BlazeHarness.Core.Tools.Files;
using BlazeHarness.Tests.Shared;

namespace BlazeHarness.Core.Tests.Integration.Tools.Files;

internal sealed class RootWalkerTests : IDisposable
{
    private readonly TempRoot _root = new();

    public void Dispose()
    {
        _root.Dispose();
    }

    [Test]
    public async Task Walk_Recursive_ListsFoldersBeforeTheirContentsSortedByName()
    {
        // Arrange
        _root.Write("b/z.txt", "x");
        _root.Write("b/a.txt", "x");
        _root.Write("a.txt", "x");

        // Act
        var result = Walk(_root.Root, recursive: true, respectIgnore: true);

        // Assert
        await Assert.That(result).IsEquivalentTo(["a.txt", "b", "b/a.txt", "b/z.txt"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Walk_NotRecursive_ListsOnlyTheStartFolder()
    {
        // Arrange
        _root.Write("b/a.txt", "x");
        _root.Write("a.txt", "x");

        // Act
        var result = Walk(_root.Root, recursive: false, respectIgnore: true);

        // Assert
        await Assert.That(result).IsEquivalentTo(["a.txt", "b"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Walk_StartBelowTheRoot_AppliesTheIgnoreFilesAboveIt()
    {
        // Arrange
        _root.Write(".gitignore", "*.log\n");
        _root.Write("src/app.log", "x");
        _root.Write("src/app.cs", "x");

        // Act
        var result = Walk(Path.Combine(_root.Root, "src"), recursive: true, respectIgnore: true);

        // Assert
        await Assert.That(result).IsEquivalentTo(["src/app.cs"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Walk_IgnoreFilesNotRespected_ListsIgnoredEntriesButNotGit()
    {
        // Arrange
        _root.Write(".gitignore", "*.log\n");
        _root.Write(".git/config", "x");
        _root.Write("app.log", "x");

        // Act
        var result = Walk(_root.Root, recursive: true, respectIgnore: false);

        // Assert
        await Assert.That(result).IsEquivalentTo([".gitignore", "app.log"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Walk_NestedIgnoreFile_AppliesOnlyInsideItsFolder()
    {
        // Arrange
        _root.Write("a/.gitignore", "gen.cs\n");
        _root.Write("a/gen.cs", "x");
        _root.Write("b/gen.cs", "x");

        // Act
        var result = Walk(_root.Root, recursive: true, respectIgnore: true);

        // Assert
        await Assert.That(result).IsEquivalentTo(["a", "a/.gitignore", "b", "b/gen.cs"], CollectionOrdering.Matching);
    }

    [Test]

    [SkipUnless(SymlinkSupport.Reason, nameof(SymlinkSupport.CanCreate), typeof(SymlinkSupport))]
    public async Task Walk_LinkedFolder_IsListedButNotEntered(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write("real/inner.txt", "x");
        Directory.CreateSymbolicLink(Path.Combine(_root.Root, "link"), Path.Combine(_root.Root, "real"));

        // Act
        var entries = RootWalker.Walk(_root.Context, _root.Root, recursive: true, respectIgnore: true, cancellationToken).ToList();

        // Assert
        await Assert.That(entries.Select(e => e.RelativePath)).IsEquivalentTo(["link", "real", "real/inner.txt"], CollectionOrdering.Matching);
        await Assert.That(entries[0].IsLink).IsTrue();
    }

    private List<string> Walk(string start, bool recursive, bool respectIgnore)
    {
        return [.. RootWalker.Walk(_root.Context, start, recursive, respectIgnore, TestContext.Current!.Execution.CancellationToken).Select(e => e.RelativePath)];
    }
}

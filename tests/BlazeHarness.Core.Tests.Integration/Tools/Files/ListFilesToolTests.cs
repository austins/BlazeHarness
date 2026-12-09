using BlazeHarness.Core.Permissions;
using BlazeHarness.Core.Tools;
using BlazeHarness.Core.Tools.Files;
using BlazeHarness.Tests.Shared;

namespace BlazeHarness.Core.Tests.Integration.Tools.Files;

internal sealed class ListFilesToolTests : IDisposable
{
    private readonly TempRoot _root = new();
    private readonly ListFilesTool _sut = new();

    public void Dispose()
    {
        _root.Dispose();
    }

    [Test]
    public async Task ExecuteAsync_NoArguments_ListsTheTopLevelOnlyWithFoldersMarked()
    {
        // Arrange
        _root.Write("b.txt", "x");
        _root.Write("a.txt", "x");
        _root.Write("src/deep.cs", "x");

        // Act
        var result = await RunAsync(new { });

        // Assert
        await Assert.That(Lines(result)).IsEquivalentTo(["a.txt", "b.txt", "src/"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task ExecuteAsync_PatternWithoutSlash_MatchesAtAnyDepth()
    {
        // Arrange
        _root.Write("Program.cs", "x");
        _root.Write("src/app/Service.cs", "x");
        _root.Write("src/readme.md", "x");

        // Act
        var result = await RunAsync(new { pattern = "*.cs" });

        // Assert
        await Assert.That(Lines(result)).IsEquivalentTo(["Program.cs", "src/app/Service.cs"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task ExecuteAsync_PatternWithSlash_IsRelativeToThePath()
    {
        // Arrange
        _root.Write("src/a.ts", "x");
        _root.Write("src/inner/b.ts", "x");
        _root.Write("other/c.ts", "x");

        // Act
        var result = await RunAsync(new { path = "src", pattern = "inner/*.ts" });

        // Assert
        await Assert.That(Lines(result)).IsEquivalentTo(["src/inner/b.ts"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task ExecuteAsync_Gitignore_HidesIgnoredFilesAndFolders()
    {
        // Arrange
        _root.Write(".gitignore", "bin/\n*.log\n!keep.log\n");
        _root.Write("bin/out.dll", "x");
        _root.Write("run.log", "x");
        _root.Write("keep.log", "x");
        _root.Write("src/code.cs", "x");
        _root.Write("src/.gitignore", "generated.cs\n");
        _root.Write("src/generated.cs", "x");

        // Act
        var result = await RunAsync(new { recursive = true });

        // Assert
        await Assert.That(Lines(result)).IsEquivalentTo([".gitignore", "keep.log", "src/", "src/.gitignore", "src/code.cs"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task ExecuteAsync_IncludeIgnored_ListsThemAgain()
    {
        // Arrange
        _root.Write(".gitignore", "bin/\n");
        _root.Write("bin/out.dll", "x");

        // Act
        var result = await RunAsync(new { recursive = true, include_ignored = true });

        // Assert
        await Assert.That(Lines(result)).Contains("bin/out.dll");
    }

    [Test]
    public async Task ExecuteAsync_GitFolder_IsAlwaysSkipped()
    {
        // Arrange
        _root.Write(".git/config", "x");
        _root.Write("a.txt", "x");

        // Act
        var result = await RunAsync(new { recursive = true, include_ignored = true });

        // Assert
        await Assert.That(Lines(result)).IsEquivalentTo(["a.txt"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task ExecuteAsync_ProtectedFolder_IsNotListedOrEntered(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write("keys/id_rsa", "x");
        _root.Write("a.txt", "x");
        var context = _root.Context.WithSensitive(new SensitivePaths([Path.Combine(_root.Root, "keys")]));

        // Act
        var result = await _sut.ExecuteAsync(TempRoot.Args(new { recursive = true, include_ignored = true }), context, cancellationToken);

        // Assert
        await Assert.That(Lines(result)).IsEquivalentTo(["a.txt"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task ExecuteAsync_FileTheUserRefuses_IsNotListed(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write(".env", "x");
        _root.Write("a.txt", "x");
        var context = _root.Context.WithRefused(new RefusedPaths([new PermissionRule(RuleTarget.FilePath, PermissionVerdict.Deny, "**/.env")], _root.Root));

        // Act
        var result = await _sut.ExecuteAsync(TempRoot.Args(new { include_ignored = true }), context, cancellationToken);

        // Assert
        await Assert.That(Lines(result)).IsEquivalentTo(["a.txt"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task ExecuteAsync_MoreThanTheLimit_StopsAndSaysSo()
    {
        // Arrange
        for (var i = 0; i < 5; i++)
        {
            _root.Write($"f{i}.txt", "x");
        }

        // Act
        var result = await RunAsync(new { max_results = 3 });

        // Assert
        await Assert.That(Lines(result)).Count().IsEqualTo(4);
        await Assert.That(result.Output).EndsWith("[Showing the first 3 entries. Use a narrower path or pattern to see the rest.]");
    }

    [Test]

    [SkipUnless(SymlinkSupport.Reason, nameof(SymlinkSupport.CanCreate), typeof(SymlinkSupport))]
    public async Task ExecuteAsync_SymlinkedFolder_IsListedButNotEntered()
    {
        // Arrange
        _root.Write("real/inner.txt", "x");
        Directory.CreateSymbolicLink(Path.Combine(_root.Root, "alias"), Path.Combine(_root.Root, "real"));

        // Act
        var result = await RunAsync(new { recursive = true });

        // Assert
        await Assert.That(Lines(result)).IsEquivalentTo(["alias/", "real/", "real/inner.txt"], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments("empty", "[The folder is empty.]")]
    [Arguments("missing", "does not exist")]
    [Arguments("../outside", "outside the working folder")]
    public async Task ExecuteAsync_EmptyMissingOrOutside_SaysSo(string path, string message)
    {
        // Arrange
        Directory.CreateDirectory(Path.Combine(_root.Root, "empty"));

        // Act
        var result = await RunAsync(new { path });

        // Assert
        await Assert.That(result.Output).Contains(message);
    }

    [Test]
    public async Task ExecuteAsync_PatternMatchesNothing_SaysSo()
    {
        // Arrange
        _root.Write("a.txt", "x");

        // Act
        var result = await RunAsync(new { pattern = "*.zzz" });

        // Assert
        await Assert.That(result).IsEqualTo(ToolResult.Ok("[Nothing matches the pattern.]"));
    }

    private static string[] Lines(ToolResult result)
    {
        return result.Output.Split('\n');
    }

    private Task<ToolResult> RunAsync(object args)
    {
        return _sut.ExecuteAsync(TempRoot.Args(args), _root.Context, TestContext.Current!.Execution.CancellationToken);
    }
}

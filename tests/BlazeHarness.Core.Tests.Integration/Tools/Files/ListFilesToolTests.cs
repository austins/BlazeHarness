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
    public async Task ExecuteAsync_NoArguments_ListsTheTopLevelOnlyWithFoldersMarked(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write("b.txt", "x");
        _root.Write("a.txt", "x");
        _root.Write("src/deep.cs", "x");

        // Act
        var result = await RunAsync(new { }, cancellationToken);

        // Assert
        await Assert.That(Lines(result)).IsEquivalentTo(["a.txt", "b.txt", "src/"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task ExecuteAsync_PatternWithoutSlash_MatchesAtAnyDepth(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write("Program.cs", "x");
        _root.Write("src/app/Service.cs", "x");
        _root.Write("src/readme.md", "x");

        // Act
        var result = await RunAsync(new { pattern = "*.cs" }, cancellationToken);

        // Assert
        await Assert.That(Lines(result)).IsEquivalentTo(["Program.cs", "src/app/Service.cs"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task ExecuteAsync_PatternWithSlash_IsRelativeToThePath(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write("src/a.ts", "x");
        _root.Write("src/inner/b.ts", "x");
        _root.Write("other/c.ts", "x");

        // Act
        var result = await RunAsync(new { path = "src", pattern = "inner/*.ts" }, cancellationToken);

        // Assert
        await Assert.That(Lines(result)).IsEquivalentTo(["src/inner/b.ts"]);
    }

    [Test]
    public async Task ExecuteAsync_Gitignore_HidesIgnoredFilesAndFolders(CancellationToken cancellationToken)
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
        var result = await RunAsync(new { recursive = true }, cancellationToken);

        // Assert
        await Assert.That(Lines(result)).IsEquivalentTo([".gitignore", "keep.log", "src/", "src/.gitignore", "src/code.cs"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task ExecuteAsync_IncludeIgnored_ListsThemAgain(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write(".gitignore", "bin/\n");
        _root.Write("bin/out.dll", "x");

        // Act
        var result = await RunAsync(new { recursive = true, include_ignored = true }, cancellationToken);

        // Assert
        await Assert.That(Lines(result)).Contains("bin/out.dll");
    }

    [Test]
    public async Task ExecuteAsync_GitFolder_IsAlwaysSkipped(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write(".git/config", "x");
        _root.Write("a.txt", "x");

        // Act
        var result = await RunAsync(new { recursive = true, include_ignored = true }, cancellationToken);

        // Assert
        await Assert.That(Lines(result)).IsEquivalentTo(["a.txt"]);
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
        await Assert.That(Lines(result)).IsEquivalentTo(["a.txt"]);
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
        await Assert.That(Lines(result)).IsEquivalentTo(["a.txt"]);
    }

    [Test]
    public async Task ExecuteAsync_MoreThanTheLimit_StopsAndSaysSo(CancellationToken cancellationToken)
    {
        // Arrange
        for (var i = 0; i < 5; i++)
        {
            _root.Write($"f{i}.txt", "x");
        }

        // Act
        var result = await RunAsync(new { max_results = 3 }, cancellationToken);

        // Assert
        await Assert.That(Lines(result)).Count().IsEqualTo(4);
        await Assert.That(result.Output).EndsWith("[Showing the first 3 entries. Use a narrower path or pattern to see the rest.]");
    }

    [Test]
    [SkipUnless(SymlinkSupport.Reason, nameof(SymlinkSupport.CanCreate), typeof(SymlinkSupport))]
    public async Task ExecuteAsync_SymlinkedFolder_IsListedButNotEntered(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write("real/inner.txt", "x");
        Directory.CreateSymbolicLink(Path.Combine(_root.Root, "alias"), Path.Combine(_root.Root, "real"));

        // Act
        var result = await RunAsync(new { recursive = true }, cancellationToken);

        // Assert
        await Assert.That(Lines(result)).IsEquivalentTo(["alias/", "real/", "real/inner.txt"], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments("empty", "[The folder is empty.]")]
    [Arguments("missing", "does not exist")]
    [Arguments("../outside", "outside the working folder")]
    public async Task ExecuteAsync_EmptyMissingOrOutside_SaysSo(string path, string message, CancellationToken cancellationToken)
    {
        // Arrange
        Directory.CreateDirectory(Path.Combine(_root.Root, "empty"));

        // Act
        var result = await RunAsync(new { path }, cancellationToken);

        // Assert
        await Assert.That(result.Output).Contains(message);
    }

    [Test]
    public async Task ExecuteAsync_PatternMatchesNothing_SaysSo(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write("a.txt", "x");

        // Act
        var result = await RunAsync(new { pattern = "*.zzz" }, cancellationToken);

        // Assert
        await Assert.That(result).IsEqualTo(ToolResult.Ok("[Nothing matches the pattern.]"));
    }

    private static string[] Lines(ToolResult result)
    {
        return result.Output.Split('\n');
    }

    private Task<ToolResult> RunAsync(object args, CancellationToken cancellationToken)
    {
        return _sut.ExecuteAsync(TempRoot.Args(args), _root.Context, cancellationToken);
    }
}

using BlazeHarness.Core.Permissions;
using BlazeHarness.Core.Tools.Shell;
using BlazeHarness.Tests.Shared;

namespace BlazeHarness.Core.Tests.Integration.Tools.Shell;

internal sealed class RefusedFilesTests : IDisposable
{
    private readonly TempRoot _root = new();

    public void Dispose()
    {
        _root.Dispose();
    }

    [Test]
    public async Task TryFind_RefusedFilesAtAnyDepth_AreFound(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write(".env", "x");
        _root.Write("api/deep/.env", "x");
        _root.Write("readme.txt", "x");
        var context = _root.Context.WithRefused(Refuse("**/.env"));

        // Act
        var complete = RefusedFiles.TryFind(context, 100, 10, out var paths, out _, cancellationToken);

        // Assert
        await Assert.That(complete).IsTrue();
        await Assert.That(paths).IsEquivalentTo([Path.Combine(_root.Root, ".env"), Path.Combine(_root.Root, "api", "deep", ".env")]);
    }

    [Test]
    public async Task TryFind_RefusedFolder_IsListedWithoutWhatIsInsideIt(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write("secrets/a.txt", "x");
        _root.Write("secrets/b.txt", "x");
        var context = _root.Context.WithRefused(Refuse("secrets", "secrets/**"));

        // Act
        var complete = RefusedFiles.TryFind(context, 100, 10, out var paths, out _, cancellationToken);

        // Assert
        await Assert.That(complete).IsTrue();
        var single = await Assert.That(paths).HasSingleItem();
        await Assert.That(single).IsEqualTo(Path.Combine(_root.Root, "secrets"));
    }

    [Test]
    public async Task TryFind_MoreEntriesThanTheLimit_ReportsAnIncompleteList(CancellationToken cancellationToken)
    {
        // Arrange
        for (var i = 0; i < 5; i++)
        {
            _root.Write($"f{i}.txt", "x");
        }

        var context = _root.Context.WithRefused(Refuse("**/.env"));

        // Act
        var complete = RefusedFiles.TryFind(context, 3, 10, out _, out var tooBroad, cancellationToken);

        // Assert
        await Assert.That(complete).IsFalse();
        await Assert.That(tooBroad).IsEqualTo("**/.env");
    }

    [Test]
    public async Task TryFind_MorePathsThanTheLimit_ReportsAnIncompleteList(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write("a.env", "x");
        _root.Write("b.env", "x");
        var context = _root.Context.WithRefused(Refuse("**/*.env"));

        // Act
        var complete = RefusedFiles.TryFind(context, 100, 1, out _, out var tooBroad, cancellationToken);

        // Assert
        await Assert.That(complete).IsFalse();
        await Assert.That(tooBroad).IsEqualTo("**/*.env");
    }

    [Test]
    public async Task TryFind_ProtectedFolder_IsNotWalked(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write(".keys/.env", "x");
        var context = _root.Context
            .WithRefused(Refuse("**/.env"))
            .WithSensitive(new SensitivePaths([Path.Combine(_root.Root, ".keys")]));

        // Act
        var complete = RefusedFiles.TryFind(context, 100, 10, out var paths, out _, cancellationToken);

        // Assert
        await Assert.That(complete).IsTrue();
        await Assert.That(paths).IsEmpty();
    }

    [Test]
    public async Task TryFind_ApprovedReadFolder_IsLookedInToo(CancellationToken cancellationToken)
    {
        // Arrange
        using var other = new TempFolder("bh-read-");
        var secret = Path.Combine(other.Root, "keys", ".env");
        Directory.CreateDirectory(Path.GetDirectoryName(secret)!);
        await File.WriteAllTextAsync(secret, "x", cancellationToken);
        var context = _root.Context.WithShellReadFolders([other.Root]).WithRefused(Refuse("**/.env"));

        // Act
        var complete = RefusedFiles.TryFind(context, 100, 10, out var paths, out _, cancellationToken);

        // Assert
        await Assert.That(complete).IsTrue();
        var single = await Assert.That(paths).HasSingleItem();
        await Assert.That(single).IsEqualTo(secret);
    }

    [Test]
    public async Task TryFind_ReadFolderInsideTheWorkingFolder_IsNotCountedTwice(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write("api/a.txt", "x");
        var context = _root.Context.WithShellReadFolders([Path.Combine(_root.Root, "api")]).WithRefused(Refuse("**/.env"));

        // Act: the working folder holds the api folder, its file and nothing else, so two entries fit.
        var complete = RefusedFiles.TryFind(context, 2, 10, out _, out _, cancellationToken);

        // Assert
        await Assert.That(complete).IsTrue();
    }

    [Test]

    [SkipUnless(SymlinkSupport.Reason, nameof(SymlinkSupport.CanCreate), typeof(SymlinkSupport))]
    public async Task TryFind_FolderLink_IsNotFollowed(CancellationToken cancellationToken)
    {
        // Arrange
        using var other = new TempFolder("bh-link-");
        await File.WriteAllTextAsync(Path.Combine(other.Root, ".env"), "x", cancellationToken);
        Directory.CreateSymbolicLink(Path.Combine(_root.Root, "link"), other.Root);
        var context = _root.Context.WithRefused(Refuse("**/.env"));

        // Act
        var complete = RefusedFiles.TryFind(context, 100, 10, out var paths, out _, cancellationToken);

        // Assert
        await Assert.That(complete).IsTrue();
        await Assert.That(paths).IsEmpty();
    }

    [Test]
    public async Task TryFind_LiteralPathOutsideTheFolders_IsFound(CancellationToken cancellationToken)
    {
        // Arrange
        using var other = new TempFolder("bh-literal-");
        var secret = Path.Combine(other.Root, "creds.json");
        await File.WriteAllTextAsync(secret, "x", cancellationToken);
        var context = _root.Context.WithRefused(Refuse(secret));

        // Act
        var complete = RefusedFiles.TryFind(context, 0, 10, out var paths, out _, cancellationToken);

        // Assert
        await Assert.That(complete).IsTrue();
        var single = await Assert.That(paths).HasSingleItem();
        await Assert.That(single).IsEqualTo(secret);
    }

    [Test]
    public async Task TryFind_EverythingInAFolder_ListsTheFolderWithoutLookingInside(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write("node_modules/a/index.js", "x");
        _root.Write("node_modules/b/index.js", "x");
        var context = _root.Context.WithRefused(Refuse("node_modules/**"));

        // Act
        var complete = RefusedFiles.TryFind(context, 0, 10, out var paths, out _, cancellationToken);

        // Assert
        await Assert.That(complete).IsTrue();
        var single = await Assert.That(paths).HasSingleItem();
        await Assert.That(single).IsEqualTo(Path.Combine(_root.Root, "node_modules"));
    }

    [Test]
    public async Task TryFind_PatternWithoutDoubleStar_LooksNoDeeperThanItCanMatch(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write("a.pem", "x");
        _root.Write("deep/b.pem", "x");
        _root.Write("deep/c.txt", "x");
        var context = _root.Context.WithRefused(Refuse("*.pem"));

        // Act: the working folder itself holds two entries, so a search that went deeper would pass the limit.
        var complete = RefusedFiles.TryFind(context, 2, 10, out var paths, out _, cancellationToken);

        // Assert
        await Assert.That(complete).IsTrue();
        var single = await Assert.That(paths).HasSingleItem();
        await Assert.That(single).IsEqualTo(Path.Combine(_root.Root, "a.pem"));
    }

    [Test]
    public async Task TryFind_PatternUnderAFixedFolder_LooksOnlyInThatFolder(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write("config/app.json", "x");
        _root.Write("config/readme.txt", "x");
        _root.Write("other/app.json", "x");
        _root.Write("other/more.json", "x");
        var context = _root.Context.WithRefused(Refuse("config/*.json"));

        // Act: only the config folder's two entries may be looked at.
        var complete = RefusedFiles.TryFind(context, 2, 10, out var paths, out _, cancellationToken);

        // Assert
        await Assert.That(complete).IsTrue();
        var single = await Assert.That(paths).HasSingleItem();
        await Assert.That(single).IsEqualTo(Path.Combine(_root.Root, "config", "app.json"));
    }

    [Test]
    public async Task TryFind_ParentFolderPattern_DoesNotRefuseTheParent(CancellationToken cancellationToken)
    {
        // Arrange
        var context = _root.Context.WithRefused(Refuse("../**"));

        // Act
        var complete = RefusedFiles.TryFind(context, 100, 10, out var paths, out _, cancellationToken);

        // Assert
        await Assert.That(complete).IsTrue();
        await Assert.That(paths).IsEmpty();
    }

    [Test]
    public async Task TryFind_NothingRefusesAFile_FindsNothing(CancellationToken cancellationToken)
    {
        // Arrange
        _root.Write(".env", "x");

        // Act
        var complete = RefusedFiles.TryFind(_root.Context, 100, 10, out var paths, out _, cancellationToken);

        // Assert
        await Assert.That(complete).IsTrue();
        await Assert.That(paths).IsEmpty();
    }

    private RefusedPaths Refuse(params string[] patterns)
    {
        return new RefusedPaths([.. patterns.Select(p => new PermissionRule(RuleTarget.FilePath, PermissionVerdict.Deny, p))], _root.Root);
    }
}

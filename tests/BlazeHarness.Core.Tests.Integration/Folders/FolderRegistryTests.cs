using BlazeHarness.Core.Folders;
using BlazeHarness.Tests.Shared;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace BlazeHarness.Core.Tests.Integration.Folders;

internal sealed class FolderRegistryTests : IDisposable
{
    private readonly TempFolder _temp = new("bh-folders-");
    private readonly string _home;
    private readonly AppPaths _paths;
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
    private readonly FolderRegistry _sut;

    public FolderRegistryTests()
    {
        _home = Path.Combine(_temp.Root, "home");
        Directory.CreateDirectory(_home);
        _paths = new AppPaths(Path.Combine(_temp.Root, "data"), _home);
        _sut = Create();
    }

    public void Dispose()
    {
        _sut.Dispose();
        _temp.Dispose();
    }

    [Test]
    public async Task OpenAsync_ExistingFolder_IsListedWithItsNameAndSaved(CancellationToken cancellationToken)
    {
        // Arrange
        var project = MakeFolder("my-project");

        // Act
        var result = await _sut.OpenAsync(project, cancellationToken);

        // Assert
        await Assert.That(result.Error).IsEqualTo(FolderError.None);
        await Assert.That(result.Folder!.Name).IsEqualTo("my-project");
        var listed = await Assert.That(_sut.List()).HasSingleItem();
        await Assert.That(listed).IsEqualTo(result.Folder);
        await Assert.That(File.Exists(_paths.FoldersFile)).IsTrue();
    }

    [Test]
    public async Task OpenAsync_HomeFolderItself_IsRefused(CancellationToken cancellationToken)
    {
        // Act
        var result = await _sut.OpenAsync(_home, cancellationToken);

        // Assert
        await Assert.That(result).IsEqualTo(new OpenFolderResult(null, FolderError.NotAllowed));
        await Assert.That(_sut.List()).IsEmpty();
    }

    [Test]
    public async Task OpenAsync_TildeForTheHomeFolder_IsRefused(CancellationToken cancellationToken)
    {
        // Act
        var result = await _sut.OpenAsync("~", cancellationToken);

        // Assert
        await Assert.That(result.Error).IsEqualTo(FolderError.NotAllowed);
    }

    [Test]
    public async Task OpenAsync_FileSystemRoot_IsRefused(CancellationToken cancellationToken)
    {
        // Act
        var result = await _sut.OpenAsync(Path.GetPathRoot(_temp.Root), cancellationToken);

        // Assert
        await Assert.That(result.Error).IsEqualTo(FolderError.NotAllowed);
    }

    [Test]
    [Arguments("")]
    [Arguments("keys")]
    public async Task OpenAsync_AppDataFolderOrInsideIt_IsRefused(string inside, CancellationToken cancellationToken)
    {
        // Arrange
        var folder = Path.Combine(_paths.Home, inside);
        Directory.CreateDirectory(folder);

        // Act
        var result = await _sut.OpenAsync(folder, cancellationToken);

        // Assert
        await Assert.That(result.Error).IsEqualTo(FolderError.NotAllowed);
    }

    [Test]
    public async Task OpenAsync_SameFolderTwiceWithATrailingSeparator_IsOneEntryOpenedAgain(CancellationToken cancellationToken)
    {
        // Arrange
        var project = MakeFolder("app");
        var first = await _sut.OpenAsync(project, cancellationToken);
        _time.Advance(TimeSpan.FromHours(1));

        // Act
        var second = await _sut.OpenAsync(project + Path.DirectorySeparatorChar, cancellationToken);

        // Assert
        await Assert.That(_sut.List()).HasSingleItem();
        await Assert.That(second.Folder!.Path).IsEqualTo(first.Folder!.Path);
        await Assert.That(second.Folder.LastOpenedAt).IsEqualTo(first.Folder.LastOpenedAt.AddHours(1));
    }

    [Test]

    [SkipUnless(SymlinkSupport.Reason, nameof(SymlinkSupport.CanCreate), typeof(SymlinkSupport))]
    public async Task OpenAsync_FolderReachedThroughALink_IsTheSameEntryAsTheRealFolder(CancellationToken cancellationToken)
    {
        // Arrange
        var real = MakeFolder("real");
        var link = Path.Combine(_temp.Root, "link");
        CreateLink(link, real);
        await _sut.OpenAsync(real, cancellationToken);

        // Act
        var viaLink = await _sut.OpenAsync(link, cancellationToken);

        // Assert
        await Assert.That(_sut.List()).HasSingleItem();
        await Assert.That(viaLink.Folder!.Path).IsEqualTo(_sut.Find(real)!.Path);
    }

    [Test]

    [SkipUnless(SymlinkSupport.Reason, nameof(SymlinkSupport.CanCreate), typeof(SymlinkSupport))]
    public async Task OpenAsync_TypedLinkName_IsUsedAsTheDisplayName(CancellationToken cancellationToken)
    {
        // Arrange
        var real = MakeFolder("some-long-checkout-name");
        var link = Path.Combine(_temp.Root, "short");
        CreateLink(link, real);

        // Act
        var result = await _sut.OpenAsync(link, cancellationToken);

        // Assert
        await Assert.That(result.Folder!.Name).IsEqualTo("short");
    }

    [Test]
    public async Task OpenAsync_TildePath_MeansTheHomeFolder(CancellationToken cancellationToken)
    {
        // Arrange
        Directory.CreateDirectory(Path.Combine(_home, "code"));

        // Act
        var result = await _sut.OpenAsync("~/code", cancellationToken);

        // Assert
        await Assert.That(result.Folder!.Name).IsEqualTo("code");
    }

    [Test]
    [Arguments("", FolderError.Empty)]
    [Arguments("relative/path", FolderError.NotAbsolute)]
    public async Task OpenAsync_UnusablePath_ReportsTheProblemAndSavesNothing(string typed, FolderError expected, CancellationToken cancellationToken)
    {
        // Act
        var result = await _sut.OpenAsync(typed, cancellationToken);

        // Assert
        await Assert.That(result.Folder).IsNull();
        await Assert.That(result.Error).IsEqualTo(expected);
        await Assert.That(_sut.List()).IsEmpty();
    }

    [Test]
    public async Task OpenAsync_MissingPath_ReportsNotFound(CancellationToken cancellationToken)
    {
        // Act
        var result = await _sut.OpenAsync(Path.Combine(_temp.Root, "nope"), cancellationToken);

        // Assert
        await Assert.That(result.Error).IsEqualTo(FolderError.NotFound);
    }

    [Test]
    public async Task OpenAsync_PathOfAFile_ReportsNotAFolder(CancellationToken cancellationToken)
    {
        // Arrange
        var file = Path.Combine(_temp.Root, "file.txt");
        await File.WriteAllTextAsync(file, "x", cancellationToken);

        // Act
        var result = await _sut.OpenAsync(file, cancellationToken);

        // Assert
        await Assert.That(result.Error).IsEqualTo(FolderError.NotAFolder);
    }

    [Test]
    public async Task List_PutsTheMostRecentlyOpenedFirst(CancellationToken cancellationToken)
    {
        // Arrange
        await _sut.OpenAsync(MakeFolder("a"), cancellationToken);
        _time.Advance(TimeSpan.FromMinutes(1));
        await _sut.OpenAsync(MakeFolder("b"), cancellationToken);
        _time.Advance(TimeSpan.FromMinutes(1));

        // Act
        await _sut.TouchAsync(Path.Combine(_temp.Root, "a"), cancellationToken);

        // Assert
        string[] expected = ["a", "b"];
        await Assert.That(_sut.List().Select(f => f.Name)).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    [Test]
    public async Task RemoveAsync_ListedFolder_IsRemovedAndTheFolderOnDiskIsKept(CancellationToken cancellationToken)
    {
        // Arrange
        var project = MakeFolder("app");
        await _sut.OpenAsync(project, cancellationToken);

        // Act
        var removed = await _sut.RemoveAsync(project, cancellationToken);

        // Assert
        await Assert.That(removed).IsTrue();
        await Assert.That(_sut.List()).IsEmpty();
        await Assert.That(Directory.Exists(project)).IsTrue();
    }

    [Test]
    public async Task RemoveAsync_UnlistedFolder_ReturnsFalse(CancellationToken cancellationToken)
    {
        // Act
        var removed = await _sut.RemoveAsync(MakeFolder("app"), cancellationToken);

        // Assert
        await Assert.That(removed).IsFalse();
    }

    [Test]
    public async Task List_FolderDeletedLater_StaysListedAndIsUnavailable(CancellationToken cancellationToken)
    {
        // Arrange
        var project = MakeFolder("gone");
        var opened = await _sut.OpenAsync(project, cancellationToken);

        // Act
        Directory.Delete(project);

        // Assert
        await Assert.That(_sut.List()).HasSingleItem();
        await Assert.That(FolderRegistry.IsAvailable(opened.Folder!)).IsFalse();
    }

    [Test]
    public async Task Constructor_SavedFolders_AreLoadedFromDisk(CancellationToken cancellationToken)
    {
        // Arrange
        await _sut.OpenAsync(MakeFolder("kept"), cancellationToken);

        // Act
        using var reopened = Create();

        // Assert
        var kept = await Assert.That(reopened.List()).HasSingleItem();
        await Assert.That(kept.Name).IsEqualTo("kept");
    }

    [Test]
    public async Task OpenAsync_And_RemoveAsync_RaiseChanged(CancellationToken cancellationToken)
    {
        // Arrange
        var raised = 0;
        _sut.Changed += (_, _) => raised++;
        var project = MakeFolder("app");

        // Act
        await _sut.OpenAsync(project, cancellationToken);
        await _sut.RemoveAsync(project, cancellationToken);

        // Assert
        await Assert.That(raised).IsEqualTo(2);
    }

    [Test]
    public async Task RelocateAsync_MissingFolder_IsReplacedByTheNewOne(CancellationToken cancellationToken)
    {
        // Arrange
        var old = MakeFolder("old-name");
        var opened = await _sut.OpenAsync(old, cancellationToken);
        Directory.Delete(old);
        var moved = MakeFolder("new-name");

        // Act
        var result = await _sut.RelocateAsync(opened.Folder!.Path, moved, cancellationToken);

        // Assert
        await Assert.That(result.Error).IsEqualTo(FolderError.None);
        await Assert.That(result.Folder!.Name).IsEqualTo("new-name");
        var listed = await Assert.That(_sut.List()).HasSingleItem();
        await Assert.That(listed).IsEqualTo(result.Folder);
    }

    [Test]
    public async Task RelocateAsync_NewFolderAlreadyListed_MergesIntoOneEntry(CancellationToken cancellationToken)
    {
        // Arrange
        var old = MakeFolder("old");
        var existing = MakeFolder("existing");
        await _sut.OpenAsync(old, cancellationToken);
        await _sut.OpenAsync(existing, cancellationToken);

        // Act
        await _sut.RelocateAsync(old, existing, cancellationToken);

        // Assert
        var listed = await Assert.That(_sut.List()).HasSingleItem();
        await Assert.That(listed.Name).IsEqualTo("existing");
    }

    [Test]
    public async Task RelocateAsync_NewPathDoesNotExist_KeepsTheOldEntryAndReportsTheError(CancellationToken cancellationToken)
    {
        // Arrange
        var old = MakeFolder("old");
        await _sut.OpenAsync(old, cancellationToken);

        // Act
        var result = await _sut.RelocateAsync(old, Path.Combine(_temp.Root, "nope"), cancellationToken);

        // Assert
        await Assert.That(result.Error).IsEqualTo(FolderError.NotFound);
        var listed = await Assert.That(_sut.List()).HasSingleItem();
        await Assert.That(listed.Name).IsEqualTo("old");
    }

    private static void CreateLink(string link, string target)
    {
        Directory.CreateSymbolicLink(link, target);
    }

    private FolderRegistry Create()
    {
        return new(_paths, NullLoggerFactory.Instance, _time);
    }

    private string MakeFolder(string name)
    {
        var path = Path.Combine(_temp.Root, name);
        Directory.CreateDirectory(path);
        return path;
    }
}

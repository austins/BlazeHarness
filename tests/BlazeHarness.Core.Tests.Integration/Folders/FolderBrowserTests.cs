using BlazeHarness.Core.Folders;
using BlazeHarness.Tests.Shared;

namespace BlazeHarness.Core.Tests.Integration.Folders;

internal sealed class FolderBrowserTests : IDisposable
{
    private readonly TempFolder _temp = new("bh-browse-");

    public FolderBrowserTests()
    {
        Directory.CreateDirectory(Path.Combine(_temp.Root, "Beta"));
        Directory.CreateDirectory(Path.Combine(_temp.Root, "alpha"));
        Directory.CreateDirectory(Path.Combine(_temp.Root, ".hidden"));
        File.WriteAllText(Path.Combine(_temp.Root, "file.txt"), "x");
    }

    public void Dispose()
    {
        _temp.Dispose();
    }

    [Test]
    public async Task List_ReturnsOnlyFoldersSortedByNameAndHidesDotFolders()
    {
        // Act
        var result = FolderBrowser.List(_temp.Root, _temp.Root);

        // Assert
        await Assert.That(result.Error).IsEqualTo(FolderError.None);
        await Assert.That(result.Path).IsEqualTo(_temp.Root);
        string[] expected = ["alpha", "Beta"];
        await Assert.That(result.Folders.Select(f => f.Name)).IsEquivalentTo(expected, CollectionOrdering.Matching);
        await Assert.That(result.ParentPath).IsEqualTo(Path.GetDirectoryName(_temp.Root));
    }

    [Test]
    public async Task List_IncludeHidden_ShowsDotFolders()
    {
        // Act
        var result = FolderBrowser.List(_temp.Root, _temp.Root, includeHidden: true);

        // Assert
        await Assert.That(result.Folders.Select(f => f.Name)).Contains(".hidden");
    }

    [Test]
    public async Task List_NoPath_ListsTheHomeFolder()
    {
        // Act
        var result = FolderBrowser.List(null, _temp.Root);

        // Assert
        await Assert.That(result.Path).IsEqualTo(_temp.Root);
    }

    [Test]
    public async Task List_FolderPathsInTheResult_CanBeListedInTurn()
    {
        // Arrange
        var child = FolderBrowser.List(_temp.Root, _temp.Root).Folders[0];

        // Act
        var result = FolderBrowser.List(child.Path, _temp.Root);

        // Assert
        await Assert.That(result.Error).IsEqualTo(FolderError.None);
        await Assert.That(result.ParentPath).IsEqualTo(_temp.Root);
    }

    [Test]
    public async Task List_RelativePath_IsRejected()
    {
        // Act
        var result = FolderBrowser.List("missing", _temp.Root);

        // Assert
        await Assert.That(result.Error).IsEqualTo(FolderError.NotAbsolute);
        await Assert.That(result.Folders).IsEmpty();
    }

    [Test]
    public async Task List_MissingFolder_ReportsNotFound()
    {
        // Act
        var result = FolderBrowser.List(Path.Combine(_temp.Root, "nope"), _temp.Root);

        // Assert
        await Assert.That(result.Error).IsEqualTo(FolderError.NotFound);
    }

    [Test]
    public async Task List_PathOfAFile_ReportsNotAFolder()
    {
        // Act
        var result = FolderBrowser.List(Path.Combine(_temp.Root, "file.txt"), _temp.Root);

        // Assert
        await Assert.That(result.Error).IsEqualTo(FolderError.NotAFolder);
    }

    [Test]
    public async Task Places_StartsWithTheHomeFolder()
    {
        // Act
        var places = FolderBrowser.Places(_temp.Root);

        // Assert
        await Assert.That(places[0]).IsEqualTo(new FolderEntry("Home", _temp.Root));
        await Assert.That(places.Count).IsGreaterThan(1);
    }
}

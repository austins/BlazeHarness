using BlazeHarness.Core.Git;
using BlazeHarness.Web.Components.Conversation;

namespace BlazeHarness.Web.Tests.Unit.Components.Conversation;

internal sealed class ChangesPanelTests
{
    [Test]
    public async Task BuildRows_SingleFolder_OmitsFolderHeaderAndShowsFolderOnFiles()
    {
        // Arrange
        GitChangedFile[] files = [File("src/A.cs"), File("src/B.cs")];

        // Act
        var rows = ChangesPanel.BuildRows(files, string.Empty, new HashSet<string>(), out var visible);

        // Assert
        await Assert.That(rows).Count().IsEqualTo(2);
        await Assert.That(rows).All(r => r.File != null && r.ShowFolder && !r.Grouped);
        await Assert.That(visible.Select(f => f.Path)).IsEquivalentTo(["src/A.cs", "src/B.cs"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task BuildRows_MultipleFolders_GroupsWithHeadersAndHidesCollapsedFiles()
    {
        // Arrange
        GitChangedFile[] files = [File("a/One.cs"), File("b/Two.cs"), File("b/Three.cs")];
        var collapsed = new HashSet<string>(StringComparer.Ordinal) { "b" };

        // Act
        var rows = ChangesPanel.BuildRows(files, string.Empty, collapsed, out var visible);

        // Assert
        await Assert.That(rows).IsEquivalentTo(
            [
                new ChangesPanel.ChangeRow("d:a", null, false, false, "a", 1, false),
                new ChangesPanel.ChangeRow("f:a/One.cs", files[0], false, true, string.Empty, 0, false),
                new ChangesPanel.ChangeRow("d:b", null, false, false, "b", 2, true),
            ],
            CollectionOrdering.Matching);
        await Assert.That(visible.Select(f => f.Path)).IsEquivalentTo(["a/One.cs"]);
    }

    [Test]
    public async Task BuildRows_FilterMatchesOneFolder_FlattensMatchingFiles()
    {
        // Arrange
        GitChangedFile[] files = [File("a/One.cs"), File("b/Two.cs")];

        // Act
        var rows = ChangesPanel.BuildRows(files, "Two", new HashSet<string>(), out var visible);

        // Assert
        var row = await Assert.That(rows).HasSingleItem();
        await Assert.That(row.File!.Path).IsEqualTo("b/Two.cs");
        await Assert.That(visible.Select(f => f.Path)).IsEquivalentTo(["b/Two.cs"]);
    }

    private static GitChangedFile File(string path)
    {
        return new GitChangedFile(path, GitChangeKind.Modified, false, true, 1, 0, false, "1:1");
    }
}

using BlazeHarness.Core.Git;
using BlazeHarness.Web.Components.Conversation;

namespace BlazeHarness.Web.Tests.Unit.Components.Conversation;

public sealed class ChangesPanelTests
{
    [Fact]
    public void BuildRows_SingleFolder_OmitsFolderHeaderAndShowsFolderOnFiles()
    {
        // Arrange
        GitChangedFile[] files = [File("src/A.cs"), File("src/B.cs")];

        // Act
        var rows = ChangesPanel.BuildRows(files, string.Empty, new HashSet<string>(), out var visible);

        // Assert
        rows.Should().HaveCount(2);
        rows.Should().OnlyContain(r => r.File != null && r.ShowFolder && !r.Grouped);
        visible.Select(f => f.Path).Should().Equal("src/A.cs", "src/B.cs");
    }

    [Fact]
    public void BuildRows_MultipleFolders_GroupsWithHeadersAndHidesCollapsedFiles()
    {
        // Arrange
        GitChangedFile[] files = [File("a/One.cs"), File("b/Two.cs"), File("b/Three.cs")];
        var collapsed = new HashSet<string>(StringComparer.Ordinal) { "b" };

        // Act
        var rows = ChangesPanel.BuildRows(files, string.Empty, collapsed, out var visible);

        // Assert
        rows.Select(r => r.Key).Should().Equal("d:a", "f:a/One.cs", "d:b");
        rows[0].Collapsed.Should().BeFalse();
        rows[0].FolderCount.Should().Be(1);
        rows[1].Grouped.Should().BeTrue();
        rows[1].ShowFolder.Should().BeFalse();
        rows[2].Collapsed.Should().BeTrue();
        rows[2].FolderCount.Should().Be(2);
        visible.Select(f => f.Path).Should().Equal("a/One.cs");
    }

    [Fact]
    public void BuildRows_FilterMatchesOneFolder_FlattensMatchingFiles()
    {
        // Arrange
        GitChangedFile[] files = [File("a/One.cs"), File("b/Two.cs")];

        // Act
        var rows = ChangesPanel.BuildRows(files, "Two", new HashSet<string>(), out var visible);

        // Assert
        rows.Should().ContainSingle().Which.File!.Path.Should().Be("b/Two.cs");
        visible.Select(f => f.Path).Should().Equal("b/Two.cs");
    }

    private static GitChangedFile File(string path)
    {
        return new GitChangedFile(path, GitChangeKind.Modified, false, true, 1, 0, false, "1:1");
    }
}

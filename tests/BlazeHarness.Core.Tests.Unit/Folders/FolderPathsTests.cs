using BlazeHarness.Core.Folders;

namespace BlazeHarness.Core.Tests.Unit.Folders;

internal sealed class FolderPathsTests
{
    private static readonly string Home = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "bh-home"));
    private static readonly string Root = Path.GetPathRoot(Home)!;

    [Test]
    public async Task ToFullPath_TrailingSeparatorAndDotParts_AreRemoved()
    {
        // Arrange
        var typed = Path.Combine(Root, "work", "app", "..", "app") + Path.DirectorySeparatorChar;

        // Act
        var result = FolderPaths.ToFullPath("  " + typed + "  ", Home);

        // Assert
        await Assert.That(result).IsEqualTo(Path.Combine(Root, "work", "app"));
    }

    [Test]
    [Arguments("~")]
    [Arguments("~/code/app")]
    public async Task ToFullPath_Tilde_MeansTheHomeFolder(string typed)
    {
        // Act
        var result = FolderPaths.ToFullPath(typed, Home);

        // Assert
        await Assert.That(result).StartsWith(Home);
        await Assert.That(result).IsEqualTo(typed == "~" ? Home : Path.Combine(Home, "code", "app"));
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("   ")]
    [Arguments("code/app")]
    [Arguments("./app")]
    [Arguments("~user/app")]
    public async Task ToFullPath_EmptyOrRelative_IsRejected(string? typed)
    {
        // Act
        var result = FolderPaths.ToFullPath(typed, Home);

        // Assert
        await Assert.That(result).IsNull();
    }

    [Test]
    public async Task ToFullPath_TheRoot_KeepsItsSeparator()
    {
        // Act
        var result = FolderPaths.ToFullPath(Root, Home);

        // Assert
        await Assert.That(result).IsEqualTo(Root);
    }

    [Test]
    public async Task Normalize_PathThatDoesNotExist_IsStillMadeCanonical()
    {
        // Arrange
        var typed = Path.Combine(Root, "no-such-folder", "x") + Path.DirectorySeparatorChar;

        // Act
        var result = FolderPaths.Normalize(typed, Home);

        // Assert
        await Assert.That(result).IsEqualTo(Path.Combine(Root, "no-such-folder", "x"));
    }

    [Test]
    public async Task DisplayName_UsesTheLastPart_OrTheRootItself()
    {
        // Act
        var name = FolderPaths.DisplayName(Path.Combine(Root, "work", "my-app") + Path.DirectorySeparatorChar);
        var root = FolderPaths.DisplayName(Root);

        // Assert
        await Assert.That(name).IsEqualTo("my-app");
        await Assert.That(root).IsEqualTo(Root);
    }

    [Test]
    public async Task Comparer_MatchesTheFileSystemCaseRules()
    {
        // Act
        var same = FolderPaths.Comparer.Equals("/Work/App", "/work/app");

        // Assert
        await Assert.That(same).IsEqualTo(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS());
    }
}

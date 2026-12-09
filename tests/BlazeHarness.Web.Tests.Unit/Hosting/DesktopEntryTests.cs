using BlazeHarness.Web.Hosting;

namespace BlazeHarness.Web.Tests.Unit.Hosting;

internal sealed class DesktopEntryTests
{
    private const string Path = "/home/me/my project/a.cs";

    [Test]
    public async Task CommandFor_FileFieldCode_PutsThePathThere()
    {
        // Arrange
        const string content = """
            [Desktop Entry]
            Name=Kate
            Exec=kate -b %U
            Terminal=false
            """;

        // Act
        var command = DesktopEntry.CommandFor(content, Path);

        // Assert
        await Assert.That(command).IsEquivalentTo(["kate", "-b", Path], CollectionOrdering.Matching);
    }

    [Test]
    public async Task CommandFor_NoFileFieldCode_AddsThePathLast()
    {
        // Act
        var command = DesktopEntry.CommandFor("[Desktop Entry]\nExec=gedit --new-window", Path);

        // Assert
        await Assert.That(command).IsEquivalentTo(["gedit", "--new-window", Path], CollectionOrdering.Matching);
    }

    [Test]
    public async Task CommandFor_OtherFieldCodes_DropsThemAndKeepsLiteralPercent()
    {
        // Act
        var command = DesktopEntry.CommandFor("[Desktop Entry]\nExec=edit %i %c %k --zoom=100%% %f %F", Path);

        // Assert
        await Assert.That(command).IsEquivalentTo(["edit", "--zoom=100%", Path], CollectionOrdering.Matching);
    }

    [Test]
    public async Task CommandFor_QuotedProgram_KeepsSpacesAndEscapes()
    {
        // Act
        var command = DesktopEntry.CommandFor("[Desktop Entry]\nExec=\"/opt/my editor/run\" \"say \\\\\"hi\\\\\"\" %f", Path);

        // Assert
        await Assert.That(command).IsEquivalentTo(["/opt/my editor/run", "say \"hi\"", Path], CollectionOrdering.Matching);
    }

    [Test]
    public async Task CommandFor_ExecInAnotherGroup_IsIgnored()
    {
        // Arrange
        const string content = """
            [Desktop Entry]
            Exec=kate %U

            [Desktop Action new-window]
            Exec=kate --new %U
            """;

        // Act
        var command = DesktopEntry.CommandFor(content, Path);

        // Assert
        await Assert.That(command).IsEquivalentTo(["kate", Path], CollectionOrdering.Matching);
    }

    [Test]
    public async Task CommandFor_TerminalApp_ReturnsNull()
    {
        // Act
        var command = DesktopEntry.CommandFor("[Desktop Entry]\nExec=vim %F\nTerminal=true", Path);

        // Assert
        await Assert.That(command).IsNull();
    }

    [Test]
    public async Task CommandFor_NoExec_ReturnsNull()
    {
        // Act
        var command = DesktopEntry.CommandFor("[Desktop Entry]\nName=Broken", Path);

        // Assert
        await Assert.That(command).IsNull();
    }
}

using BlazeHarness.Web.Hosting;

namespace BlazeHarness.Web.Tests.Unit.Hosting;

internal sealed class EditorCommandLineTests
{
    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("   ")]
    public async Task Split_Blank_ReturnsEmpty(string? command)
    {
        // Act
        var parts = EditorCommandLine.Split(command);

        // Assert
        await Assert.That(parts).IsEmpty();
    }

    [Test]
    public async Task Split_ProgramWithArguments_SplitsAtSpaces()
    {
        // Act
        var parts = EditorCommandLine.Split("  code  -g --new-window ");

        // Assert
        await Assert.That(parts).IsEquivalentTo(["code", "-g", "--new-window"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Split_QuotedWindowsPath_KeepsItTogetherWithItsBackslashes()
    {
        // Act
        var parts = EditorCommandLine.Split(@"""C:\Program Files\Notepad++\notepad++.exe"" -multiInst 'a b'");

        // Assert
        await Assert.That(parts).IsEquivalentTo([@"C:\Program Files\Notepad++\notepad++.exe", "-multiInst", "a b"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Split_EmptyQuotes_KeepsAnEmptyArgument()
    {
        // Act
        var parts = EditorCommandLine.Split("edit \"\"");

        // Assert
        await Assert.That(parts).IsEquivalentTo(["edit", string.Empty], CollectionOrdering.Matching);
    }
}

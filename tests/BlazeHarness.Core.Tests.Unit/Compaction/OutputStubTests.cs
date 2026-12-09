using BlazeHarness.Core.Compaction;

namespace BlazeHarness.Core.Tests.Unit.Compaction;

internal sealed class OutputStubTests
{
    [Test]
    public async Task For_ALargeResult_IsTheStub()
    {
        // Arrange
        var result = Text(OutputStub.MinTokens);

        // Act
        var stub = OutputStub.For("read_file", "c1", result);

        // Assert
        await Assert.That(stub)
            .IsEqualTo(OutputStub.Text("c1"))
            .And.StartsWith(OutputStub.Marker)
            .And.Contains("search_chat with ref \"c1\"");
    }

    [Test]
    public async Task For_ASmallResult_IsLeftAlone()
    {
        // Arrange
        var result = Text(OutputStub.MinTokens - 1);

        // Act
        var stub = OutputStub.For("read_file", "c1", result);

        // Assert
        await Assert.That(stub).IsNull();
    }

    [Test]
    public async Task For_NoResult_IsLeftAlone()
    {
        // Arrange / Act
        var stub = OutputStub.For("read_file", "c1", null);

        // Assert
        await Assert.That(stub).IsNull();
    }

    [Test]
    [Arguments("update_todos")]
    [Arguments("load_skill")]
    [Arguments("ask_user")]
    public async Task For_ToolsWhoseResultsMustStay_IsLeftAlone(string tool)
    {
        // Arrange
        var result = Text(1_000);

        // Act
        var stub = OutputStub.For(tool, "c1", result);

        // Assert
        await Assert.That(stub).IsNull();
    }

    [Test]
    public async Task For_ALargeFailure_KeepsTheFirstLine()
    {
        // Arrange
        var result = "Error: could not read 'a.txt'\n" + Text(1_000);

        // Act
        var stub = OutputStub.For("read_file", "c1", result);

        // Assert
        await Assert.That(stub).IsEqualTo("Error: could not read 'a.txt'\n" + OutputStub.Text("c1"));
    }

    [Test]
    public async Task For_AFailureWithAVeryLongFirstLine_CutsTheLine()
    {
        // Arrange
        var result = "Error: " + Text(1_000);

        // Act
        var stub = OutputStub.For("shell", "c1", result);

        // Assert
        await Assert.That(stub).StartsWith("Error: xxx");
        await Assert.That(stub).EndsWith("…\n" + OutputStub.Text("c1"));
        await Assert.That(stub!.Length).IsLessThan(OutputStub.Text("c1").Length + 320);
    }

    [Test]
    public async Task For_AResultThatIsAlreadyTheStub_IsLeftAlone()
    {
        // Arrange / Act
        var stub = OutputStub.For("shell", "c1", OutputStub.Text("c1"));

        // Assert
        await Assert.That(stub).IsNull();
    }

    [Test]
    [Arguments("[The output of this call was removed to save context. To read it again…]", true)]
    [Arguments("Error: exit 1\n[The output of this call was removed to save context. To read it again…]", true)]
    [Arguments("plain output", false)]
    [Arguments(null, false)]
    public async Task IsStub_Results_TellsStubsApart(string? result, bool expected)
    {
        // Act
        var isStub = OutputStub.IsStub(result);

        // Assert
        await Assert.That(isStub).IsEqualTo(expected);
    }

    private static string Text(int tokens)
    {
        return new('x', tokens * TokenEstimate.CharactersPerToken);
    }
}

using BlazeHarness.Core.Agent;

namespace BlazeHarness.Core.Tests.Unit.Agent;

internal sealed class ToolCallEntryLiveOutputTests
{
    private readonly ToolCallEntry _sut = new("c1", "shell", "{}", "ls");

    [Test]
    public async Task LiveOutput_LinesAppended_ShowsThem()
    {
        // Act
        _sut.AppendLiveLine("one");
        _sut.AppendLiveLine("two");

        // Assert
        await Assert.That(_sut.LiveOutput).IsEqualTo("one\ntwo");
    }

    [Test]
    public async Task EndLiveOutput_AfterLines_ClearsThem()
    {
        // Arrange
        _sut.AppendLiveLine("one");

        // Act
        _sut.EndLiveOutput();

        // Assert
        await Assert.That(_sut.LiveOutput).IsEmpty();
    }
}

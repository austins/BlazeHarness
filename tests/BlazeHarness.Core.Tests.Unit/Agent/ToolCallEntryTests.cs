using BlazeHarness.Core.Agent;

namespace BlazeHarness.Core.Tests.Unit.Agent;

internal sealed class ToolCallEntryTests
{
    [Test]
    [Arguments(ToolCallStatus.Pending, false)]
    [Arguments(ToolCallStatus.AwaitingApproval, false)]
    [Arguments(ToolCallStatus.AwaitingAnswer, false)]
    [Arguments(ToolCallStatus.Running, false)]
    [Arguments(ToolCallStatus.Succeeded, true)]
    [Arguments(ToolCallStatus.Failed, true)]
    [Arguments(ToolCallStatus.Denied, true)]
    [Arguments(ToolCallStatus.Cancelled, true)]
    [Arguments(ToolCallStatus.Interrupted, true)]
    public async Task IsFinished_Status_MatchesWhetherTheCallHasEnded(ToolCallStatus status, bool expected)
    {
        // Arrange
        var sut = new ToolCallEntry("c1", "read", "{}", string.Empty) { Status = status };

        // Act
        var finished = sut.IsFinished;

        // Assert
        await Assert.That(finished).IsEqualTo(expected);
    }

    [Test]
    public async Task ForModel_FailedCall_PrefixesTheError()
    {
        // Arrange & Act
        var text = ToolCallEntry.ForModel(ToolCallStatus.Failed, "no such file");

        // Assert
        await Assert.That(text).IsEqualTo("Error: no such file");
    }

    [Test]
    public async Task ForModel_SucceededCall_ReturnsTheOutputAsIs()
    {
        // Arrange & Act
        var text = ToolCallEntry.ForModel(ToolCallStatus.Succeeded, "contents");

        // Assert
        await Assert.That(text).IsEqualTo("contents");
    }

    [Test]
    public async Task Unfinished_InterruptedAndCancelled_SayWhoStoppedTheCall()
    {
        // Arrange & Act
        var interrupted = ToolCallEntry.Unfinished(ToolCallStatus.Interrupted, "read");
        var cancelled = ToolCallEntry.Unfinished(ToolCallStatus.Cancelled, "read");

        // Assert
        await Assert.That(interrupted).Contains("app");
        await Assert.That(cancelled).Contains("user");
    }

    [Test]
    public async Task Question_AskUserCall_IsReadFromTheArguments()
    {
        // Arrange
        var sut = new ToolCallEntry("c1", "ask_user", """{"question":"Which?","options":["A","B"]}""", string.Empty);

        // Act
        var question = sut.Question;

        // Assert
        await Assert.That(question!.Question).IsEqualTo("Which?");
        await Assert.That(question.Options.Select(o => o.Label)).IsEquivalentTo(["A", "B"], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments("ask_user", """{"question":"Which?","options":["A"]}""")]
    [Arguments("read", """{"question":"Which?"}""")]
    public async Task Question_InvalidOrOtherCall_IsNull(string name, string arguments)
    {
        // Arrange
        var sut = new ToolCallEntry("c1", name, arguments, string.Empty);

        // Act
        var question = sut.Question;

        // Assert
        await Assert.That(question).IsNull();
    }

    [Test]
    [Arguments(ToolCallStatus.Cancelled, "The run was stopped before the user answered.")]
    [Arguments(ToolCallStatus.Interrupted, "The app stopped before the user answered. Treat the user's next message as the reply; ask again only if it still matters.")]
    public async Task Unfinished_AskUserCall_SaysWhyThereIsNoAnswer(ToolCallStatus status, string expected)
    {
        // Act
        var text = ToolCallEntry.Unfinished(status, "ask_user");

        // Assert
        await Assert.That(text).IsEqualTo(expected);
    }
}

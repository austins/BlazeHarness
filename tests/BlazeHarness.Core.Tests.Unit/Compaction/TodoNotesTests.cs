using BlazeHarness.Core.Agent;
using BlazeHarness.Core.Compaction;
using Microsoft.Extensions.AI;

namespace BlazeHarness.Core.Tests.Unit.Compaction;

internal sealed class TodoNotesTests
{
    [Test]
    public async Task Append_ConversationWithAList_AddsItAfterTheSummary()
    {
        // Arrange
        var messages = Messages("""{"items":[{"text":"read","status":"completed"},{"text":"edit","status":"in_progress"},{"text":"test","status":"pending"}]}""");

        // Act
        var result = TodoNotes.Append("the summary", messages);

        // Assert
        await Assert.That(result)
            .StartsWith("the summary\n\n[Todo list")
            .And.Contains("- done: read")
            .And.Contains("- in progress: edit")
            .And.Contains("- not started: test");
    }

    [Test]
    public async Task Append_ConversationWithoutAList_ReturnsTheSummaryAsItWas()
    {
        // Arrange
        List<ChatMessage> messages = [new(ChatRole.User, "go")];

        // Act
        var result = TodoNotes.Append("the summary", messages);

        // Assert
        await Assert.That(result).IsEqualTo("the summary");
    }

    [Test]
    public async Task Strip_AfterAppend_GivesTheSummaryBack()
    {
        // Arrange
        var appended = TodoNotes.Append("the summary", Messages("""{"items":[{"text":"a","status":"pending"}]}"""));

        // Act
        var result = TodoNotes.Strip(appended);

        // Assert
        await Assert.That(result).IsEqualTo("the summary");
    }

    [Test]
    public async Task Strip_NullOrPlainSummary_IsUnchanged()
    {
        // Arrange & Act & Assert
        await Assert.That(TodoNotes.Strip(null)).IsNull();
        await Assert.That(TodoNotes.Strip("plain")).IsEqualTo("plain");
    }

    [Test]
    public async Task Append_WithTheExtractiveSummarizer_KeepsBothAndSurvivesASecondRound(CancellationToken cancellationToken)
    {
        // Arrange
        var summarizer = new ExtractiveSummarizer();
        var messages = Messages("""{"items":[{"text":"a","status":"pending"}]}""");
        messages.Insert(0, new ChatMessage(ChatRole.User, "fix the bug"));
        var first = TodoNotes.Append(await summarizer.SummarizeAsync(null, messages, cancellationToken), messages);

        // Act
        var second = TodoNotes.Append(await summarizer.SummarizeAsync(TodoNotes.Strip(first), messages, cancellationToken), messages);

        // Assert
        await Assert.That(first).Contains("fix the bug");
        await Assert.That(first).Contains("- not started: a");
        await Assert.That(second.Split("[Todo list")).Count().IsEqualTo(2);
    }

    private static List<ChatMessage> Messages(string listJson)
    {
        var arguments = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, object?>>(listJson);
        return
        [
            new ChatMessage(ChatRole.Assistant, [new FunctionCallContent("c1", TodoList.ToolName, arguments)]),
            new ChatMessage(ChatRole.Tool, [new FunctionResultContent("c1", "Todo list updated: 0 of 1 done.")]),
        ];
    }
}

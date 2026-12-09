using BlazeHarness.Core.Agent;
using BlazeHarness.Core.Agent.Events;
using BlazeHarness.Core.Tools;
using BlazeHarness.Tests.Shared.Agent;
using Microsoft.Extensions.AI;

namespace BlazeHarness.Core.Tests.Unit.Agent;

internal sealed class ChatRunnerInjectionTests
{
    [Test]
    public async Task RunAsync_MessageQueuedDuringToolRound_IsAddedAfterTheToolResult(CancellationToken cancellationToken)
    {
        // Arrange
        var read = new FakeTool("read", isReadOnly: true);
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "read")])
            .Enqueue([ScriptedChatClient.Text("fin")]);
        var history = NewHistory();
        var inbox = new FakeRunInbox("also this");

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, history, cancellationToken, tools: Tools(read), inbox: inbox);

        // Assert
        await Assert.That(history.Select(m => m.Role)).IsEquivalentTo(new[] { ChatRole.User, ChatRole.Assistant, ChatRole.Tool, ChatRole.User, ChatRole.Assistant }, CollectionOrdering.Matching);
        await Assert.That(history[3].Text).IsEqualTo("also this");
        await Assert.That(ContainsInConsecutiveOrder(
            events,
            new ToolCallFinished("c1", "read", "read done", ToolCallStatus.Succeeded),
            new MessagesInjected("also this"),
            new NewResponse())).IsTrue();
        await Assert.That(client.Requests[1].Select(m => m.Text).Last()).IsEqualTo("also this");
        await Assert.That(inbox.Asked.Take(1)).IsEquivalentTo([false], CollectionOrdering.Matching);
    }

    [Test]
    public async Task RunAsync_MessageQueuedDuringLastReply_ContinuesInsteadOfEnding(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("first")])
            .Enqueue([ScriptedChatClient.Text("second")]);
        var history = NewHistory();
        var inbox = new FakeRunInbox("next");

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, history, cancellationToken, inbox: inbox);

        // Assert
        await Assert.That(history.Select(m => m.Text)).IsEquivalentTo(["hi", "first", "next", "second"], CollectionOrdering.Matching);
        await Assert.That(ContainsInConsecutiveOrder(
            events,
            new TextDelta("first"),
            new MessagesInjected("next"),
            new NewResponse(),
            new TextDelta("second"),
            new Done(StopReason.Completed))).IsTrue();
        await Assert.That(events.OfType<Done>()).HasSingleItem();
        await Assert.That(inbox.Asked.Take(1)).IsEquivalentTo([true], CollectionOrdering.Matching);
    }

    [Test]
    public async Task RunAsync_NothingQueued_EndsAfterTheFirstReply(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("only")]);
        var history = NewHistory();
        var inbox = new FakeRunInbox();

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, history, cancellationToken, inbox: inbox);

        // Assert
        await Assert.That(events.OfType<MessagesInjected>()).IsEmpty();
        await Assert.That(events[^1]).IsEqualTo(new Done(StopReason.Completed));
        await Assert.That(client.Requests).Count().IsEqualTo(1);
    }

    [Test]
    public async Task RunAsync_EmptyReplyThenQueuedMessage_AddsPlaceholderReplyBetweenUserMessages(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([])
            .Enqueue([ScriptedChatClient.Text("answer")]);
        var history = NewHistory();
        var inbox = new FakeRunInbox("again");

        // Act
        await ChatRunnerCollector.CollectAsync(client, history, cancellationToken, inbox: inbox);

        // Assert
        await Assert.That(history.Select(m => m.Role)).IsEquivalentTo(new[] { ChatRole.User, ChatRole.Assistant, ChatRole.User, ChatRole.Assistant }, CollectionOrdering.Matching);
        await Assert.That(history[1].Text).IsEqualTo(Chat.EmptyReplyText);
    }

    [Test]
    public async Task RunAsync_ReplyWroteCallAsText_DoesNotTakeMessagesBeforeTheRetry(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("<tool_call>x")])
            .Enqueue([ScriptedChatClient.Text("fine")])
            .Enqueue([ScriptedChatClient.Text("done")]);
        var history = NewHistory();
        var inbox = new FakeRunInbox("later");

        // Act
        await ChatRunnerCollector.CollectAsync(client, history, cancellationToken, tools: Tools(new FakeTool("read", isReadOnly: true)), inbox: inbox);

        // Assert
        await Assert.That(history.Select(m => m.Text)).IsEquivalentTo(new[] { "hi", "<tool_call>x", $"<tool_response>\n{ChatRunner.TextCallNotice}\n</tool_response>", "fine", "later", "done" }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task RunAsync_CancelledDuringToolRound_LeavesTheMessagesInTheInbox(CancellationToken cancellationToken)
    {
        // Arrange
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var read = new FakeTool("read", isReadOnly: true, async (_, ct) =>
        {
            await cts.CancelAsync();
            ct.ThrowIfCancellationRequested();
            return ToolResult.Ok("never");
        });
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "read")]);
        var history = NewHistory();
        var inbox = new FakeRunInbox("kept");

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, history, cts.Token, tools: Tools(read), inbox: inbox);

        // Assert
        await Assert.That(inbox.Calls).IsEqualTo(0);
        await Assert.That(events.OfType<MessagesInjected>()).IsEmpty();
        await Assert.That(events[^1]).IsEqualTo(new Done(StopReason.Cancelled));
    }

    private static bool ContainsInConsecutiveOrder(List<AgentEvent> events, params AgentEvent[] expected)
    {
        return events.Count >= expected.Length
            && Enumerable.Range(0, events.Count - expected.Length + 1).Any(start => events.Skip(start).Take(expected.Length).SequenceEqual(expected));
    }

    private static List<ChatMessage> NewHistory()
    {
        return [new(ChatRole.User, "hi")];
    }

    private static ToolSet Tools(params ITool[] tools)
    {
        return new(tools, new ToolContext(Path.GetTempPath()), TimeProvider.System);
    }
}

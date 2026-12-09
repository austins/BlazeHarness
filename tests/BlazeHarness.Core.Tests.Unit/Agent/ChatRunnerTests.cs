using BlazeHarness.Core.Agent;
using BlazeHarness.Core.Agent.Events;
using BlazeHarness.Tests.Shared.Agent;
using Microsoft.Extensions.AI;

namespace BlazeHarness.Core.Tests.Unit.Agent;

internal sealed class ChatRunnerTests
{
    [Test]
    public async Task RunAsync_TextReasoningAndUsage_EmitsEventsAndAppendsReply(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient(
            [
                Update(new TextReasoningContent("hmm")),
                Update(new TextContent("Hel")),
                Update(new TextContent("lo")),
                Update(new UsageContent(new UsageDetails { InputTokenCount = 10, OutputTokenCount = 2, CachedInputTokenCount = 4 })),
            ]);
        var history = new List<ChatMessage> { new(ChatRole.User, "hi") };

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, history, cancellationToken);

        // Assert
        await Assert.That(events).IsEquivalentTo(
            new AgentEvent[]
            {
                new ReasoningDelta("hmm"),
                new TextDelta("Hel"),
                new TextDelta("lo"),
                new UsageReported(10, 2, 4),
                new Done(StopReason.Completed),
            },
            CollectionOrdering.Matching);
        await Assert.That(history).Count().IsEqualTo(2);
        await Assert.That(history[1].Role).IsEqualTo(ChatRole.Assistant);
        await Assert.That(history[1].Text).IsEqualTo("Hello");
        await Assert.That(history[1].Contents[0] is TextReasoningContent { Text: "hmm" }).IsTrue();
    }

    [Test]
    public async Task RunAsync_ReplyCutOffAtTheOutputLimit_ReportsItBeforeDone(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient(
            [
                Update(new TextContent("partial")),
                new ChatResponseUpdate { FinishReason = ChatFinishReason.Length },
            ]);
        var history = new List<ChatMessage> { new(ChatRole.User, "hi") };

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, history, cancellationToken);

        // Assert
        await Assert.That(events).IsEquivalentTo(new AgentEvent[] { new TextDelta("partial"), new ResponseTruncated(), new Done(StopReason.Completed) }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task RunAsync_ThinkingWithoutAnAnswer_AddsNothingToHistory(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([Update(new TextReasoningContent("hmm"))]);
        var history = new List<ChatMessage> { new(ChatRole.User, "hi") };

        // Act
        await ChatRunnerCollector.CollectAsync(client, history, cancellationToken);

        // Assert
        await Assert.That(history).HasSingleItem();
    }

    [Test]
    public async Task RunAsync_ClientThrows_KeepsPartialReplyAndReportsError(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([Update(new TextContent("par"))], new InvalidOperationException("boom"));
        var history = new List<ChatMessage> { new(ChatRole.User, "hi") };

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, history, cancellationToken);

        // Assert
        await Assert.That(events).IsEquivalentTo(new AgentEvent[] { new TextDelta("par"), new AgentError("boom"), new Done(StopReason.Error) }, CollectionOrdering.Matching);
        await Assert.That(history[1].Text).IsEqualTo("par");
    }

    [Test]
    public async Task RunAsync_Cancelled_EndsWithCancelledAndKeepsPartialReply()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        using var client = new ScriptedChatClient([Update(new TextContent("so far"))], cancelAfterwards: cts);
        var history = new List<ChatMessage> { new(ChatRole.User, "hi") };

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, history, cts.Token);

        // Assert
        await Assert.That(events).IsEquivalentTo(new AgentEvent[] { new TextDelta("so far"), new Done(StopReason.Cancelled) }, CollectionOrdering.Matching);
        await Assert.That(history[1].Text).IsEqualTo("so far");
    }

    [Test]
    public async Task RunAsync_EmptyReply_DoesNotAppendAssistantMessage(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([]);
        var history = new List<ChatMessage> { new(ChatRole.User, "hi") };

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, history, cancellationToken);

        // Assert
        await Assert.That(events).IsEquivalentTo(new AgentEvent[] { new Done(StopReason.Completed) }, CollectionOrdering.Matching);
        await Assert.That(history).HasSingleItem();
    }

    private static ChatResponseUpdate Update(AIContent content)
    {
        return new(ChatRole.Assistant, [content]);
    }
}

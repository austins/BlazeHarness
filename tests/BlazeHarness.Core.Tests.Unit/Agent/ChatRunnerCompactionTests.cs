using BlazeHarness.Core.Agent;
using BlazeHarness.Core.Agent.Events;
using BlazeHarness.Core.Compaction;
using BlazeHarness.Core.Tools;
using BlazeHarness.Tests.Shared.Agent;
using Microsoft.Extensions.AI;

namespace BlazeHarness.Core.Tests.Unit.Agent;

internal sealed class ChatRunnerCompactionTests
{
    private readonly Mock<ISummarizer> _summarizer = ISummarizer.Mock();

    public ChatRunnerCompactionTests()
    {
        _summarizer.SummarizeAsync(Any<string?>(), Any<IReadOnlyList<ChatMessage>>(), Any<CancellationToken>()).Returns("the summary");
    }

    [Test]
    public async Task RunAsync_OverTheLimitBeforeTheFirstCall_CompactsAndSendsTheSummary(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("ok")]);
        var history = Conversation(10);
        var context = new ConversationContext(1_000, _summarizer.Object);

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, history, cancellationToken, context: context);

        // Assert
        await Assert.That(events).Count().IsEqualTo(3);
        await Assert.That(events[0] is ContextCompacted { FirstKept: 8 }).IsTrue();
        await Assert.That(events[2]).IsEqualTo(new Done(StopReason.Completed));
        var sent = client.Requests.Single();
        await Assert.That(sent).Count().IsEqualTo(4);
        await Assert.That(sent[0].Text).Contains("the summary");
        await Assert.That(sent[1].Role).IsEqualTo(ChatRole.Assistant);
        await Assert.That(sent[2]).IsSameReferenceAs(history[8]);
        await Assert.That(history).Count().IsEqualTo(11);
    }

    [Test]
    public async Task RunAsync_UnderTheLimit_SendsEverythingAndNeverSummarizes(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("ok")]);
        var context = new ConversationContext(100_000, _summarizer.Object);

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, Conversation(10), cancellationToken, context: context);

        // Assert
        await Assert.That(events.OfType<ContextCompacted>()).IsEmpty();
        await Assert.That(client.Requests.Single()).Count().IsEqualTo(10);
        _summarizer.SummarizeAsync(Any<string?>(), Any<IReadOnlyList<ChatMessage>>(), Any<CancellationToken>()).WasNeverCalled();
    }

    [Test]
    public async Task RunAsync_UsageGrowsDuringTheRun_CompactsBeforeTheNextCallAndBeforeItsNewResponse(CancellationToken cancellationToken)
    {
        // Arrange
        var read = new FakeTool("read", isReadOnly: true);
        var usage = new UsageContent(new UsageDetails { InputTokenCount = 5_000, OutputTokenCount = 10 });
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "read"), new ChatResponseUpdate(ChatRole.Assistant, [usage])])
            .Enqueue([ScriptedChatClient.Text("fin")]);
        var history = Conversation(6);
        var context = new ConversationContext(1_000, _summarizer.Object);

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, history, cancellationToken, context: context, tools: new ToolSet([read], new ToolContext(Path.GetTempPath()), TimeProvider.System));

        // Assert
        var types = events.Select(e => e.GetType()).ToList();
        await Assert.That(types.IndexOf(typeof(ContextCompacted))).IsLessThan(types.IndexOf(typeof(NewResponse)));
        await Assert.That(events.OfType<ContextCompacted>()).HasSingleItem();
        await Assert.That(client.Requests[1][0].Text).Contains("the summary");
        await Assert.That(client.Requests[1][^1].Role).IsEqualTo(ChatRole.Tool);
    }

    [Test]
    public async Task RunAsync_WhenSummarizingFails_ReportsItAndCarriesOnWithTheFullHistory(CancellationToken cancellationToken)
    {
        // Arrange
        _summarizer.SummarizeAsync(Any<string?>(), Any<IReadOnlyList<ChatMessage>>(), Any<CancellationToken>()).Throws(new InvalidOperationException("no summary"));
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("ok")]);
        var context = new ConversationContext(1_000, _summarizer.Object);

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, Conversation(10), cancellationToken, context: context);

        // Assert
        await Assert.That(events[0]).IsEqualTo(new ContextCompactionFailed("no summary"));
        await Assert.That(events[^1]).IsEqualTo(new Done(StopReason.Completed));
        await Assert.That(client.Requests.Single()).Count().IsEqualTo(10);
    }

    [Test]
    public async Task RunAsync_SummarizingFailsAndTheHistoryIsOverTheInputLimit_StopsBeforeTheRequest(CancellationToken cancellationToken)
    {
        // Arrange
        _summarizer.SummarizeAsync(Any<string?>(), Any<IReadOnlyList<ChatMessage>>(), Any<CancellationToken>()).Throws(new InvalidOperationException("no summary"));
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("ok")]);
        var context = new ConversationContext(1_000, _summarizer.Object) { InputLimit = 1_000 };

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, Conversation(10), cancellationToken, context: context);

        // Assert
        await Assert.That(events).IsEquivalentTo(new AgentEvent[] { new ContextCompactionFailed("no summary"), new ContextTooLarge(), new Done(StopReason.Error) }, CollectionOrdering.Matching);
        await Assert.That(client.Requests).IsEmpty();
    }

    [Test]
    public async Task RunAsync_SummarizingFailsUnderTheInputLimit_CarriesOn(CancellationToken cancellationToken)
    {
        // Arrange
        _summarizer.SummarizeAsync(Any<string?>(), Any<IReadOnlyList<ChatMessage>>(), Any<CancellationToken>()).Throws(new InvalidOperationException("no summary"));
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("ok")]);
        var context = new ConversationContext(1_000, _summarizer.Object) { InputLimit = 1_000_000 };

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, Conversation(10), cancellationToken, context: context);

        // Assert
        await Assert.That(events.OfType<ContextTooLarge>()).IsEmpty();
        await Assert.That(client.Requests).HasSingleItem();
    }

    [Test]
    public async Task RunAsync_StoppedBeforeSummarizingFinishes_EndsAsCancelled()
    {
        // Arrange
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();
        _summarizer.SummarizeAsync(Any<string?>(), Any<IReadOnlyList<ChatMessage>>(), Any<CancellationToken>())
            .Returns((string? _, IReadOnlyList<ChatMessage> _, CancellationToken ct) => throw new OperationCanceledException(ct));
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("ok")]);
        var context = new ConversationContext(1_000, _summarizer.Object);

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, Conversation(10), stop.Token, context: context);

        // Assert
        await Assert.That(events).IsEquivalentTo(new AgentEvent[] { new Done(StopReason.Cancelled) }, CollectionOrdering.Matching);
        await Assert.That(client.Requests).IsEmpty();
    }

    [Test]
    public async Task RunAsync_OldToolOutputIsEnoughToFitTheLimit_TrimsItInsteadOfSummarizing(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("ok")]);
        var history = ToolConversation(6);
        var context = new ConversationContext(5_000, _summarizer.Object);

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, history, cancellationToken, context: context);

        // Assert
        await Assert.That(events.OfType<ContextCompacted>()).IsEmpty();
        var trimmed = await Assert.That(events.OfType<ContextTrimmed>()).HasSingleItem();
        await Assert.That(trimmed.TrimmedBefore).IsEqualTo(11);
        await Assert.That(trimmed.TokensAfter).IsLessThan(trimmed.TokensBefore);
        _summarizer.SummarizeAsync(Any<string?>(), Any<IReadOnlyList<ChatMessage>>(), Any<CancellationToken>()).WasNeverCalled();
        var sent = client.Requests.Single();
        await Assert.That(sent).Count().IsEqualTo(13);
        await Assert.That(sent.SelectMany(m => m.Contents.OfType<FunctionResultContent>()).Count(r => OutputStub.IsStub((string?)r.Result))).IsEqualTo(5);
        await Assert.That(history.SelectMany(m => m.Contents.OfType<FunctionResultContent>())).All(r => !OutputStub.IsStub((string?)r.Result));
    }

    [Test]
    public async Task RunAsync_TrimmingAloneCannotReachTheTarget_SummarizesWithoutATrimMarker(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("ok")]);
        var history = ToolConversation(6);
        var context = new ConversationContext(5_000, _summarizer.Object, overheadTokens: 2_900);

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, history, cancellationToken, context: context);

        // Assert
        await Assert.That(events.OfType<ContextTrimmed>()).IsEmpty();
        await Assert.That(events.OfType<ContextCompacted>()).HasSingleItem();
    }

    private static List<ChatMessage> ToolConversation(int rounds)
    {
        List<ChatMessage> messages = [new ChatMessage(ChatRole.User, "go")];
        for (var i = 0; i < rounds; i++)
        {
            messages.Add(new ChatMessage(ChatRole.Assistant, [new FunctionCallContent("c" + i, "read_file", new Dictionary<string, object?>())]));
            messages.Add(new ChatMessage(ChatRole.Tool, [new FunctionResultContent("c" + i, new string('x', 4_000))]));
        }

        return messages;
    }

    /// <summary>
    /// Create alternating user and assistant messages of about 100 tokens each.
    /// </summary>
    /// <param name="count">The number of messages; an odd count ends with a user message.</param>
    private static List<ChatMessage> Conversation(int count)
    {
        return [.. Enumerable.Range(0, count).Select(i => new ChatMessage(i % 2 == 0 ? ChatRole.User : ChatRole.Assistant, new string('x', 400)))];
    }
}

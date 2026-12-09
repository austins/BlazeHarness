using BlazeHarness.Core.Agent;
using BlazeHarness.Core.Chats;
using BlazeHarness.Core.Chats.Events;
using BlazeHarness.Core.Permissions;
using BlazeHarness.Core.Tools;
using BlazeHarness.Tests.Shared;
using BlazeHarness.Tests.Shared.Agent;
using BlazeHarness.Tests.Shared.Chats;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Time.Testing;

namespace BlazeHarness.Core.Tests.Unit.Agent;

internal sealed class ChatQueueTests
{
    private readonly RecordingChatLog _log = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

    [Test]
    public async Task Queue_NoReplyRunning_ReturnsFalseAndKeepsNothing()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("ok")]);
        using var sut = Create(client);
        await sut.SendAsync("hi", TestTargets.Create());

        // Act
        var accepted = sut.Queue("late");

        // Assert
        await Assert.That(accepted).IsFalse();
        await Assert.That(sut.GetQueued()).IsEmpty();
    }

    [Test]
    public async Task Queue_BlankText_ReturnsFalse()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "read")]).Enqueue([ScriptedChatClient.Text("fin")]);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var sut = Create(client, HoldingTools(started, release));
        var turn = sut.SendAsync("hi", TestTargets.Create());
        await started.Task.Bounded();

        // Act
        var accepted = sut.Queue("   ");
        release.SetResult();
        await turn.Bounded();

        // Assert
        await Assert.That(accepted).IsFalse();
        await Assert.That(sut.GetQueued()).IsEmpty();
    }

    [Test]
    public async Task Queue_WhileAToolRuns_AddsOneMessageAfterTheToolResult()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "read")]).Enqueue([ScriptedChatClient.Text("fin")]);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var sut = Create(client, HoldingTools(started, release));
        var turn = sut.SendAsync("hi", TestTargets.Create());
        await started.Task.Bounded();

        // Act
        var first = sut.Queue("one");
        var second = sut.Queue("two");
        release.SetResult();
        await turn.Bounded();

        // Assert
        await Assert.That(first).IsTrue();
        await Assert.That(second).IsTrue();
        await Assert.That(sut.GetQueued()).IsEmpty();
        await Assert.That(sut.Entries.Select(e => e.Role)).IsEquivalentTo(new[] { ChatRole.User, ChatRole.Assistant, ChatRole.User, ChatRole.Assistant }, CollectionOrdering.Matching);
        await Assert.That(sut.Entries[2].Text).IsEqualTo("one\n\ntwo");
        await Assert.That(sut.Entries[2].Origin).IsEqualTo(UserMessageOrigin.Steer);
        await Assert.That(sut.Entries[0].Origin).IsNull();
        await Assert.That(client.Requests[1].Select(m => m.Role)).IsEquivalentTo(new[] { ChatRole.User, ChatRole.Assistant, ChatRole.Tool, ChatRole.User }, CollectionOrdering.Matching);
        await Assert.That(client.Requests[1][^1].Text).IsEqualTo("one\n\ntwo");
        await Assert.That(_log.Events.OfType<UserMessageEvent>().Select(e => e.Origin)).IsEquivalentTo(new UserMessageOrigin?[] { null, UserMessageOrigin.Steer }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task Queue_AfterReplyWhileAToolRuns_AddsTheMessageOnlyAfterTheFinalReply()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "read")])
            .Enqueue([ScriptedChatClient.Text("fin")])
            .Enqueue([ScriptedChatClient.Text("next")]);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var sut = Create(client, HoldingTools(started, release));
        var turn = sut.SendAsync("hi", TestTargets.Create());
        await started.Task.Bounded();

        // Act
        var accepted = sut.Queue("later", QueueMode.AfterReply);
        release.SetResult();
        await turn.Bounded();

        // Assert
        await Assert.That(accepted).IsTrue();
        await Assert.That(sut.GetQueued()).IsEmpty();
        await Assert.That(sut.Entries.Select(e => e.Text)).IsEquivalentTo(new[] { "hi", string.Empty, "fin", "later", "next" }, CollectionOrdering.Matching);
        await Assert.That(client.Requests[1].Select(m => m.Role)).IsEquivalentTo(new[] { ChatRole.User, ChatRole.Assistant, ChatRole.Tool }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task Queue_SteerAndAfterReplyWhileAToolRuns_AddsOnlyTheSteerMessageAfterTheToolResult()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "read")])
            .Enqueue([ScriptedChatClient.Text("fin")])
            .Enqueue([ScriptedChatClient.Text("next")]);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var sut = Create(client, HoldingTools(started, release));
        var turn = sut.SendAsync("hi", TestTargets.Create());
        await started.Task.Bounded();

        // Act
        sut.Queue("later", QueueMode.AfterReply);
        sut.Queue("now");
        release.SetResult();
        await turn.Bounded();

        // Assert
        await Assert.That(sut.Entries.Select(e => e.Text)).IsEquivalentTo(new[] { "hi", string.Empty, "now", "fin", "later", "next" }, CollectionOrdering.Matching);
        await Assert.That(client.Requests[1][^1].Text).IsEqualTo("now");
    }

    [Test]
    public async Task Queue_WhileAToolRuns_RestoredChatEqualsTheLiveChat()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "read")]).Enqueue([ScriptedChatClient.Text("fin")]);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var live = Create(client, HoldingTools(started, release));
        var turn = live.SendAsync("hi", TestTargets.Create());
        await started.Task.Bounded();
        live.Queue("more");
        release.SetResult();
        await turn.Bounded();

        // Act
        using var sut = Create(client);
        sut.Restore(_log.Events);

        // Assert
        await Assert.That(sut.Entries.Select(e => (e.Role, e.Text, e.Origin))).IsEquivalentTo(live.Entries.Select(e => (e.Role, e.Text, e.Origin)), CollectionOrdering.Matching);
        await Assert.That(sut.GetHistory().Select(m => (m.Role, m.Text))).IsEquivalentTo(live.GetHistory().Select(m => (m.Role, m.Text)), CollectionOrdering.Matching);
        await Assert.That(sut.Entries.Select(e => e.HistoryIndex)).IsEquivalentTo(live.Entries.Select(e => e.HistoryIndex), CollectionOrdering.Matching);
    }

    [Test]
    public async Task Queue_WhileTheLastReplyStreams_ContinuesWithAnotherReply()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("first")]).Enqueue([ScriptedChatClient.Text("second")]);
        Chat? holder = null;
        var queued = false;
        var log = IChatLog.Mock();
        log.AppendAsync(Any<IReadOnlyCollection<ChatEvent>>(), Any<CancellationToken>())
            .Returns((IReadOnlyCollection<ChatEvent> events, CancellationToken _) =>
            {
                if (!queued && events.OfType<AssistantEndEvent>().Any())
                {
                    queued = true;
                    holder!.Queue("after");
                }

                return Task.CompletedTask;
            });
        using var sut = Create(client, log: log.Object);
#pragma warning disable IDISP001 // The chat is disposed by the using declaration; the log callback only needs a reference.
        holder = sut;
#pragma warning restore IDISP001

        // Act
        await sut.SendAsync("hi", TestTargets.Create());

        // Assert
        await Assert.That(sut.Entries.Select(e => e.Text)).IsEquivalentTo(["hi", "first", "after", "second"], CollectionOrdering.Matching);
        await Assert.That(sut.Entries[2].Origin).IsEqualTo(UserMessageOrigin.Steer);
        await Assert.That(sut.IsRunning).IsFalse();
        await Assert.That(sut.GetQueued()).IsEmpty();
    }

    [Test]
    public async Task Stop_WithQueuedMessage_KeepsItQueuedAndSendsNoMoreRequests()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "read")]).Enqueue([ScriptedChatClient.Text("never")]);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var sut = Create(client, HoldingTools(started, release));
        var turn = sut.SendAsync("hi", TestTargets.Create());
        await started.Task.Bounded();
        sut.Queue("keep me");

        // Act
        sut.Stop();
        await turn.Bounded();

        // Assert
        await Assert.That(client.Requests).Count().IsEqualTo(1);
        await Assert.That(sut.GetQueued().Select(m => (m.Text, m.Mode))).IsEquivalentTo(new[] { ("keep me", QueueMode.Steer) }, CollectionOrdering.Matching);
        await Assert.That(sut.Entries).DoesNotContain(e => e.Origin == UserMessageOrigin.Steer);
        await Assert.That(sut.TakeQueued().Select(m => m.Text)).IsEquivalentTo(["keep me"], CollectionOrdering.Matching);
        await Assert.That(sut.GetQueued()).IsEmpty();
    }

    [Test]
    public async Task RemoveQueued_WhileAToolRuns_DropsOnlyThatMessage()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "read")]).Enqueue([ScriptedChatClient.Text("fin")]);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var sut = Create(client, HoldingTools(started, release));
        var turn = sut.SendAsync("hi", TestTargets.Create());
        await started.Task.Bounded();
        sut.Queue("one");
        sut.Queue("two");
        var firstId = sut.GetQueued()[0].Id;

        // Act
        var removed = sut.RemoveQueued(firstId);
        release.SetResult();
        await turn.Bounded();

        // Assert
        await Assert.That(removed).IsTrue();
        await Assert.That(sut.Entries[2].Text).IsEqualTo("two");
        await Assert.That(client.Requests[1][^1].Text).IsEqualTo("two");
    }

    [Test]
    public async Task RemoveQueued_UnknownId_ReturnsFalseAndKeepsTheMessage()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "read")]).Enqueue([ScriptedChatClient.Text("fin")]);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var sut = Create(client, HoldingTools(started, release));
        var turn = sut.SendAsync("hi", TestTargets.Create());
        await started.Task.Bounded();
        sut.Queue("one");

        // Act
        var removed = sut.RemoveQueued(Guid.NewGuid());
        var queued = sut.GetQueued();
        release.SetResult();
        await turn.Bounded();

        // Assert
        await Assert.That(removed).IsFalse();
        await Assert.That(queued.Select(m => m.Text)).IsEquivalentTo(["one"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Queue_WithStaleRunId_ReturnsFalseAndDoesNotQueueIntoNewReply()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "read")])
            .Enqueue([ScriptedChatClient.Text("first done")])
            .Enqueue([ScriptedChatClient.Call("c2", "read")])
            .Enqueue([ScriptedChatClient.Text("second done")]);
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var callCount = 0;
        var tool = new FakeTool("read", isReadOnly: true, async (_, ct) =>
        {
            var n = Interlocked.Increment(ref callCount);
            if (n == 1)
            {
                firstStarted.SetResult();
                await firstRelease.Task.WaitAsync(TestTimeouts.Default, ct);
            }
            else
            {
                secondStarted.SetResult();
                await secondRelease.Task.WaitAsync(TestTimeouts.Default, ct);
            }

            return ToolResult.Ok("ok");
        });
        using var sut = Create(client, new ToolSet([tool], new ToolContext(Path.GetTempPath()), _time));
        var firstTurn = sut.SendAsync("first", TestTargets.Create());
        await firstStarted.Task.Bounded();
        var firstRunId = sut.ActiveRunId;
        firstRelease.SetResult();
        await firstTurn.Bounded();

        var secondTurn = sut.SendAsync("second", TestTargets.Create());
        await secondStarted.Task.Bounded();

        // Act
        var queued = sut.Queue("for first reply", [], QueueMode.Steer, firstRunId);
        secondRelease.SetResult();
        await secondTurn.Bounded();

        // Assert
        await Assert.That(firstRunId).IsGreaterThan(0);
        await Assert.That(queued).IsFalse();
        await Assert.That(sut.Entries).DoesNotContain(e => e.Text == "for first reply");
    }

    [Test]
    public async Task SendAsync_AfterAnAddedMessageTheRunIsStoppedDuringCompaction_RestoredChatEqualsTheLiveChat()
    {
        // Arrange
        var usage = new UsageContent(new UsageDetails { InputTokenCount = 6_000, OutputTokenCount = 10 });
        using var client = new ScriptedChatClient([new ChatResponseUpdate(ChatRole.Assistant, [usage])])
            .Enqueue([ScriptedChatClient.Text("sum")]);
        Chat? holder = null;
        var log = IChatLog.Mock();
        log.AppendAsync(Any<IReadOnlyCollection<ChatEvent>>(), Any<CancellationToken>())
            .Returns(async (IReadOnlyCollection<ChatEvent> events, CancellationToken cancellationToken) =>
            {
                await _log.AppendAsync(events, cancellationToken);
                if (events.OfType<AssistantStartEvent>().Any())
                {
                    holder!.Queue("steer");
                }

                if (events.OfType<UserMessageEvent>().Any(e => e.Origin == UserMessageOrigin.Steer))
                {
                    holder!.Stop();
                }
            });
        using var live = Create(client, log: log.Object);
#pragma warning disable IDISP001 // The chat is disposed by the using declaration; the log callback only needs a reference.
        holder = live;
#pragma warning restore IDISP001
        await live.SendAsync(new string('x', 8_000), TestTargets.Create());

        // Act
        using var sut = Create(client);
        sut.Restore(_log.Events);

        // Assert
        await Assert.That(client.Requests).Count().IsEqualTo(2);
        await Assert.That(live.Entries.Select(e => (e.Role, e.Status))).IsEquivalentTo(
            new (ChatRole, EntryStatus)[]
            {
                (ChatRole.User, EntryStatus.Done),
                (ChatRole.Assistant, EntryStatus.Done),
                (ChatRole.User, EntryStatus.Done),
                (ChatRole.Assistant, EntryStatus.Cancelled),
            },
            CollectionOrdering.Matching);
        await Assert.That(_log.Events.OfType<AssistantEndEvent>().Select(e => e.EntryId)).HasDistinctItems();
        await Assert.That(sut.Entries.Select(e => (e.Role, e.Text, e.Status))).IsEquivalentTo(live.Entries.Select(e => (e.Role, e.Text, e.Status)), CollectionOrdering.Matching);
        await Assert.That(sut.GetHistory().Select(m => (m.Role, m.Text))).IsEquivalentTo(live.GetHistory().Select(m => (m.Role, m.Text)), CollectionOrdering.Matching);
        await Assert.That(live.CanRetry).IsTrue();
    }

    [Test]
    public async Task SendAsync_AMessageQueuedForAnEarlierReplyIsStillThere_DoesNotInjectItIntoTheNewReply()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "read")]).Enqueue([ScriptedChatClient.Text("never")]).Enqueue([ScriptedChatClient.Text("ok")]);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var sut = Create(client, HoldingTools(started, release));
        var turn = sut.SendAsync("hi", TestTargets.Create());
        await started.Task.Bounded();
        sut.Queue("stale");
        sut.Stop();
        await turn.Bounded();

        // Act
        await sut.SendAsync("fresh", TestTargets.Create());

        // Assert
        await Assert.That(client.Requests[^1].Select(m => m.Text)).DoesNotContain("stale");
        await Assert.That(sut.Entries).DoesNotContain(e => e.Origin == UserMessageOrigin.Steer);
        await Assert.That(sut.GetQueued()).IsEmpty();
    }

    [Test]
    public async Task SendAsync_AfterTheQueuedMessagesWereTaken_DoesNotSendThemAgain()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "read")]).Enqueue([ScriptedChatClient.Text("ok")]);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var sut = Create(client, HoldingTools(started, release));
        var turn = sut.SendAsync("hi", TestTargets.Create());
        await started.Task.Bounded();
        sut.Queue("old");
        sut.Stop();
        await turn.Bounded();
        sut.TakeQueued();

        // Act
        await sut.SendAsync("fresh", TestTargets.Create());

        // Assert
        await Assert.That(client.Requests[^1].Select(m => m.Text)).DoesNotContain("old");
    }

    [Test]
    public async Task CanRetry_AfterAStoppedTurnWithAnAddedMessage_IsTrueAndRetryKeepsIt()
    {
        // Arrange
        var at = DateTimeOffset.UnixEpoch;
        var user = Guid.NewGuid();
        var reply = Guid.NewGuid();
        var steer = Guid.NewGuid();
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("again")]);
        using var sut = Create(client);
        sut.Restore(
        [
            new UserMessageEvent(at, user, "hi"),
            new AssistantStartEvent(at, reply, null),
            new AssistantDeltaEvent(at, reply, "part", string.Empty),
            new AssistantEndEvent(at, reply, EntryStatus.Done, null, null),
            new UserMessageEvent(at, steer, "more", null, UserMessageOrigin.Steer),
        ]);

        // Act
        var canRetry = sut.CanRetry;
        await sut.RetryAsync(TestTargets.Create());

        // Assert
        await Assert.That(canRetry).IsTrue();
        await Assert.That(client.Requests[0].Select(m => m.Text)).IsEquivalentTo(["hi", "part", "more"], CollectionOrdering.Matching);
        await Assert.That(sut.Entries.Select(e => e.Text)).IsEquivalentTo(["hi", "part", "more", "again"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Queue_SteerWhileCommandRuns_SignalsCommandSteerTokenWhileAfterReplyDoesNot()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "cmd")])
            .Enqueue([ScriptedChatClient.Text("steered")])
            .Enqueue([ScriptedChatClient.Text("after")]);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var steerFired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tool = new CommandFakeTool("cmd", async (ctx, ct) =>
        {
            started.TrySetResult();
            using var _ = ctx.Steer.Register(() => steerFired.TrySetResult());
            await steerFired.Task.WaitAsync(TestTimeouts.Default, ct);
            return ToolResult.Ok("moved");
        });
        using var sut = Create(client, new ToolSet([tool], new ToolContext(Path.GetTempPath()), TimeProvider.System));
        sut.Permissions.Settings = new PermissionSettings(AccessLevel.Unrestricted, ApprovalMode.AutoApprove);
        var turn = sut.SendAsync("hi", TestTargets.Create());
        await started.Task.Bounded();

        // Act
        await Assert.That(sut.Queue("later", QueueMode.AfterReply)).IsTrue();
        await Assert.That(steerFired.Task.IsCompleted).IsFalse();
        await Assert.That(sut.Queue("now", QueueMode.Steer)).IsTrue();
        await steerFired.Task.Bounded();
        await turn.Bounded();

        // Assert
        await Assert.That(client.Requests).Count().IsEqualTo(3);
        await Assert.That(client.Requests[1][^1].Text).IsEqualTo("now");
        await Assert.That(client.Requests[2][^1].Text).IsEqualTo("later");
    }

    private static ToolSet HoldingTools(TaskCompletionSource started, TaskCompletionSource release)
    {
        var read = new FakeTool("read", isReadOnly: true, async (_, ct) =>
        {
            started.TrySetResult();
            await release.Task.WaitAsync(TestTimeouts.Default, ct);
            return ToolResult.Ok("read done");
        });
        return new ToolSet([read], new ToolContext(Path.GetTempPath()), TimeProvider.System);
    }

    private Chat Create(ScriptedChatClient client, ToolSet? tools = null, IChatLog? log = null)
    {
        return new Chat((_, _) => Task.FromResult<IChatClient>(client), _time, log ?? _log) { Tools = tools };
    }

    private sealed class CommandFakeTool(string name, Func<ToolContext, CancellationToken, Task<ToolResult>> run) : ITool
    {
        public string Name => name;

        public string Description => name;

        public string InputSchema => "{}";

        public bool IsReadOnly => false;

        public bool RunsCommands => true;

        public TimeSpan Timeout => TimeSpan.FromSeconds(10);

        public string Summarize(System.Text.Json.JsonElement arguments)
        {
            return name;
        }

        public Task<ToolResult> ExecuteAsync(ToolArguments arguments, ToolContext context, CancellationToken cancellationToken)
        {
            return run(context, cancellationToken);
        }
    }
}

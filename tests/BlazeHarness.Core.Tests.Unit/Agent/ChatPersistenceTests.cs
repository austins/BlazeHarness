using BlazeHarness.Core.Agent;
using BlazeHarness.Core.Chats.Events;
using BlazeHarness.Tests.Shared;
using BlazeHarness.Tests.Shared.Agent;
using BlazeHarness.Tests.Shared.Chats;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Time.Testing;

namespace BlazeHarness.Core.Tests.Unit.Agent;

internal sealed class ChatPersistenceTests
{
    private readonly RecordingChatLog _log = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

    [Test]
    public async Task SendAsync_SavesTheUserMessageThenTheReplyInBatches()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("Hel"), ScriptedChatClient.Text("lo")]);
        using var sut = Create(client);

        // Act
        await sut.SendAsync("hi", TestTargets.Create());

        // Assert
        await Assert.That(_log.Events.Select(e => e.GetType())).IsEquivalentTo(
            [
                typeof(UserMessageEvent),
                typeof(AssistantStartEvent),
                typeof(AssistantDeltaEvent),
                typeof(AssistantEndEvent),
            ],
            CollectionOrdering.Matching);
        await Assert.That(_log.Events.OfType<AssistantDeltaEvent>().Single().Text).IsEqualTo("Hello");
        await Assert.That(_log.Events.OfType<AssistantEndEvent>().Single().Status).IsEqualTo(EntryStatus.Done);
        await Assert.That(_log.Events.OfType<AssistantStartEvent>().Single().EntryId).IsEqualTo(sut.Entries[1].Id);
    }

    [Test]
    public async Task SendAsync_WhenTheFlushIntervalPasses_SavesTextBeforeTheReplyEnds()
    {
        // Arrange
        var time = new FakeTimeProvider { AutoAdvanceAmount = TimeSpan.FromMilliseconds(300) };
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("a"), ScriptedChatClient.Text("b"), ScriptedChatClient.Text("c")]);
        using var sut = Create(client, time);

        // Act
        await sut.SendAsync("hi", TestTargets.Create());

        // Assert
        var deltas = _log.Events.OfType<AssistantDeltaEvent>().ToList();
        await Assert.That(deltas.Count).IsGreaterThan(1);
        await Assert.That(string.Concat(deltas.Select(d => d.Text))).IsEqualTo("abc");
    }

    [Test]
    public async Task SendAsync_ReplyFails_SavesTheFailureWithTheTextSoFar()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("part")], failure: new InvalidOperationException("boom"));
        using var sut = Create(client);

        // Act
        await sut.SendAsync("hi", TestTargets.Create());

        // Assert
        var end = _log.Events.OfType<AssistantEndEvent>().Single();
        await Assert.That(end.Status).IsEqualTo(EntryStatus.Failed);
        await Assert.That(end.Error).IsEqualTo("boom");
        await Assert.That(_log.Events.OfType<AssistantDeltaEvent>().Single().Text).IsEqualTo("part");
    }

    [Test]
    public async Task SendAsync_SavingFails_StillCompletesTheReply()
    {
        // Arrange
        _log.FailWith = new IOException("disk full");
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("ok")]);
        using var sut = Create(client);

        // Act
        await sut.SendAsync("hi", TestTargets.Create());

        // Assert
        await Assert.That(sut.Entries[1].Text).IsEqualTo("ok");
        await Assert.That(sut.Entries[1].Status).IsEqualTo(EntryStatus.Done);
    }

    [Test]
    public async Task RetryAsync_SavesARewindToTheUserMessage()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("part")], failure: new InvalidOperationException("boom"))
            .Enqueue([ScriptedChatClient.Text("good")]);
        using var sut = Create(client);
        await sut.SendAsync("hi", TestTargets.Create());
        var userId = sut.Entries[0].Id;

        // Act
        await sut.RetryAsync(TestTargets.Create());

        // Assert
        await Assert.That(_log.Events.OfType<RewindEvent>().Single().ToEntryId).IsEqualTo(userId);
        await Assert.That(ContainsInConsecutiveOrder(_log.Events.Select(e => e.GetType()).ToList(), typeof(RewindEvent), typeof(AssistantStartEvent))).IsTrue();
    }

    [Test]
    public async Task SendAsync_WhileAReplyRuns_IsIgnored()
    {
        // Arrange
        var gate = new TaskCompletionSource<IChatClient>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("first")]);
        #pragma warning disable IDISP013, VSTHRD003 // The test holds the factory open with its own task source.
        using var sut = new Chat((_, _) => gate.Task, _time, _log);
#pragma warning restore IDISP013, VSTHRD003
        var first = sut.SendAsync("one", TestTargets.Create());

        // Act
        await sut.SendAsync("two", TestTargets.Create());
        gate.SetResult(client);
        await first.Bounded();

        // Assert
        await Assert.That(sut.Entries.Select(e => e.Text)).IsEquivalentTo(["one", "first"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Entries_WhileStreaming_IsASnapshotThatDoesNotChange()
    {
        // Arrange
        var gate = new TaskCompletionSource<IChatClient>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("x")]);
        #pragma warning disable IDISP013, VSTHRD003 // The test holds the factory open with its own task source.
        using var sut = new Chat((_, _) => gate.Task, _time, _log);
#pragma warning restore IDISP013, VSTHRD003
        var turn = sut.SendAsync("one", TestTargets.Create());
        var before = sut.Entries;

        // Act
        gate.SetResult(client);
        await turn.Bounded();

        // Assert
        await Assert.That(before.Count).IsLessThanOrEqualTo(2);
        await Assert.That(sut.Entries).Count().IsEqualTo(2);
    }

    [Test]
    public async Task Restore_RebuildsEntriesAndHistoryFromASavedChat(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("Hel"), ScriptedChatClient.Text("lo")]);
        using var original = Create(client);
        await original.SendAsync("hi", TestTargets.Create());
        using var sut = new Chat((_, _) => throw new InvalidOperationException(), TimeProvider.System);

        // Act
        sut.Restore(await _log.ReadAsync(cancellationToken));

        // Assert
        await Assert.That(sut.Entries.Select(e => (e.Id, e.Role, e.Text, e.Status))).IsEquivalentTo(original.Entries.Select(e => (e.Id, e.Role, e.Text, e.Status)), CollectionOrdering.Matching);
        await Assert.That(sut.GetHistory().Select(m => m.Text)).IsEquivalentTo(["hi", "Hello"], CollectionOrdering.Matching);
        await Assert.That(sut.Entries[1].Label).IsEqualTo("P1 · fast");
    }

    [Test]
    public async Task SendAsync_StampsTheUserMessageWhenSentAndTheReplyWhenFinished()
    {
        // Arrange
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 14, 55, 0, TimeSpan.Zero)) { AutoAdvanceAmount = TimeSpan.FromMinutes(1) };
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("ok")]);
        using var sut = Create(client, time);

        // Act
        await sut.SendAsync("hi", TestTargets.Create());

        // Assert
        await Assert.That(sut.Entries[0].At).IsEqualTo(_log.Events.OfType<UserMessageEvent>().Single().At);
        await Assert.That(sut.Entries[1].At).IsEqualTo(_log.Events.OfType<AssistantEndEvent>().Single().At);
        await Assert.That(sut.Entries[1].At).IsAfter(sut.Entries[0].At);
    }

    [Test]
    public async Task Restore_KeepsTheOriginalTimes_AndAnInterruptedReplyKeepsItsStartTime()
    {
        // Arrange
        var first = new DateTimeOffset(2026, 3, 1, 9, 0, 0, TimeSpan.Zero);
        var done = Guid.NewGuid();
        var cut = Guid.NewGuid();
        using var sut = new Chat((_, _) => throw new InvalidOperationException(), TimeProvider.System);

        // Act
        sut.Restore(
        [
            new UserMessageEvent(first, Guid.NewGuid(), "one"),
            new AssistantStartEvent(first.AddMinutes(1), done, null),
            new AssistantEndEvent(first.AddMinutes(2), done, EntryStatus.Done, null, null),
            new UserMessageEvent(first.AddMinutes(3), Guid.NewGuid(), "two"),
            new AssistantStartEvent(first.AddMinutes(4), cut, null),
            new AssistantDeltaEvent(first.AddMinutes(5), cut, "half", string.Empty),
        ]);

        // Assert
        await Assert.That(sut.Entries.Select(e => e.At)).IsEquivalentTo(new[] { first, first.AddMinutes(2), first.AddMinutes(3), first.AddMinutes(4) }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task Restore_ReplyWithNoEnd_IsInterruptedAndCanBeRetried()
    {
        // Arrange
        var user = Guid.NewGuid();
        var reply = Guid.NewGuid();
        var at = DateTimeOffset.UnixEpoch;
        using var sut = new Chat((_, _) => throw new InvalidOperationException(), TimeProvider.System);

        // Act
        sut.Restore(
        [
            new UserMessageEvent(at, user, "hi"),
            new AssistantStartEvent(at, reply, "P1 · fast"),
            new AssistantDeltaEvent(at, reply, "half an ans", string.Empty),
        ]);

        // Assert
        await Assert.That(sut.Entries[1].Status).IsEqualTo(EntryStatus.Interrupted);
        await Assert.That(sut.Entries[1].Text).IsEqualTo("half an ans");
        await Assert.That(sut.CanRetry).IsTrue();
        await Assert.That(sut.GetHistory().Select(m => m.Text)).IsEquivalentTo(["hi", "half an ans"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Restore_ReplyCutOffBeforeAnyText_KeepsAReplyBetweenTheUserMessages()
    {
        // Arrange
        var at = DateTimeOffset.UnixEpoch;
        var reply = Guid.NewGuid();
        using var sut = new Chat((_, _) => throw new InvalidOperationException(), TimeProvider.System);

        // Act
        sut.Restore(
        [
            new UserMessageEvent(at, Guid.NewGuid(), "a"),
            new AssistantStartEvent(at, reply, "P1 · fast"),
            new UserMessageEvent(at, Guid.NewGuid(), "b"),
        ]);

        // Assert
        await Assert.That(sut.GetHistory().Select(m => m.Role)).IsEquivalentTo(new[] { ChatRole.User, ChatRole.Assistant, ChatRole.User }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task EditAsync_SavesARewindThenTheNewMessage()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("one")])
            .Enqueue([ScriptedChatClient.Text("two")])
            .Enqueue([ScriptedChatClient.Text("again")]);
        using var sut = Create(client);
        await sut.SendAsync("a", TestTargets.Create());
        await sut.SendAsync("b", TestTargets.Create());
        var keep = sut.Entries[1].Id;

        // Act
        await sut.EditAsync(sut.Entries[2].Id, "b2", TestTargets.Create());

        // Assert
        await Assert.That(_log.Events.OfType<RewindEvent>().Single().ToEntryId).IsEqualTo(keep);
        await Assert.That(_log.Events.Select(e => e.GetType()).TakeLast(5)).IsEquivalentTo(
            [
                typeof(RewindEvent),
                typeof(UserMessageEvent),
                typeof(AssistantStartEvent),
                typeof(AssistantDeltaEvent),
                typeof(AssistantEndEvent),
            ],
            CollectionOrdering.Matching);
        await Assert.That(_log.Events.OfType<UserMessageEvent>().Last().Text).IsEqualTo("b2");
    }

    [Test]
    public async Task Restore_AfterEditingTheFirstMessage_ShowsOnlyTheNewConversation(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("one")])
            .Enqueue([ScriptedChatClient.Text("fresh")]);
        using var edited = Create(client);
        await edited.SendAsync("a", TestTargets.Create());
        await edited.EditAsync(edited.Entries[0].Id, "a2", TestTargets.Create());
        using var sut = new Chat((_, _) => throw new InvalidOperationException(), TimeProvider.System);

        // Act
        sut.Restore(await _log.ReadAsync(cancellationToken));

        // Assert
        await Assert.That(sut.Entries.Select(e => e.Text)).IsEquivalentTo(["a2", "fresh"], CollectionOrdering.Matching);
        await Assert.That(sut.GetHistory().Select(m => m.Text)).IsEquivalentTo(["a2", "fresh"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Restore_Rewind_DropsLaterMessagesFromTheConversation()
    {
        // Arrange
        var user = Guid.NewGuid();
        var failed = Guid.NewGuid();
        var good = Guid.NewGuid();
        var at = DateTimeOffset.UnixEpoch;
        using var sut = new Chat((_, _) => throw new InvalidOperationException(), TimeProvider.System);

        // Act
        sut.Restore(
        [
            new UserMessageEvent(at, user, "hi"),
            new AssistantStartEvent(at, failed, null),
            new AssistantDeltaEvent(at, failed, "bad", string.Empty),
            new AssistantEndEvent(at, failed, EntryStatus.Failed, "boom", null),
            new RewindEvent(at, user),
            new AssistantStartEvent(at, good, null),
            new AssistantDeltaEvent(at, good, "good", string.Empty),
            new AssistantEndEvent(at, good, EntryStatus.Done, null, null),
        ]);

        // Assert
        await Assert.That(sut.Entries.Select(e => e.Text)).IsEquivalentTo(["hi", "good"], CollectionOrdering.Matching);
        await Assert.That(sut.GetHistory().Select(m => m.Text)).IsEquivalentTo(["hi", "good"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Restore_ReplyWithWarnings_KeepsThem()
    {
        // Arrange
        var at = DateTimeOffset.UnixEpoch;
        var reply = Guid.NewGuid();
        using var sut = new Chat((_, _) => throw new InvalidOperationException(), TimeProvider.System);

        // Act
        sut.Restore(
        [
            new UserMessageEvent(at, Guid.NewGuid(), "hi"),
            new AssistantStartEvent(at, reply, null),
            new AssistantEndEvent(at, reply, EntryStatus.Done, null, null, ReplyWarnings.ResponseTruncated | ReplyWarnings.CompactionFailed),
        ]);

        // Assert
        await Assert.That(sut.Entries[^1].Warnings).IsEqualTo(ReplyWarnings.ResponseTruncated | ReplyWarnings.CompactionFailed);
    }

    [Test]
    public async Task SendAsync_ReplyCutOff_MarksTheEntry()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("part"), new ChatResponseUpdate { FinishReason = ChatFinishReason.Length }]);
        using var sut = Create(client);

        // Act
        await sut.SendAsync("hi", TestTargets.Create());

        // Assert
        await Assert.That(sut.Entries[^1].Warnings).IsEqualTo(ReplyWarnings.ResponseTruncated);
    }

    [Test]
    public async Task Restore_ThenSend_ContinuesWithTheSavedHistory()
    {
        // Arrange
        var at = DateTimeOffset.UnixEpoch;
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("again")]);
        using var sut = Create(client);
        var user = Guid.NewGuid();
        var reply = Guid.NewGuid();
        sut.Restore(
        [
            new UserMessageEvent(at, user, "hi"),
            new AssistantStartEvent(at, reply, null),
            new AssistantDeltaEvent(at, reply, "hello", string.Empty),
            new AssistantEndEvent(at, reply, EntryStatus.Done, null, null),
        ]);

        // Act
        await sut.SendAsync("more", TestTargets.Create());

        // Assert
        await Assert.That(client.Requests[0].Select(m => m.Text)).IsEquivalentTo(["hi", "hello", "more"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Restore_NotEmpty_Throws()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("x")]);
        using var sut = Create(client);
        await sut.SendAsync("hi", TestTargets.Create());

        // Act
        var act = () => sut.Restore([]);

        // Assert
        await Assert.That(act).Throws<InvalidOperationException>();
    }

    private static bool ContainsInConsecutiveOrder<T>(List<T> items, params T[] expected)
    {
        return items.Count >= expected.Length
            && Enumerable.Range(0, items.Count - expected.Length + 1).Any(start => items.Skip(start).Take(expected.Length).SequenceEqual(expected));
    }

    private Chat Create(ScriptedChatClient client, TimeProvider? time = null)
    {
        return new((_, _) => Task.FromResult<IChatClient>(client), time ?? _time, _log);
    }
}

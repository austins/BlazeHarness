using BlazeHarness.Core.Agent;
using BlazeHarness.Core.Chats.Events;
using BlazeHarness.Core.Permissions;
using BlazeHarness.Core.Tools;
using BlazeHarness.Tests.Shared;
using BlazeHarness.Tests.Shared.Agent;
using BlazeHarness.Tests.Shared.Chats;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Time.Testing;

namespace BlazeHarness.Core.Tests.Unit.Agent;

internal sealed class ChatToolTests
{
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly RecordingChatLog _log = new();
    private readonly FakeTimeProvider _time = new(Start);

    [Test]
    public async Task SendAsync_ReadOnlyCall_AddsAnEntryPerResponseAndSavesTheCall()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("Looking"), ScriptedChatClient.Call("c1", "read", """{"a":1}""")])
            .Enqueue([ScriptedChatClient.Text("Found it")]);
        using var sut = Create(client, new FakeTool("read", isReadOnly: true));

        // Act
        await sut.SendAsync("go", TestTargets.Create());

        // Assert
        await Assert.That(sut.Entries.Select(e => (e.Role.Value, e.Text))).IsEquivalentTo(new[] { ("user", "go"), ("assistant", "Looking"), ("assistant", "Found it") }, CollectionOrdering.Matching);
        var call = await Assert.That(sut.Entries[1].ToolCalls).HasSingleItem();
        await Assert.That((call.Name, call.Status, call.Output, call.Summary)).IsEqualTo(("read", ToolCallStatus.Succeeded, "read done", "fake read"));
        await Assert.That(sut.Entries[1].Status).IsEqualTo(EntryStatus.Done);
        await Assert.That(_log.Events.OfType<ToolCallEvent>().Single().ArgumentsJson).IsEqualTo("""{"a":1}""");
        await Assert.That(_log.Events.OfType<ToolResultEvent>().Single().Status).IsEqualTo(ToolCallStatus.Succeeded);
        await Assert.That(sut.GetHistory().Select(m => m.Role)).IsEquivalentTo(new[] { ChatRole.User, ChatRole.Assistant, ChatRole.Tool, ChatRole.Assistant }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task SendAsync_WriteCall_WaitsForApprovalThenRuns(CancellationToken cancellationToken)
    {
        // Arrange
        var write = new FakeTool("write", isReadOnly: false);
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "write")])
            .Enqueue([ScriptedChatClient.Text("done")]);
        using var sut = Create(client, write);
        var turn = sut.SendAsync("go", TestTargets.Create());
        await WaitForStatus(sut, ToolCallStatus.AwaitingApproval, cancellationToken);
        await Assert.That(write.Started).IsEqualTo(0);

        // Act
        var answered = sut.Approve("c1", ApprovalChoice.AllowOnce);
        await turn.Bounded();

        // Assert
        await Assert.That(answered).IsTrue();
        await Assert.That(write.Started).IsEqualTo(1);
        await Assert.That(sut.Entries[1].ToolCalls.Single().Status).IsEqualTo(ToolCallStatus.Succeeded);
    }

    [Test]
    public async Task SendAsync_WriteCallDenied_RecordsTheDenial(CancellationToken cancellationToken)
    {
        // Arrange
        var write = new FakeTool("write", isReadOnly: false);
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "write")])
            .Enqueue([ScriptedChatClient.Text("ok")]);
        using var sut = Create(client, write);
        var turn = sut.SendAsync("go", TestTargets.Create());
        await WaitForStatus(sut, ToolCallStatus.AwaitingApproval, cancellationToken);

        // Act
        sut.Approve("c1", ApprovalChoice.Deny);
        await turn.Bounded();

        // Assert
        await Assert.That(write.Started).IsEqualTo(0);
        await Assert.That(sut.Entries[1].ToolCalls.Single().Status).IsEqualTo(ToolCallStatus.Denied);
        await Assert.That(_log.Events.OfType<ToolResultEvent>().Single().Status).IsEqualTo(ToolCallStatus.Denied);
    }

    [Test]
    public async Task SendAsync_ApprovalNeverAnswered_DeniesTheCallAfterTheTimeout(CancellationToken cancellationToken)
    {
        // Arrange
        var write = new FakeTool("write", isReadOnly: false);
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "write")])
            .Enqueue([ScriptedChatClient.Text("ok")]);
        using var sut = Create(client, write);
        var turn = sut.SendAsync("go", TestTargets.Create());
        await WaitForStatus(sut, ToolCallStatus.AwaitingApproval, cancellationToken);

        // Act
        _time.Advance(Chat.ApprovalTimeout);
        await turn.Bounded();

        // Assert
        await Assert.That(write.Started).IsEqualTo(0);
        await Assert.That(sut.Entries[1].ToolCalls.Single().Status).IsEqualTo(ToolCallStatus.Denied);
        await Assert.That(sut.IsRunning).IsFalse();
    }

    [Test]
    public async Task Stop_WhileAwaitingApproval_CancelsTheCallAndTheReply(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "write")]);
        using var sut = Create(client, new FakeTool("write", isReadOnly: false));
        var turn = sut.SendAsync("go", TestTargets.Create());
        await WaitForStatus(sut, ToolCallStatus.AwaitingApproval, cancellationToken);

        // Act
        sut.Stop();
        await turn.Bounded();

        // Assert
        await Assert.That(sut.Entries[1].ToolCalls.Single().Status).IsEqualTo(ToolCallStatus.Cancelled);
        await Assert.That(sut.Entries[1].Status).IsEqualTo(EntryStatus.Cancelled);
        await Assert.That(sut.GetHistory()[^1].Role).IsEqualTo(ChatRole.Tool);
        await Assert.That(sut.Approve("c1", ApprovalChoice.AllowOnce)).IsFalse();
    }

    [Test]
    public async Task Approve_NoCallWaiting_ReturnsFalse()
    {
        // Arrange
        using var client = new ScriptedChatClient();
        using var sut = Create(client, new FakeTool("read", isReadOnly: true));

        // Act
        var answered = sut.Approve("nope", ApprovalChoice.AllowOnce);

        // Assert
        await Assert.That(answered).IsFalse();
    }

    [Test]
    public async Task Restore_ReplyWithToolCalls_RebuildsEntriesAndHistory(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("Looking"), ScriptedChatClient.Call("c1", "read", """{"a":1}""")])
            .Enqueue([ScriptedChatClient.Text("Found it")]);
        using var original = Create(client, new FakeTool("read", isReadOnly: true));
        await original.SendAsync("go", TestTargets.Create());
        using var sut = new Chat((_, _) => throw new InvalidOperationException(), TimeProvider.System);

        // Act
        sut.Restore(await _log.ReadAsync(cancellationToken));

        // Assert
        await Assert.That(sut.Entries.Select(e => (e.Text, e.Status))).IsEquivalentTo(original.Entries.Select(e => (e.Text, e.Status)), CollectionOrdering.Matching);
        var restoredCall = sut.Entries[1].ToolCalls.Single();
        var originalCall = original.Entries[1].ToolCalls.Single();
        await Assert.That(restoredCall.CallId).IsEqualTo(originalCall.CallId);
        await Assert.That(restoredCall.Name).IsEqualTo(originalCall.Name);
        await Assert.That(restoredCall.ArgumentsJson).IsEqualTo(originalCall.ArgumentsJson);
        await Assert.That(restoredCall.Summary).IsEqualTo(originalCall.Summary);
        await Assert.That(restoredCall.Status).IsEqualTo(originalCall.Status);
        await Assert.That(restoredCall.Output).IsEqualTo(originalCall.Output);
        await Assert.That(restoredCall.LiveOutput).IsEqualTo(originalCall.LiveOutput);
        await Assert.That(restoredCall.ApprovalReason).IsEqualTo(originalCall.ApprovalReason);
        await Assert.That(restoredCall.CanRemember).IsEqualTo(originalCall.CanRemember);
        await Assert.That(restoredCall.Images).IsEquivalentTo(originalCall.Images, CollectionOrdering.Matching);
        await Assert.That(restoredCall.PendingHosts).IsEquivalentTo(originalCall.PendingHosts);
        await Assert.That(restoredCall.ChangePreview).IsEqualTo(originalCall.ChangePreview);
        await Assert.That(sut.GetHistory().Select(m => m.Role)).IsEquivalentTo(original.GetHistory().Select(m => m.Role), CollectionOrdering.Matching);
        await Assert.That(sut.GetHistory()[1].Contents.OfType<FunctionCallContent>().Single().CallId).IsEqualTo("c1");
        await Assert.That(sut.GetHistory()[2].Contents.OfType<FunctionResultContent>().Single().Result).IsEqualTo("read done");
    }

    [Test]
    public async Task Restore_CallWithoutResult_MarksCallAndReplyInterrupted()
    {
        // Arrange
        var user = Guid.NewGuid();
        var reply = Guid.NewGuid();
        using var sut = new Chat((_, _) => throw new InvalidOperationException(), TimeProvider.System);

        // Act
        sut.Restore(
        [
            new UserMessageEvent(Start, user, "go"),
            new AssistantStartEvent(Start, reply, "P1 · fast"),
            new ToolCallEvent(Start, reply, "c1", "write", "{}", "fake write"),
            new AssistantEndEvent(Start, reply, EntryStatus.Done, null, null),
        ]);

        // Assert
        await Assert.That(sut.Entries[1].Status).IsEqualTo(EntryStatus.Interrupted);
        await Assert.That(sut.Entries[1].ToolCalls.Single().Status).IsEqualTo(ToolCallStatus.Interrupted);
        await Assert.That(sut.CanRetry).IsTrue();
        await Assert.That(sut.GetHistory()[^1].Role).IsEqualTo(ChatRole.Tool);
        await Assert.That(sut.GetHistory()[^1].Contents.OfType<FunctionResultContent>().Single().CallId).IsEqualTo("c1");
    }

    [Test]
    public async Task RetryAsync_InterruptedReplyWithCalls_KeepsItAndContinuesFromItsResults()
    {
        // Arrange
        var user = Guid.NewGuid();
        var reply = Guid.NewGuid();
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("fin")]);
        using var sut = Create(client, new FakeTool("write", isReadOnly: false));
        sut.Restore(
        [
            new UserMessageEvent(Start, user, "go"),
            new AssistantStartEvent(Start, reply, null),
            new ToolCallEvent(Start, reply, "c1", "write", "{}", string.Empty),
        ]);

        // Act
        await sut.RetryAsync(TestTargets.Create());

        // Assert
        await Assert.That(_log.Events.OfType<RewindEvent>()).IsEmpty();
        await Assert.That(sut.Entries.Select(e => e.Role.Value)).IsEquivalentTo(["user", "assistant", "assistant"], CollectionOrdering.Matching);
        await Assert.That(client.Requests.Single()[^1].Role).IsEqualTo(ChatRole.Tool);
    }

    [Test]
    public async Task EditAsync_AfterAToolChain_DropsEveryEntryAndMessageAfterTheEditedOne()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "read")])
            .Enqueue([ScriptedChatClient.Text("first answer")])
            .Enqueue([ScriptedChatClient.Text("second answer")]);
        using var sut = Create(client, new FakeTool("read", isReadOnly: true));
        await sut.SendAsync("go", TestTargets.Create());

        // Act
        await sut.EditAsync(sut.Entries[0].Id, "go again", TestTargets.Create());

        // Assert
        await Assert.That(sut.Entries.Select(e => e.Text)).IsEquivalentTo(["go again", "second answer"], CollectionOrdering.Matching);
        await Assert.That(sut.GetHistory().Select(m => m.Role)).IsEquivalentTo(new[] { ChatRole.User, ChatRole.Assistant }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task SendAsync_ExtraTools_AreOfferedAndCalledForTheReply()
    {
        // Arrange
        var extra = new FakeTool("server__lookup", isReadOnly: false);
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "server__lookup")])
            .Enqueue([ScriptedChatClient.Text("done")]);
        using var sut = Create(client, new FakeTool("read", isReadOnly: true));
        sut.ExtraTools = _ => Task.FromResult<IReadOnlyList<ITool>>([extra]);
        sut.Permissions.Settings = new PermissionSettings(AccessLevel.WriteInFolder, ApprovalMode.NeverAsk);

        // Act
        await sut.SendAsync("go", TestTargets.Create());

        // Assert
        await Assert.That(client.Options[0]!.Tools!.Select(t => t.Name)).IsEquivalentTo(["read", "server__lookup"]);
        await Assert.That(extra.Started).IsEqualTo(1);
    }

    [Test]
    public async Task SendAsync_ToolDefinitionsAloneExceedTheContext_FailsWithAHintInsteadOfSending()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("never")]);
        using var sut = Create(client, new FakeTool("read", isReadOnly: true));
        sut.ExtraTools = _ => Task.FromResult<IReadOnlyList<ITool>>([.. Enumerable.Range(0, 100).Select(i => new FakeTool($"server__tool_{i}", isReadOnly: true))]);

        // Act
        await sut.SendAsync("go", TestTargets.Create(contextWindow: 1000));

        // Assert
        await Assert.That(client.Requests).IsEmpty();
        await Assert.That(sut.Entries[^1].Status).IsEqualTo(EntryStatus.Failed);
        await Assert.That(sut.Entries[^1].Error).Contains("tool definitions");
        await Assert.That(sut.Entries[^1].Error).Contains("Always load");
    }

    [Test]
    public async Task SendAsync_ExtraToolsAreAskedOncePerReply_NotOncePerRound()
    {
        // Arrange
        var asked = 0;
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "read")])
            .Enqueue([ScriptedChatClient.Call("c2", "read")])
            .Enqueue([ScriptedChatClient.Text("done")]);
        using var sut = Create(client, new FakeTool("read", isReadOnly: true));
        sut.ExtraTools = _ =>
        {
            asked++;
            return Task.FromResult<IReadOnlyList<ITool>>([]);
        };

        // Act
        await sut.SendAsync("go", TestTargets.Create());
        await sut.SendAsync("again", TestTargets.Create());

        // Assert
        await Assert.That(asked).IsEqualTo(2);
    }

    [Test]
    public async Task SendAsync_ExtraToolsWithoutBaseTools_AreNotOffered()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("hi")]);
        using var sut = Create(client);
        sut.Tools = null;
        sut.ExtraTools = _ => Task.FromResult<IReadOnlyList<ITool>>([new FakeTool("extra", isReadOnly: true)]);

        // Act
        await sut.SendAsync("go", TestTargets.Create());

        // Assert
        await Assert.That(client.Options[0]!.Tools ?? []).IsEmpty();
    }

    private static async Task WaitForStatus(Chat chat, ToolCallStatus status, CancellationToken cancellationToken)
    {
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Check(object? sender, EventArgs e)
        {
            if (chat.Entries.Any(entry => entry.ToolCalls.Any(c => c.Status == status)))
            {
                reached.TrySetResult();
            }
        }

        chat.Changed += Check;
        try
        {
            Check(chat, EventArgs.Empty);
            await reached.Task.WaitAsync(TestTimeouts.Default, cancellationToken);
        }
        finally
        {
            chat.Changed -= Check;
        }
    }

    private Chat Create(ScriptedChatClient client, params ITool[] tools)
    {
        return new Chat((_, _) => Task.FromResult<IChatClient>(client), _time, _log)
        {
            Tools = new ToolSet(tools, new ToolContext(Path.GetTempPath()), TimeProvider.System),
        };
    }
}

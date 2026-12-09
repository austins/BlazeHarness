using BlazeHarness.Core.Agent;
using BlazeHarness.Core.Agent.Questions;
using BlazeHarness.Core.Chats.Events;
using BlazeHarness.Core.Tools;
using BlazeHarness.Tests.Shared;
using BlazeHarness.Tests.Shared.Agent;
using BlazeHarness.Tests.Shared.Chats;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Time.Testing;

namespace BlazeHarness.Core.Tests.Unit.Agent;

internal sealed class ChatFromChatTests
{
    private const string Choice = """{"question":"Which one?","options":[{"label":"A"},{"label":"B"}]}""";

    private static readonly ChatSource Sender = new("abc123", "Story 1", 1);

    private readonly RecordingChatLog _log = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

    [Test]
    public async Task QueueFromChat_NoReplyRunning_ReturnsFalse()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("ok")]);
        using var sut = Create(client);
        await sut.SendAsync("hi", TestTargets.Create());

        // Act
        var accepted = sut.QueueFromChat("late", Sender);

        // Assert
        await Assert.That(accepted).IsFalse();
        await Assert.That(sut.Entries).Count().IsEqualTo(2);
    }

    [Test]
    public async Task StartFromChat_ReplyRunning_DoesNotStart()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "read")]).Enqueue([ScriptedChatClient.Text("fin")]);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var sut = Create(client, HoldingTools(started, release));
        var turn = sut.SendAsync("hi", TestTargets.Create());
        await started.Task.Bounded();

        // Act
        var (begun, _) = sut.StartFromChat("from", Sender, TestTargets.Create());
        release.SetResult();
        await turn.Bounded();

        // Assert
        await Assert.That(begun).IsFalse();
        await Assert.That(sut.Entries.Count(e => e.Role == ChatRole.User)).IsEqualTo(1);
    }

    [Test]
    public async Task QueueFromChat_WhileAToolRuns_AddsItAfterTheReplyAsItsOwnMessageWithItsSource()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "read")])
            .Enqueue([ScriptedChatClient.Text("fin")])
            .Enqueue([ScriptedChatClient.Text("after")]);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var sut = Create(client, HoldingTools(started, release));
        var turn = sut.SendAsync("hi", TestTargets.Create());
        await started.Task.Bounded();

        // Act
        var accepted = sut.QueueFromChat("passed along", Sender);
        var queuedForTheUser = sut.GetQueued().ToList();
        release.SetResult();
        await turn.Bounded();

        // Assert
        await Assert.That(accepted).IsTrue();
        await Assert.That(queuedForTheUser).IsEmpty();
        var users = sut.Entries.Where(e => e.Role == ChatRole.User).ToList();
        await Assert.That(users.Select(e => (e.Text, e.Origin, e.Source))).IsEquivalentTo(new (string, UserMessageOrigin?, ChatSource?)[] { ("hi", null, null), ("passed along", UserMessageOrigin.FromChat, Sender) }, CollectionOrdering.Matching);
        await Assert.That(sut.Entries[^1].Text).IsEqualTo("after");
        await Assert.That(client.Requests[^1].Select(m => m.Text)).Contains("passed along");
        await Assert.That(_log.Events.OfType<UserMessageEvent>().Select(e => (e.Origin, e.Source))).IsEquivalentTo(new (UserMessageOrigin?, ChatSource?)[] { (null, null), (UserMessageOrigin.FromChat, Sender) }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task QueueFromChat_WithAUserMessageQueued_KeepsThemAsSeparateMessages()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "read")])
            .Enqueue([ScriptedChatClient.Text("fin")])
            .Enqueue([ScriptedChatClient.Text("two")])
            .Enqueue([ScriptedChatClient.Text("three")]);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var sut = Create(client, HoldingTools(started, release));
        var turn = sut.SendAsync("hi", TestTargets.Create());
        await started.Task.Bounded();

        // Act
        sut.Queue("my own note", QueueMode.AfterReply);
        sut.QueueFromChat("passed along", Sender);
        release.SetResult();
        await turn.Bounded();

        // Assert
        var users = sut.Entries.Where(e => e.Role == ChatRole.User).ToList();
        await Assert.That(users.Select(e => (e.Text, e.Source))).IsEquivalentTo(new (string, ChatSource?)[] { ("hi", null), ("my own note", null), ("passed along", Sender) }, CollectionOrdering.Matching);
        await Assert.That(users[1].Origin).IsNotEqualTo(UserMessageOrigin.FromChat);
        await Assert.That(users[2].Origin).IsEqualTo(UserMessageOrigin.FromChat);
    }

    [Test]
    public async Task QueueFromChat_ReplyStopped_AddsTheMessageWithoutAReplyAndNeverHandsItBack()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "read")]).Enqueue([ScriptedChatClient.Text("ok")]);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var sut = Create(client, HoldingTools(started, release));
        var turn = sut.SendAsync("hi", TestTargets.Create());
        await started.Task.Bounded();
        sut.QueueFromChat("passed along", Sender);

        // Act
        sut.Stop();
        await turn.Bounded();
        var handedBack = sut.TakeQueued();

        // Assert
        await Assert.That(handedBack).IsEmpty();
        await Assert.That(sut.IsRunning).IsFalse();
        await Assert.That(client.Requests).HasSingleItem();
        await Assert.That(sut.Entries[^1].Role == ChatRole.User && sut.Entries[^1].Origin == UserMessageOrigin.FromChat && sut.Entries[^1].Source == Sender && sut.Entries[^1].Text == "passed along").IsTrue();
        await Assert.That(sut.CanRetry).IsTrue();
        await Assert.That(_log.Events.OfType<UserMessageEvent>().Last().Source).IsEqualTo(Sender);
    }

    [Test]
    public async Task QueueFromChat_ReplyStopped_RetryAnswersTheMessage()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "read")]).Enqueue([ScriptedChatClient.Text("ok")]);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var sut = Create(client, HoldingTools(started, release));
        var turn = sut.SendAsync("hi", TestTargets.Create());
        await started.Task.Bounded();
        sut.QueueFromChat("passed along", Sender);
        sut.Stop();
        await turn.Bounded();

        // Act
        await sut.RetryAsync(TestTargets.Create());

        // Assert
        await Assert.That(client.Requests[^1].Select(m => m.Text)).Contains("passed along");
        await Assert.That(sut.Entries[^1].Text).IsEqualTo("ok");
    }

    [Test]
    public async Task QueueFromChat_WhileAQuestionWaits_DoesNotAnswerIt(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", UserQuestion.ToolName, Choice)])
            .Enqueue([ScriptedChatClient.Text("thanks")])
            .Enqueue([ScriptedChatClient.Text("got it")]);
        using var sut = Create(client, new ToolSet([new AskUserTool()], new ToolContext(Path.GetTempPath()), TimeProvider.System));
        var turn = sut.SendAsync("go", TestTargets.Create());
        await WaitUntilWaiting(sut, cancellationToken);

        // Act
        var accepted = sut.QueueFromChat("passed along", Sender);
        var stillWaiting = sut.IsWaitingForUser;
        sut.Answer("c1", UserAnswer.Chose(["A"]));
        await turn.Bounded();

        // Assert
        await Assert.That(accepted).IsTrue();
        await Assert.That(stillWaiting).IsTrue();
        await Assert.That(sut.Entries[1].ToolCalls.Single().Output).IsEqualTo("The user chose: \"A\".");
        await Assert.That(sut.Entries.Where(e => e.Role == ChatRole.User).Select(e => e.Source)).IsEquivalentTo(new ChatSource?[] { null, Sender }, CollectionOrdering.Matching);
        await Assert.That(sut.Entries[^1].Text).IsEqualTo("got it");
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

    private static async Task WaitUntilWaiting(Chat chat, CancellationToken cancellationToken)
    {
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Check(object? sender, EventArgs e)
        {
            if (chat.NeedsUser)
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

    private Chat Create(ScriptedChatClient client, ToolSet? tools = null)
    {
        return new Chat((_, _) => Task.FromResult<IChatClient>(client), _time, _log) { Tools = tools };
    }
}

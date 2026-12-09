using BlazeHarness.Core.Agent;
using BlazeHarness.Core.Agent.Questions;
using BlazeHarness.Core.Chats.Events;
using BlazeHarness.Core.Permissions;
using BlazeHarness.Core.Tools;
using BlazeHarness.Tests.Shared;
using BlazeHarness.Tests.Shared.Agent;
using BlazeHarness.Tests.Shared.Chats;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Time.Testing;

namespace BlazeHarness.Core.Tests.Unit.Agent;

internal sealed class ChatQuestionTests
{
    private const string Choice = """{"question":"Which one?","options":[{"label":"A"},{"label":"B"}]}""";
    private const string Multi = """{"question":"Which ones?","options":[{"label":"A"},{"label":"B"}],"multi_select":true}""";

    private readonly RecordingChatLog _log = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

    [Test]
    public async Task Answer_OfAWaitingQuestion_SavesASucceededResultAndContinues(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = Asking("c1", Choice);
        using var sut = Create(client);
        var turn = sut.SendAsync("go", TestTargets.Create());
        await WaitUntilWaiting(sut, cancellationToken);
        await Assert.That(sut.IsWaitingForUser).IsTrue();
        await Assert.That(sut.NeedsUser).IsTrue();

        // Act
        var taken = sut.Answer("c1", UserAnswer.Chose(["B"]));
        await turn.Bounded();

        // Assert
        await Assert.That(taken).IsTrue();
        await Assert.That(sut.IsWaitingForUser).IsFalse();
        await Assert.That(sut.NeedsUser).IsFalse();
        var call = sut.Entries[1].ToolCalls.Single();
        await Assert.That((call.Status, call.Output)).IsEqualTo((ToolCallStatus.Succeeded, "The user chose: \"B\"."));
        await Assert.That(sut.Entries[^1].Text).IsEqualTo("thanks");
        await Assert.That(_log.Events.OfType<ToolResultEvent>().Single().Status).IsEqualTo(ToolCallStatus.Succeeded);
    }

    [Test]
    public async Task Answer_SecondAnswerToTheSameQuestion_ReturnsFalseAndKeepsTheFirst(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = Asking("c1", Choice);
        using var sut = Create(client);
        var turn = sut.SendAsync("go", TestTargets.Create());
        await WaitUntilWaiting(sut, cancellationToken);

        // Act
        var first = sut.Answer("c1", UserAnswer.Chose(["A"]));
        var second = sut.Answer("c1", UserAnswer.Chose(["B"]));
        await turn.Bounded();

        // Assert
        await Assert.That((first, second)).IsEqualTo((true, false));
        await Assert.That(sut.Entries[1].ToolCalls.Single().Output).Contains("\"A\"");
    }

    [Test]
    public async Task Answer_NotOfferedOrTooManyOptions_IsRefusedAndTheQuestionKeepsWaiting(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = Asking("c1", Choice);
        using var sut = Create(client);
        var turn = sut.SendAsync("go", TestTargets.Create());
        await WaitUntilWaiting(sut, cancellationToken);

        // Act
        var unknown = sut.Answer("c1", UserAnswer.Chose(["Z"]));
        var both = sut.Answer("c1", UserAnswer.Chose(["A", "B"]));
        var empty = sut.Answer("c1", UserAnswer.Answered("  "));
        var stillWaiting = sut.IsWaitingForUser;
        sut.Answer("c1", UserAnswer.Skip());
        await turn.Bounded();

        // Assert
        await Assert.That((unknown, both, empty, stillWaiting)).IsEqualTo((false, false, false, true));
    }

    [Test]
    public async Task Answer_SeveralOptionsOfAMultiSelectQuestion_AreAllTaken(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = Asking("c1", Multi);
        using var sut = Create(client);
        var turn = sut.SendAsync("go", TestTargets.Create());
        await WaitUntilWaiting(sut, cancellationToken);

        // Act
        var taken = sut.Answer("c1", UserAnswer.Chose(["A", "B"], "both"));
        await turn.Bounded();

        // Assert
        await Assert.That(taken).IsTrue();
        await Assert.That(sut.Entries[1].ToolCalls.Single().Output).IsEqualTo("The user chose: \"A\", \"B\". They added: both");
    }

    [Test]
    public async Task Answer_VeryLongText_IsCutAtTheLimit(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = Asking("c1", """{"question":"Why?"}""");
        using var sut = Create(client);
        var turn = sut.SendAsync("go", TestTargets.Create());
        await WaitUntilWaiting(sut, cancellationToken);

        // Act
        sut.Answer("c1", UserAnswer.Answered(new string('x', UserAnswer.MaxTextLength + 500)));
        await turn.Bounded();

        // Assert
        await Assert.That(sut.Entries[1].ToolCalls.Single().Output).Length().IsEqualTo(AnswerText.AnsweredPrefix.Length + UserAnswer.MaxTextLength);
    }

    [Test]
    public async Task Answer_NothingWaiting_ReturnsFalse()
    {
        // Arrange
        using var client = new ScriptedChatClient();
        using var sut = Create(client);

        // Act
        var taken = sut.Answer("c1", UserAnswer.Skip());

        // Assert
        await Assert.That(taken).IsFalse();
    }

    [Test]
    public async Task IsWaitingForUser_AfterALongTime_IsStillTrue(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = Asking("c1", Choice);
        using var sut = Create(client);
        var turn = sut.SendAsync("go", TestTargets.Create());
        await WaitUntilWaiting(sut, cancellationToken);

        // Act
        _time.Advance(Chat.ApprovalTimeout * 2);

        // Assert
        await Assert.That(sut.IsWaitingForUser).IsTrue();
        await Assert.That(sut.Entries[1].ToolCalls.Single().Status).IsEqualTo(ToolCallStatus.AwaitingAnswer);
        sut.Stop();
        await turn.Bounded();
    }

    [Test]
    public async Task Queue_WhileAQuestionWaits_BecomesTheAnswerAndIsNotQueued(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = Asking("c1", Choice);
        using var sut = Create(client);
        var turn = sut.SendAsync("go", TestTargets.Create());
        await WaitUntilWaiting(sut, cancellationToken);

        // Act
        var accepted = sut.Queue("  neither, use C  ");
        await turn.Bounded();

        // Assert
        await Assert.That(accepted).IsTrue();
        await Assert.That(sut.GetQueued()).IsEmpty();
        await Assert.That(sut.Entries[1].ToolCalls.Single().Output).IsEqualTo("The user answered: neither, use C");
        await Assert.That(sut.Entries.Select(e => e.Role)).IsEquivalentTo(new[] { ChatRole.User, ChatRole.Assistant, ChatRole.Assistant }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task SetPermissionsAsync_NeverAskWhileAQuestionWaits_LeavesItToTheModel(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = Asking("c1", Choice);
        using var sut = Create(client);
        var turn = sut.SendAsync("go", TestTargets.Create());
        await WaitUntilWaiting(sut, cancellationToken);

        // Act
        await sut.SetPermissionsAsync(new PermissionSettings(AccessLevel.WriteInFolder, ApprovalMode.NeverAsk));
        await turn.Bounded();

        // Assert
        await Assert.That(sut.IsWaitingForUser).IsFalse();
        var call = sut.Entries[1].ToolCalls.Single();
        await Assert.That((call.Status, call.Output)).IsEqualTo((ToolCallStatus.Succeeded, AnswerText.YouDecide));
    }

    [Test]
    public async Task Stop_WhileAQuestionWaits_CancelsTheCallWithTheStoppedNotice(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = Asking("c1", Choice);
        using var sut = Create(client);
        var turn = sut.SendAsync("go", TestTargets.Create());
        await WaitUntilWaiting(sut, cancellationToken);

        // Act
        sut.Stop();
        await turn.Bounded();

        // Assert
        var call = sut.Entries[1].ToolCalls.Single();
        await Assert.That((call.Status, call.Output)).IsEqualTo((ToolCallStatus.Cancelled, AnswerText.Stopped));
        await Assert.That(sut.IsWaitingForUser).IsFalse();
        await Assert.That(sut.Answer("c1", UserAnswer.Skip())).IsFalse();
    }

    [Test]
    public async Task Restore_WhileAQuestionWaited_MarksItInterruptedWithTheQuestionNotice(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = Asking("c1", Choice);
        using var live = Create(client);
        var turn = live.SendAsync("go", TestTargets.Create());
        await WaitUntilWaiting(live, cancellationToken);
        using var sut = new Chat((_, _) => throw new InvalidOperationException(), TimeProvider.System);

        // Act
        sut.Restore(_log.Events);

        // Assert
        var call = sut.Entries[1].ToolCalls.Single();
        await Assert.That((call.Status, call.Output)).IsEqualTo((ToolCallStatus.Interrupted, AnswerText.Interrupted));
        await Assert.That(call.Question!.Question).IsEqualTo("Which one?");
        await Assert.That(sut.NeedsUser).IsFalse();
        live.Stop();
        await turn.Bounded();
    }

    [Test]
    public async Task Restore_AfterTheAnswer_EqualsTheLiveChat(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = Asking("c1", Choice);
        using var live = Create(client);
        var turn = live.SendAsync("go", TestTargets.Create());
        await WaitUntilWaiting(live, cancellationToken);
        live.Answer("c1", UserAnswer.Chose(["A"]));
        await turn.Bounded();
        using var sut = new Chat((_, _) => throw new InvalidOperationException(), TimeProvider.System);

        // Act
        sut.Restore(_log.Events);

        // Assert
        await Assert.That(sut.Entries[1].ToolCalls.Select(c => (c.Status, c.Output))).IsEquivalentTo(live.Entries[1].ToolCalls.Select(c => (c.Status, c.Output)), CollectionOrdering.Matching);
        await Assert.That(sut.GetHistory().Select(m => m.Text)).IsEquivalentTo(live.GetHistory().Select(m => m.Text), CollectionOrdering.Matching);
    }

    private static ScriptedChatClient Asking(string callId, string arguments)
    {
        return new ScriptedChatClient([ScriptedChatClient.Call(callId, UserQuestion.ToolName, arguments)])
            .Enqueue([ScriptedChatClient.Text("thanks")]);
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

    private Chat Create(ScriptedChatClient client)
    {
        return new Chat((_, _) => Task.FromResult<IChatClient>(client), _time, _log)
        {
            Tools = new ToolSet([new AskUserTool()], new ToolContext(Path.GetTempPath()), TimeProvider.System),
        };
    }
}

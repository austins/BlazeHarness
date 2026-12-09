using BlazeHarness.Core.Agent;
using BlazeHarness.Core.Agent.Events;
using BlazeHarness.Core.Agent.Questions;
using BlazeHarness.Core.Permissions;
using BlazeHarness.Core.Tools;
using BlazeHarness.Tests.Shared.Agent;
using Microsoft.Extensions.AI;

namespace BlazeHarness.Core.Tests.Unit.Agent;

internal sealed class ChatRunnerQuestionTests
{
    private const string Choice = """{"question":"Which one?","options":[{"label":"A"},{"label":"B"}]}""";
    private const string Open = """{"question":"Why?"}""";

    [Test]
    public async Task RunAsync_QuestionAnswered_SavesTheAnswerAndContinues(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", UserQuestion.ToolName, Choice)])
            .Enqueue([ScriptedChatClient.Text("Going with A")]);
        var asker = FakeUserAsker.Always(UserAnswer.Chose(["A"]));
        var history = NewHistory();

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, history, cancellationToken, tools: Tools(), asker: asker);

        // Assert
        var expected = "The user chose: \"A\".";
        await Assert.That(events.Select(e => e.GetType()).Take(6)).IsEquivalentTo(new[] { typeof(ToolCallRequested), typeof(ToolAwaitingAnswer), typeof(ToolCallFinished), typeof(NewResponse), typeof(TextDelta), typeof(Done) }, CollectionOrdering.Matching);
        await Assert.That(events.OfType<ToolAwaitingAnswer>().Single().Question.Options.Select(o => o.Label)).IsEquivalentTo(["A", "B"], CollectionOrdering.Matching);
        await Assert.That(events.OfType<ToolCallFinished>().Single()).IsEqualTo(new ToolCallFinished("c1", UserQuestion.ToolName, expected, ToolCallStatus.Succeeded));
        var asked = await Assert.That(asker.Asked).HasSingleItem();
        await Assert.That(asked.CallId).IsEqualTo("c1");
        await Assert.That(history[2].Contents.OfType<FunctionResultContent>().Single().Result).IsEqualTo(expected);
    }

    [Test]
    public async Task RunAsync_NoOneToAsk_FailsTheCallWithoutWaiting(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", UserQuestion.ToolName, Open)])
            .Enqueue([ScriptedChatClient.Text("ok")]);

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, NewHistory(), cancellationToken, tools: Tools());

        // Assert
        await Assert.That(events.OfType<ToolAwaitingAnswer>()).IsEmpty();
        var finished = await Assert.That(events.OfType<ToolCallFinished>()).HasSingleItem();
        await Assert.That(finished).IsEqualTo(new ToolCallFinished("c1", UserQuestion.ToolName, AskUserTool.NoAsker, ToolCallStatus.Failed));
    }

    [Test]
    public async Task RunAsync_InvalidQuestion_FailsTheCallWithWhatToFix(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", UserQuestion.ToolName, """{"question":"Which?","options":["A"]}""")])
            .Enqueue([ScriptedChatClient.Text("ok")]);
        var asker = FakeUserAsker.Always(UserAnswer.Skip());

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, NewHistory(), cancellationToken, tools: Tools(), asker: asker);

        // Assert
        await Assert.That(asker.Asked).IsEmpty();
        await Assert.That(events.OfType<ToolCallFinished>().Single().Status).IsEqualTo(ToolCallStatus.Failed);
        await Assert.That(events.OfType<ToolCallFinished>().Single().Output).Contains("option");
    }

    [Test]
    public async Task RunAsync_StoppedWhileWaiting_SavesTheStoppedNoticeAndCancels()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", UserQuestion.ToolName, Open)]);
        var asker = new FakeUserAsker(async (_, _, ct) =>
        {
            await cts.CancelAsync();
            await Task.Delay(Timeout.Infinite, ct);
            return UserAnswer.Skip();
        });
        var history = NewHistory();

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, history, cts.Token, tools: Tools(), asker: asker);

        // Assert
        var finished = await Assert.That(events.OfType<ToolCallFinished>()).HasSingleItem();
        await Assert.That(finished).IsEqualTo(new ToolCallFinished("c1", UserQuestion.ToolName, AnswerText.Stopped, ToolCallStatus.Cancelled));
        await Assert.That(events[^1]).IsEqualTo(new Done(StopReason.Cancelled));
        await Assert.That(history[^1].Contents.OfType<FunctionResultContent>().Single().Result).IsEqualTo(AnswerText.Stopped);
    }

    [Test]
    public async Task RunAsync_TwoQuestionsInOneResponse_AsksTheFirstAndFailsTheSecond(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", UserQuestion.ToolName, Open), ScriptedChatClient.Call("c2", UserQuestion.ToolName, Open)])
            .Enqueue([ScriptedChatClient.Text("ok")]);
        var asker = FakeUserAsker.Always(UserAnswer.Answered("because"));

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, NewHistory(), cancellationToken, tools: Tools(), asker: asker);

        // Assert
        var asked = await Assert.That(asker.Asked).HasSingleItem();
        await Assert.That(asked.CallId).IsEqualTo("c1");
        await Assert.That(events.OfType<ToolCallFinished>().Select(e => (e.CallId, e.Output, e.Status))).IsEquivalentTo(
            [
                ("c1", "The user answered: because", ToolCallStatus.Succeeded),
                ("c2", AskUserTool.OneAtATime, ToolCallStatus.Failed),
            ],
            CollectionOrdering.Matching);
    }

    [Test]
    public async Task RunAsync_FourthQuestionInARun_IsRefusedAndTheOtherThreeAreAsked(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", UserQuestion.ToolName, Open)])
            .Enqueue([ScriptedChatClient.Call("c2", UserQuestion.ToolName, Open)])
            .Enqueue([ScriptedChatClient.Call("c3", UserQuestion.ToolName, Open)])
            .Enqueue([ScriptedChatClient.Call("c4", UserQuestion.ToolName, Open)])
            .Enqueue([ScriptedChatClient.Text("fin")]);
        var asker = FakeUserAsker.Always(UserAnswer.Answered("x"));

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, NewHistory(), cancellationToken, tools: Tools(), asker: asker);

        // Assert
        await Assert.That(asker.Asked.Select(a => a.CallId)).IsEquivalentTo(["c1", "c2", "c3"], CollectionOrdering.Matching);
        await Assert.That(events.OfType<ToolCallFinished>().Last()).IsEqualTo(new ToolCallFinished("c4", UserQuestion.ToolName, AskUserTool.TooMany, ToolCallStatus.Failed));
    }

    [Test]
    [Arguments(AccessLevel.ReadOnly)]
    [Arguments(AccessLevel.WriteInFolder)]
    [Arguments(AccessLevel.Unrestricted)]
    public async Task RunAsync_QuestionAtEveryAccessLevel_IsAskedWithoutApproval(AccessLevel access, CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", UserQuestion.ToolName, Open)])
            .Enqueue([ScriptedChatClient.Text("ok")]);
        var asker = FakeUserAsker.Always(UserAnswer.Skip());
        var permissions = new PermissionEngine { Settings = new PermissionSettings(access, ApprovalMode.AskFirst) };

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, NewHistory(), cancellationToken, tools: Tools(), permissions: permissions, asker: asker);

        // Assert
        await Assert.That(events.OfType<ToolAwaitingApproval>()).IsEmpty();
        await Assert.That(events.OfType<ToolCallFinished>().Single().Output).IsEqualTo(AnswerText.Skipped);
    }

    [Test]
    public async Task RunAsync_ChatThatNeverAsks_FailsTheCallWithoutAsking(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", UserQuestion.ToolName, Open)])
            .Enqueue([ScriptedChatClient.Text("ok")]);
        var asker = FakeUserAsker.Always(UserAnswer.Skip());
        var permissions = new PermissionEngine { Settings = new PermissionSettings(AccessLevel.WriteInFolder, ApprovalMode.NeverAsk) };

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, NewHistory(), cancellationToken, tools: Tools(), permissions: permissions, asker: asker);

        // Assert
        await Assert.That(asker.Asked).IsEmpty();
        await Assert.That(events.OfType<ToolAwaitingAnswer>()).IsEmpty();
        var finished = await Assert.That(events.OfType<ToolCallFinished>()).HasSingleItem();
        await Assert.That(finished).IsEqualTo(new ToolCallFinished("c1", UserQuestion.ToolName, AskUserTool.NeverAsks, ToolCallStatus.Failed));
    }

    [Test]
    public async Task RunAsync_QuestionBesideReads_IsNotBatchedWithThem(CancellationToken cancellationToken)
    {
        // Arrange
        var read = new FakeTool("read", isReadOnly: true);
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "read"), ScriptedChatClient.Call("c2", UserQuestion.ToolName, Open), ScriptedChatClient.Call("c3", "read")])
            .Enqueue([ScriptedChatClient.Text("ok")]);
        var asker = FakeUserAsker.Always(UserAnswer.LeaveToModel());

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, NewHistory(), cancellationToken, tools: Tools(read), asker: asker);

        // Assert
        await Assert.That(events.OfType<ToolCallFinished>().Select(e => e.CallId)).IsEquivalentTo(["c1", "c2", "c3"], CollectionOrdering.Matching);
        await Assert.That(events.Select(e => e is ToolAwaitingAnswer ? "asked" : (e as ToolCallFinished)?.CallId).OfType<string>()).IsEquivalentTo(["c1", "asked", "c2", "c3"], CollectionOrdering.Matching);
        await Assert.That(read.MaxConcurrent).IsEqualTo(1);
    }

    private static List<ChatMessage> NewHistory()
    {
        return [new(ChatRole.User, "hi")];
    }

    private static ToolSet Tools(params ITool[] others)
    {
        return new([new AskUserTool(), .. others], new ToolContext(Path.GetTempPath()), TimeProvider.System);
    }
}

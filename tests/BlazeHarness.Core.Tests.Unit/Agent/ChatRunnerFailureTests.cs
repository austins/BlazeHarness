using BlazeHarness.Core.Agent;
using BlazeHarness.Core.Tools;
using BlazeHarness.Tests.Shared.Agent;
using Microsoft.Extensions.AI;

namespace BlazeHarness.Core.Tests.Unit.Agent;

internal sealed class ChatRunnerFailureTests
{
    [Test]
    public async Task RunAsync_EveryRoundFails_AddsTheNoticeAfterTheLimit(CancellationToken cancellationToken)
    {
        // Arrange
        var fail = new FakeTool("fail", isReadOnly: true, (_, _) => Task.FromResult(ToolResult.Error("no")));
        using var client = FailingRounds(ChatRunner.MaxFailedRounds).Enqueue([ScriptedChatClient.Text("done")]);
        var history = NewHistory();

        // Act
        await ChatRunnerCollector.CollectAsync(client, history, cancellationToken, tools: Tools(fail));

        // Assert
        await Assert.That(history.Count(m => HasNotice(m, ChatRunner.FailureNotice))).IsEqualTo(1);
        await Assert.That(history[^2].Role).IsEqualTo(ChatRole.Tool);
        await Assert.That(HasNotice(history[^2], ChatRunner.FailureNotice)).IsTrue();
        await Assert.That(HasNotice(client.Requests[^1][^1], ChatRunner.FailureNotice)).IsTrue();
        await Assert.That(history.Where(m => m.Role == ChatRole.User)).HasSingleItem();
    }

    [Test]
    public async Task RunAsync_OneFewerFailedRounds_AddsNoNotice(CancellationToken cancellationToken)
    {
        // Arrange
        var fail = new FakeTool("fail", isReadOnly: true, (_, _) => Task.FromResult(ToolResult.Error("no")));
        using var client = FailingRounds(ChatRunner.MaxFailedRounds - 1).Enqueue([ScriptedChatClient.Text("done")]);
        var history = NewHistory();

        // Act
        await ChatRunnerCollector.CollectAsync(client, history, cancellationToken, tools: Tools(fail));

        // Assert
        await Assert.That(history.Where(m => HasNotice(m, ChatRunner.FailureNotice))).IsEmpty();
    }

    [Test]
    public async Task RunAsync_ASuccessBetweenFailures_ResetsTheCount(CancellationToken cancellationToken)
    {
        // Arrange
        var results = new Queue<ToolResult>(
            Enumerable.Repeat(ToolResult.Error("no"), ChatRunner.MaxFailedRounds - 1)
                .Append(ToolResult.Ok("fine"))
                .Concat(Enumerable.Repeat(ToolResult.Error("no"), ChatRunner.MaxFailedRounds - 1)));
        var tool = new FakeTool("flaky", isReadOnly: true, (_, _) => Task.FromResult(results.Dequeue()));
        using var client = FailingRounds((ChatRunner.MaxFailedRounds * 2) - 1, "flaky", distinct: true).Enqueue([ScriptedChatClient.Text("done")]);
        var history = NewHistory();

        // Act
        await ChatRunnerCollector.CollectAsync(client, history, cancellationToken, tools: Tools(tool));

        // Assert
        await Assert.That(history.Where(m => HasNotice(m, ChatRunner.FailureNotice))).IsEmpty();
    }

    [Test]
    public async Task RunAsync_MessageQueuedAtTheLimit_TakesThePlaceOfTheNotice(CancellationToken cancellationToken)
    {
        // Arrange
        var fail = new FakeTool("fail", isReadOnly: true, (_, _) => Task.FromResult(ToolResult.Error("no")));
        using var client = FailingRounds(ChatRunner.MaxFailedRounds).Enqueue([ScriptedChatClient.Text("done")]);
        var history = NewHistory();
        var inbox = new FakeRunInbox([.. new string?[ChatRunner.MaxFailedRounds - 1], "try this"]);

        // Act
        await ChatRunnerCollector.CollectAsync(client, history, cancellationToken, tools: Tools(fail), inbox: inbox);

        // Assert
        await Assert.That(history.Where(m => HasNotice(m, ChatRunner.FailureNotice))).IsEmpty();
        await Assert.That(history[^2].Text).IsEqualTo("try this");
    }

    [Test]
    public async Task RunAsync_SameCallFailsRepeatedly_RefusesItWithoutRunning(CancellationToken cancellationToken)
    {
        // Arrange
        var fail = new FakeTool("fail", isReadOnly: true, (_, _) => Task.FromResult(ToolResult.Error("no")));
        using var client = FailingRounds(RepeatedFailures.MaxFailures + 1).Enqueue([ScriptedChatClient.Text("done")]);
        var history = NewHistory();

        // Act
        await ChatRunnerCollector.CollectAsync(client, history, cancellationToken, tools: Tools(fail));

        // Assert
        await Assert.That(fail.Started).IsEqualTo(RepeatedFailures.MaxFailures);
        await Assert.That(history[^2].Contents.OfType<FunctionResultContent>().Single().Result as string).Contains(RepeatedFailures.RefusedError);
    }

    [Test]
    public async Task RunAsync_MessageQueuedAfterFailures_RunsTheCallAgain(CancellationToken cancellationToken)
    {
        // Arrange
        var fail = new FakeTool("fail", isReadOnly: true, (_, _) => Task.FromResult(ToolResult.Error("no")));
        using var client = FailingRounds(RepeatedFailures.MaxFailures + 1).Enqueue([ScriptedChatClient.Text("done")]);
        var history = NewHistory();
        var inbox = new FakeRunInbox([.. new string?[RepeatedFailures.MaxFailures - 1], "try again"]);

        // Act
        await ChatRunnerCollector.CollectAsync(client, history, cancellationToken, tools: Tools(fail), inbox: inbox);

        // Assert
        await Assert.That(fail.Started).IsEqualTo(RepeatedFailures.MaxFailures + 1);
    }

    [Test]
    public async Task RunAsync_MessageQueuedAtTheEndOfTheReplyAfterFailures_RunsTheCallAgain(CancellationToken cancellationToken)
    {
        // Arrange
        var fail = new FakeTool("fail", isReadOnly: true, (_, _) => Task.FromResult(ToolResult.Error("no")));
        using var client = FailingRounds(RepeatedFailures.MaxFailures)
            .Enqueue([ScriptedChatClient.Text("I give up")])
            .Enqueue([ScriptedChatClient.Call("again", "fail", "{}")])
            .Enqueue([ScriptedChatClient.Text("done")]);
        var inbox = new FakeRunInbox([.. new string?[RepeatedFailures.MaxFailures], "I fixed it, try again"]);

        // Act
        await ChatRunnerCollector.CollectAsync(client, NewHistory(), cancellationToken, tools: Tools(fail), inbox: inbox);

        // Assert
        await Assert.That(fail.Started).IsEqualTo(RepeatedFailures.MaxFailures + 1);
    }

    private static ScriptedChatClient FailingRounds(int count, string tool = "fail", bool distinct = false)
    {
        var client = new ScriptedChatClient([ScriptedChatClient.Call("c0", tool, distinct ? """{"n":0}""" : "{}")]);
        for (var i = 1; i < count; i++)
        {
            client.Enqueue([ScriptedChatClient.Call($"c{i}", tool, distinct ? $$"""{"n":{{i}}}""" : "{}")]);
        }

        return client;
    }

    private static bool HasNotice(ChatMessage message, string notice)
    {
        return message.Contents.OfType<FunctionResultContent>().Any(r => r.Result is string text && text.EndsWith(ChatRunner.NoticePrefix + notice, StringComparison.Ordinal));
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

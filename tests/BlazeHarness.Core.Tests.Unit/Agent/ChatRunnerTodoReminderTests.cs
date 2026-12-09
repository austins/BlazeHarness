using BlazeHarness.Core.Agent;
using BlazeHarness.Core.Tools;
using BlazeHarness.Tests.Shared.Agent;
using Microsoft.Extensions.AI;

namespace BlazeHarness.Core.Tests.Unit.Agent;

internal sealed class ChatRunnerTodoReminderTests
{
    private const string OpenList = """{"items":[{"text":"a","status":"in_progress"},{"text":"b","status":"pending"}]}""";
    private const string DoneList = """{"items":[{"text":"a","status":"completed"}]}""";

    [Test]
    public async Task RunAsync_OpenListUnchangedForTheLimit_AddsTheReminderOnce(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = Rounds(OpenList, ChatRunner.TodoReminderCalls).Enqueue([ScriptedChatClient.Text("done")]);
        var history = NewHistory();

        // Act
        await ChatRunnerCollector.CollectAsync(client, history, cancellationToken, tools: Tools());

        // Assert
        await Assert.That(history.Count(m => HasNotice(m, ChatRunner.TodoReminder))).IsEqualTo(1);
        await Assert.That(history[^2].Role).IsEqualTo(ChatRole.Tool);
        await Assert.That(HasNotice(history[^2], ChatRunner.TodoReminder)).IsTrue();
        await Assert.That(HasNotice(client.Requests[^1][^1], ChatRunner.TodoReminder)).IsTrue();
        await Assert.That(history.Where(m => m.Role == ChatRole.User)).HasSingleItem();
    }

    [Test]
    public async Task RunAsync_OneFewerCalls_AddsNoReminder(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = Rounds(OpenList, ChatRunner.TodoReminderCalls - 1).Enqueue([ScriptedChatClient.Text("done")]);
        var history = NewHistory();

        // Act
        await ChatRunnerCollector.CollectAsync(client, history, cancellationToken, tools: Tools());

        // Assert
        await Assert.That(history.Where(m => HasNotice(m, ChatRunner.TodoReminder))).IsEmpty();
    }

    [Test]
    public async Task RunAsync_EveryItemCompleted_AddsNoReminder(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = Rounds(DoneList, ChatRunner.TodoReminderCalls).Enqueue([ScriptedChatClient.Text("done")]);
        var history = NewHistory();

        // Act
        await ChatRunnerCollector.CollectAsync(client, history, cancellationToken, tools: Tools());

        // Assert
        await Assert.That(history.Where(m => HasNotice(m, ChatRunner.TodoReminder))).IsEmpty();
    }

    [Test]
    public async Task RunAsync_ListUpdatedInBetween_ResetsTheCount(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = Rounds(OpenList, ChatRunner.TodoReminderCalls - 1);
        client.Enqueue([ScriptedChatClient.Call("t2", TodoList.ToolName, OpenList)]);
        for (var i = 0; i < ChatRunner.TodoReminderCalls - 1; i++)
        {
            client.Enqueue([ScriptedChatClient.Call($"w{i}", "work")]);
        }

        client.Enqueue([ScriptedChatClient.Text("done")]);
        var history = NewHistory();

        // Act
        await ChatRunnerCollector.CollectAsync(client, history, cancellationToken, tools: Tools());

        // Assert
        await Assert.That(history.Where(m => HasNotice(m, ChatRunner.TodoReminder))).IsEmpty();
    }

    [Test]
    public async Task RunAsync_WithoutTheTodoTool_AddsNoReminder(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("w0", "work")]);
        for (var i = 1; i < ChatRunner.TodoReminderCalls; i++)
        {
            client.Enqueue([ScriptedChatClient.Call($"w{i}", "work")]);
        }

        client.Enqueue([ScriptedChatClient.Text("done")]);
        var history = NewHistory();

        // Act
        await ChatRunnerCollector.CollectAsync(client, history, cancellationToken, tools: Tools(withTodos: false));

        // Assert
        await Assert.That(history.Where(m => HasNotice(m, ChatRunner.TodoReminder))).IsEmpty();
    }

    /// <summary>
    /// Create one update_todos round followed by rounds with one other tool call each.
    /// </summary>
    /// <param name="list">The arguments that set the list.</param>
    /// <param name="workCalls">The number of subsequent work rounds.</param>
    private static ScriptedChatClient Rounds(string list, int workCalls)
    {
        var client = new ScriptedChatClient([ScriptedChatClient.Call("t1", TodoList.ToolName, list)]);
        for (var i = 0; i < workCalls; i++)
        {
            client.Enqueue([ScriptedChatClient.Call($"c{i}", "work")]);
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

    private static ToolSet Tools(bool withTodos = true)
    {
        var work = new FakeTool("work", isReadOnly: true, (_, _) => Task.FromResult(ToolResult.Ok("ok")));
        ITool[] tools = withTodos ? [work, new TodoTool()] : [work];
        return new ToolSet(tools, new ToolContext(Path.GetTempPath()), TimeProvider.System);
    }
}

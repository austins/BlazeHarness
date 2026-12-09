using BlazeHarness.Core.Agent;
using BlazeHarness.Core.Tools;
using BlazeHarness.Tests.Shared.Agent;
using BlazeHarness.Tests.Shared.Chats;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Time.Testing;

namespace BlazeHarness.Core.Tests.Unit.Agent;

internal sealed class ChatTodosTests
{
    private const string FirstList = """{"items":[{"text":"read","status":"completed"},{"text":"edit","status":"in_progress"}]}""";
    private const string SecondList = """{"items":[{"text":"read","status":"completed"},{"text":"edit","status":"completed"},{"text":"test","status":"pending"}]}""";

    private readonly RecordingChatLog _log = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

    [Test]
    public async Task Todos_NewChat_IsEmpty()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("hi")]);
        using var sut = Create(client);

        // Act
        var todos = sut.Todos;

        // Assert
        await Assert.That(todos.Items).IsEmpty();
    }

    [Test]
    public async Task Todos_AfterTwoUpdates_IsTheLastOne()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", TodoList.ToolName, FirstList)])
            .Enqueue([ScriptedChatClient.Call("c2", TodoList.ToolName, SecondList)])
            .Enqueue([ScriptedChatClient.Text("done")]);
        using var sut = Create(client);

        // Act
        await sut.SendAsync("go", TestTargets.Create());

        // Assert
        await Assert.That(sut.Todos.Items.Select(i => i.Text)).IsEquivalentTo(["read", "edit", "test"], CollectionOrdering.Matching);
        await Assert.That(sut.Todos.CompletedCount).IsEqualTo(2);
        await Assert.That(sut.Todos.Current!.Text).IsEqualTo("test");
    }

    [Test]
    public async Task Todos_AFailedUpdate_KeepsTheEarlierList()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", TodoList.ToolName, FirstList)])
            .Enqueue([ScriptedChatClient.Call("c2", TodoList.ToolName, """{"items":[{"text":"x","status":"bogus"}]}""")])
            .Enqueue([ScriptedChatClient.Text("done")]);
        using var sut = Create(client);

        // Act
        await sut.SendAsync("go", TestTargets.Create());

        // Assert
        await Assert.That(sut.Entries.SelectMany(e => e.ToolCalls).Last().Status).IsEqualTo(ToolCallStatus.Failed);
        await Assert.That(sut.Todos.Items.Select(i => i.Text)).IsEquivalentTo(["read", "edit"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Todos_AfterEditingTheMessageThatSetThem_IsEmptyAgain()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", TodoList.ToolName, FirstList)])
            .Enqueue([ScriptedChatClient.Text("done")])
            .Enqueue([ScriptedChatClient.Text("different answer")]);
        using var sut = Create(client);
        await sut.SendAsync("go", TestTargets.Create());
        await Assert.That(sut.Todos.Items).Count().IsEqualTo(2);

        // Act
        await sut.EditAsync(sut.Entries[0].Id, "go again", TestTargets.Create());

        // Assert
        await Assert.That(sut.Todos.Items).IsEmpty();
    }

    private Chat Create(ScriptedChatClient client)
    {
        return new Chat((_, _) => Task.FromResult<IChatClient>(client), _time, _log)
        {
            Tools = new ToolSet([new TodoTool()], new ToolContext(Path.GetTempPath()), TimeProvider.System),
        };
    }
}

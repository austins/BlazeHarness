using BlazeHarness.Core.Agent;
using BlazeHarness.Tests.Shared.Agent;
using ChatService = BlazeHarness.Core.Chats.ChatService;

#pragma warning disable IDISP001 // The service disposes the chats it opens.

namespace BlazeHarness.Core.Tests.Integration.Chats;

internal sealed class ChatServiceTodosTests : IDisposable
{
    private readonly ChatServiceRig _rig = new("bh-svc-todos-", "ok");

    private ChatService Sut => _rig.Service;

    public void Dispose()
    {
        _rig.Dispose();
    }

    [Test]
    public async Task SendAsync_TodosOn_OffersTheTodoTool(CancellationToken cancellationToken)
    {
        // Arrange
        _rig.Build(todosEnabled: () => true);
        var info = await Sut.CreateAsync(_rig.Work, cancellationToken);

        // Act
        await Sut.SendAsync(info.Id, "hi", TestTargets.Create("p", "m"), cancellationToken: cancellationToken);

        // Assert
        await Assert.That(_rig.Client.Options[0]!.Tools!.Select(t => t.Name)).Contains(TodoList.ToolName);
    }

    [Test]
    public async Task SendAsync_TodosTurnedOffBetweenTurns_DropsTheTodoTool(CancellationToken cancellationToken)
    {
        // Arrange
        var todosEnabled = true;
        _rig.Build(todosEnabled: () => todosEnabled);
        var info = await Sut.CreateAsync(_rig.Work, cancellationToken);
        await Sut.SendAsync(info.Id, "hi", TestTargets.Create("p", "m"), cancellationToken: cancellationToken);
        _rig.Client.Enqueue([ScriptedChatClient.Text("ok")]);
        todosEnabled = false;

        // Act
        await Sut.SendAsync(info.Id, "again", TestTargets.Create("p", "m"), cancellationToken: cancellationToken);

        // Assert
        var toolNames = _rig.Client.Options[^1]!.Tools!.Select(t => t.Name);
        await Assert.That(toolNames).DoesNotContain(TodoList.ToolName);
        await Assert.That(toolNames).Contains("read_file");
    }
}

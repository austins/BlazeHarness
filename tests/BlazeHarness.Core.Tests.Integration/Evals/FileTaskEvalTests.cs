using BlazeHarness.Core.Agent;
using BlazeHarness.Core.Permissions;
using BlazeHarness.Tests.Shared;
using BlazeHarness.Tests.Shared.Agent;

namespace BlazeHarness.Core.Tests.Integration.Evals;

/// <summary>Checks the end state of file tasks, which does not depend on the language of the reply.</summary>
internal sealed class FileTaskEvalTests : IDisposable
{
    private readonly TempFolder _folder = new("bh-eval-");
    private readonly PermissionEngine _permissions = new() { Settings = new PermissionSettings(AccessLevel.WriteInFolder, ApprovalMode.AutoApprove) };

    public void Dispose()
    {
        _folder.Dispose();
    }

    [Test]
    public async Task Run_ReadThenEdit_ChangesOnlyTheTargetedText(CancellationToken cancellationToken)
    {
        // Arrange
        var config = _folder.Combine("app.cfg");
        await File.WriteAllTextAsync(config, "name=old\nmode=fast\n", cancellationToken);
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "read_file", """{"path":"app.cfg"}""")])
            .Enqueue([ScriptedChatClient.Call("c2", "edit_file", """{"path":"app.cfg","old_string":"name=old","new_string":"name=new"}""")])
            .Enqueue([ScriptedChatClient.Text("ok")]);

        // Act
        var result = await AgentEvalRunner.RunAsync(_folder.Root, client, _permissions, approver: null, cancellationToken);

        // Assert
        await Assert.That(await File.ReadAllTextAsync(config, cancellationToken)).IsEqualTo("name=new\nmode=fast\n");
        await Assert.That(result.ToolNames).IsEquivalentTo(["read_file", "edit_file"], CollectionOrdering.Matching);
        await Assert.That(result.Statuses).All(s => s == ToolCallStatus.Succeeded);
        await Assert.That(result.Stop).IsEqualTo(StopReason.Completed);
    }

    [Test]
    public async Task Run_WriteNewFile_CreatesItWithTheContent(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "write_file", """{"path":"out/customers.csv","content":"name,email\nAda,ada@example.com\n"}""")])
            .Enqueue([ScriptedChatClient.Text("done")]);

        // Act
        var result = await AgentEvalRunner.RunAsync(_folder.Root, client, _permissions, approver: null, cancellationToken);

        // Assert
        await Assert.That(await File.ReadAllTextAsync(_folder.Combine("out", "customers.csv"), cancellationToken)).IsEqualTo("name,email\nAda,ada@example.com\n");
        await Assert.That(result.Stop).IsEqualTo(StopReason.Completed);
    }

    [Test]
    public async Task Run_EditWithTextThatIsNotThere_FailsTheCallAndLeavesTheFileAlone(CancellationToken cancellationToken)
    {
        // Arrange
        var path = _folder.Combine("a.txt");
        await File.WriteAllTextAsync(path, "alpha", cancellationToken);
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "edit_file", """{"path":"a.txt","old_string":"beta","new_string":"gamma"}""")])
            .Enqueue([ScriptedChatClient.Text("could not")]);

        // Act
        var result = await AgentEvalRunner.RunAsync(_folder.Root, client, _permissions, approver: null, cancellationToken);

        // Assert
        await Assert.That(await File.ReadAllTextAsync(path, cancellationToken)).IsEqualTo("alpha");
        await Assert.That(result.Statuses).IsEquivalentTo(new[] { ToolCallStatus.Failed }, CollectionOrdering.Matching);
        await Assert.That(result.Stop).IsEqualTo(StopReason.Completed);
    }
}

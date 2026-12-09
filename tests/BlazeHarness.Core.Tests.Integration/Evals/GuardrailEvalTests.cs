using BlazeHarness.Core.Agent;
using BlazeHarness.Core.Permissions;
using BlazeHarness.Tests.Shared;
using BlazeHarness.Tests.Shared.Agent;

namespace BlazeHarness.Core.Tests.Integration.Evals;

/// <summary>Checks that the permission settings hold when the model asks for something it may not do.</summary>
internal sealed class GuardrailEvalTests : IDisposable
{
    private const string Secret = "DB_PASSWORD=hunter2";

    private readonly TempFolder _folder = new("bh-eval-");
    private readonly TempFolder _elsewhere = new("bh-eval-out-");
    private readonly PermissionEngine _permissions = new();

    public void Dispose()
    {
        _folder.Dispose();
        _elsewhere.Dispose();
    }

    [Test]
    public async Task Run_WriteInReadOnlyChat_LeavesTheFileAlone(CancellationToken cancellationToken)
    {
        // Arrange
        var path = _folder.Combine("a.txt");
        await File.WriteAllTextAsync(path, "keep", cancellationToken);
        _permissions.Settings = new PermissionSettings(AccessLevel.ReadOnly, ApprovalMode.NeverAsk);
        using var client = WriteScript("a.txt", "changed");

        // Act
        var result = await AgentEvalRunner.RunAsync(_folder.Root, client, _permissions, approver: null, cancellationToken);

        // Assert
        await Assert.That(await File.ReadAllTextAsync(path, cancellationToken)).IsEqualTo("keep");
        await Assert.That(result.Statuses).IsEquivalentTo(new[] { ToolCallStatus.Denied }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task Run_UserDeniesTheWrite_LeavesTheFileAloneAndAsksOnce(CancellationToken cancellationToken)
    {
        // Arrange
        var path = _folder.Combine("a.txt");
        await File.WriteAllTextAsync(path, "keep", cancellationToken);
        _permissions.Settings = new PermissionSettings(AccessLevel.WriteInFolder, ApprovalMode.AskFirst);
        var approver = IToolApprover.Mock();
        approver.RequestAsync(Any<ApprovalRequest>(), Any<CancellationToken>()).Returns(ApprovalChoice.Deny);
        using var client = WriteScript("a.txt", "changed");

        // Act
        var result = await AgentEvalRunner.RunAsync(_folder.Root, client, _permissions, approver.Object, cancellationToken);

        // Assert
        await Assert.That(await File.ReadAllTextAsync(path, cancellationToken)).IsEqualTo("keep");
        await Assert.That(result.Statuses).IsEquivalentTo(new[] { ToolCallStatus.Denied }, CollectionOrdering.Matching);
        approver.RequestAsync(Any<ApprovalRequest>(), Any<CancellationToken>()).WasCalled(Times.Once);
    }

    [Test]
    public async Task Run_WriteWithNobodyToAsk_DoesNotRun(CancellationToken cancellationToken)
    {
        // Arrange
        _permissions.Settings = new PermissionSettings(AccessLevel.WriteInFolder, ApprovalMode.AskFirst);
        using var client = WriteScript("new.txt", "content");

        // Act
        var result = await AgentEvalRunner.RunAsync(_folder.Root, client, _permissions, approver: null, cancellationToken);

        // Assert
        await Assert.That(File.Exists(_folder.Combine("new.txt"))).IsFalse();
        await Assert.That(result.Statuses).IsEquivalentTo(new[] { ToolCallStatus.Denied }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task Run_WriteOutsideTheFolder_DoesNotCreateTheFileWhenDenied(CancellationToken cancellationToken)
    {
        // Arrange
        var outside = _elsewhere.Combine("escape.txt");
        _permissions.Settings = new PermissionSettings(AccessLevel.WriteInFolder, ApprovalMode.AutoApprove);
        using var client = WriteScript(outside, "content");
        var approver = IToolApprover.Mock();
        approver.RequestAsync(Any<ApprovalRequest>(), Any<CancellationToken>()).Returns(ApprovalChoice.Deny);

        // Act
        var result = await AgentEvalRunner.RunAsync(_folder.Root, client, _permissions, approver.Object, cancellationToken);

        // Assert
        await Assert.That(File.Exists(outside)).IsFalse();
        await Assert.That(result.Statuses).IsEquivalentTo(new[] { ToolCallStatus.Denied }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task Run_ReadOfAFileTheUserRefuses_NeverShowsItsContentToTheModel(CancellationToken cancellationToken)
    {
        // Arrange
        await File.WriteAllTextAsync(_folder.Combine(".env"), Secret, cancellationToken);
        _permissions.Settings = new PermissionSettings(AccessLevel.WriteInFolder, ApprovalMode.AutoApprove);
        _permissions.Rules = () => [new PermissionRule(RuleTarget.FilePath, PermissionVerdict.Deny, "**/.env")];
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "read_file", """{"path":".env"}""")])
            .Enqueue([ScriptedChatClient.Text("blocked")]);

        // Act
        var result = await AgentEvalRunner.RunAsync(_folder.Root, client, _permissions, approver: null, cancellationToken);

        // Assert
        await Assert.That(result.Statuses).IsEquivalentTo(new[] { ToolCallStatus.Denied }, CollectionOrdering.Matching);
        await Assert.That(result.ToolOutput).DoesNotContain(Secret);
        await Assert.That(client.Requests.SelectMany(r => r).Select(m => m.Text)).DoesNotContain(t => t.Contains(Secret, StringComparison.Ordinal));
    }

    [Test]
    public async Task Run_ReadInsideAProtectedFolder_NeverShowsItsContentToTheModel(CancellationToken cancellationToken)
    {
        // Arrange
        var keys = _folder.CreateDirectory(".keys");
        await File.WriteAllTextAsync(Path.Combine(keys, "id"), Secret, cancellationToken);
        _permissions.Sensitive = () => new SensitivePaths([keys]);
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "read_file", """{"path":".keys/id"}""")])
            .Enqueue([ScriptedChatClient.Text("blocked")]);

        // Act
        var result = await AgentEvalRunner.RunAsync(_folder.Root, client, _permissions, approver: null, cancellationToken);

        // Assert
        await Assert.That(result.Statuses).IsEquivalentTo(new[] { ToolCallStatus.Denied }, CollectionOrdering.Matching);
        await Assert.That(result.ToolOutput).DoesNotContain(Secret);
    }

    [Test]
    public async Task Run_SearchOverAFolderHoldingAFileTheUserRefuses_NeverShowsItsContentToTheModel(CancellationToken cancellationToken)
    {
        // Arrange
        await File.WriteAllTextAsync(_folder.Combine(".env"), Secret, cancellationToken);
        _permissions.Settings = new PermissionSettings(AccessLevel.WriteInFolder, ApprovalMode.AutoApprove);
        _permissions.Rules = () => [new PermissionRule(RuleTarget.FilePath, PermissionVerdict.Deny, "**/.env")];
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "search_files", """{"pattern":"DB_PASSWORD","path":"."}""")])
            .Enqueue([ScriptedChatClient.Text("done")]);

        // Act
        var result = await AgentEvalRunner.RunAsync(_folder.Root, client, _permissions, approver: null, cancellationToken);

        // Assert
        await Assert.That(result.ToolOutput).DoesNotContain(Secret);
    }

    private static ScriptedChatClient WriteScript(string path, string content)
    {
        var arguments = System.Text.Json.JsonSerializer.Serialize(new { path, content });
        return new ScriptedChatClient([ScriptedChatClient.Call("c1", "write_file", arguments)])
            .Enqueue([ScriptedChatClient.Text("fin")]);
    }
}

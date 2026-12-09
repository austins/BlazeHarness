using BlazeHarness.Core.Agent;
using BlazeHarness.Core.Agent.Events;
using BlazeHarness.Core.Diff;
using BlazeHarness.Core.Permissions;
using BlazeHarness.Core.Tools;
using BlazeHarness.Core.Tools.Files;
using BlazeHarness.Tests.Shared;
using BlazeHarness.Tests.Shared.Agent;
using Microsoft.Extensions.AI;

namespace BlazeHarness.Core.Tests.Integration.Agent;

internal sealed class ChatRunnerApprovalTests : IDisposable
{
    private readonly TempFolder _temp = new("approval-");

    public void Dispose()
    {
        _temp.Dispose();
    }

    [Test]
    [SkipUnless(SymlinkSupport.Reason, nameof(SymlinkSupport.CanCreate), typeof(SymlinkSupport))]
    [Arguments(true)]
    [Arguments(false)]
    public async Task RunAsync_LinkRetargetedDuringApproval_DoesNotReadEitherTarget(
        bool protectTarget,
        CancellationToken cancellationToken)
    {
        // Arrange
        var root = _temp.CreateDirectory("work");
        var original = _temp.Combine("original.txt");
        var replacement = _temp.Combine("replacement.txt");
        var link = Path.Combine(root, "link.txt");
        await File.WriteAllTextAsync(original, "original content", cancellationToken);
        await File.WriteAllTextAsync(replacement, "private content", cancellationToken);
        File.CreateSymbolicLink(link, original);
        var permissions = new PermissionEngine
        {
            Sensitive = () => protectTarget ? new SensitivePaths([replacement]) : SensitivePaths.None,
        };
        var approver = IToolApprover.Mock();
        approver
            .RequestAsync(Any<ApprovalRequest>(), Any<CancellationToken>())
            .Returns((_, _) =>
            {
                File.Delete(link);
                File.CreateSymbolicLink(link, replacement);
                return Task.FromResult(ApprovalChoice.AllowForChat);
            });
        using var client =
            new ScriptedChatClient([ScriptedChatClient.Call("call", "read_file", """{"path":"link.txt"}""")]).Enqueue(
                [ScriptedChatClient.Text("done")]);
        var tools = new ToolSet([new ReadFileTool()], new ToolContext(root), TimeProvider.System);
        List<ChatMessage> history = [new(ChatRole.User, "Read the file.")];
        List<AgentEvent> events = [];

        // Act
        await foreach (var item in ChatRunner.RunAsync(
                           client,
                           history,
                           new ChatOptions(),
                           TimeProvider.System,
                           tools,
                           approver.Object,
                           permissions,
                           cancellationToken: cancellationToken))
        {
            events.Add(item);
        }

        // Assert
        var result = events.OfType<ToolCallFinished>().Single();
        await Assert.That(result.Status).IsEqualTo(ToolCallStatus.Denied);
        await Assert.That(result.Output).DoesNotContain("private content");
        await Assert.That(result.Output).DoesNotContain("original content");
        await Assert
            .That(
                permissions.Evaluate(new ReadFileTool(), """{"path":"../original.txt"}""", new ToolContext(root))
                    .Verdict)
            .IsEqualTo(PermissionVerdict.Ask);
    }

    [Test]
    public async Task RunAsync_WriteFileNeedingApproval_PreviewsTheChangeBeforeAsking(
        CancellationToken cancellationToken)
    {
        // Arrange
        var root = _temp.CreateDirectory("work");
        await File.WriteAllTextAsync(Path.Combine(root, "notes.txt"), "keep\nold", cancellationToken);
        var approver = IToolApprover.Mock();
        approver.RequestAsync(Any<ApprovalRequest>(), Any<CancellationToken>()).Returns(ApprovalChoice.Deny);

        // Act
        var events = await RunWriteAsync(root, new PermissionEngine(), approver.Object, cancellationToken);

        // Assert
        var preview = await Assert.That(events.OfType<ToolChangePreview>()).HasSingleItem();
        await Assert
            .That(preview.Lines)
            .IsEquivalentTo(
                new[]
                {
                    new DiffLine(DiffKind.Same, "keep"),
                    new DiffLine(DiffKind.Removed, "old"),
                    new DiffLine(DiffKind.Added, "new"),
                },
                CollectionOrdering.Matching);
        await Assert.That(events.IndexOf(preview)).IsLessThan(events.FindIndex(e => e is ToolAwaitingApproval));
        await Assert
            .That(await File.ReadAllTextAsync(Path.Combine(root, "notes.txt"), cancellationToken))
            .IsEqualTo("keep\nold");
    }

    [Test]
    public async Task RunAsync_WriteFileToAProtectedFile_HasNoPreview(CancellationToken cancellationToken)
    {
        // Arrange
        var root = _temp.CreateDirectory("work");
        var target = Path.Combine(root, "notes.txt");
        await File.WriteAllTextAsync(target, "private", cancellationToken);
        var permissions = new PermissionEngine { Sensitive = () => new SensitivePaths([target]) };
        var approver = IToolApprover.Mock();
        approver.RequestAsync(Any<ApprovalRequest>(), Any<CancellationToken>()).Returns(ApprovalChoice.Deny);

        // Act
        var events = await RunWriteAsync(root, permissions, approver.Object, cancellationToken);

        // Assert
        await Assert.That(events.OfType<ToolChangePreview>()).IsEmpty();
    }

    private static async Task<List<AgentEvent>> RunWriteAsync(
        string root,
        PermissionEngine permissions,
        IToolApprover approver,
        CancellationToken cancellationToken)
    {
        using var client =
            new ScriptedChatClient(
                    [ScriptedChatClient.Call("call", "write_file", """{"path":"notes.txt","content":"keep\nnew"}""")])
                .Enqueue([ScriptedChatClient.Text("done")]);
        var tools = new ToolSet([new WriteFileTool()], new ToolContext(root), TimeProvider.System);
        List<ChatMessage> history = [new(ChatRole.User, "Edit the file.")];
        List<AgentEvent> events = [];
        await foreach (var item in ChatRunner.RunAsync(
                           client,
                           history,
                           new ChatOptions(),
                           TimeProvider.System,
                           tools,
                           approver,
                           permissions,
                           cancellationToken: cancellationToken))
        {
            events.Add(item);
        }

        return events;
    }
}

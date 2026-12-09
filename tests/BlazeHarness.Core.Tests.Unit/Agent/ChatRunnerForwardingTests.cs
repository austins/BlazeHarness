using BlazeHarness.Core.Agent;
using BlazeHarness.Core.Agent.Events;
using BlazeHarness.Core.Permissions;
using BlazeHarness.Core.Tools;
using BlazeHarness.Tests.Shared;
using BlazeHarness.Tests.Shared.Agent;
using Microsoft.Extensions.AI;
using System.Text.Json;

namespace BlazeHarness.Core.Tests.Unit.Agent;

internal sealed class ChatRunnerForwardingTests
{
    [Test]
    public async Task RunAsync_ForwardedCall_RunsTheRealToolWithItsOwnArguments(CancellationToken cancellationToken)
    {
        // Arrange
        string? seen = null;
        var real = new FakeTool("srv__read", isReadOnly: true, (args, _) =>
        {
            seen = args.RequiredString("path");
            return Task.FromResult(ToolResult.Ok("contents"));
        });
        var forwarder = new ForwardingTool(new ForwardedCall(real, """{"path":"a.txt"}""", "srv__read", null));
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "use_tool", """{"name":"srv__read","arguments":{"path":"a.txt"}}""")])
            .Enqueue([ScriptedChatClient.Text("fin")]);
        var history = NewHistory();

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, history, cancellationToken, tools: Tools(forwarder));

        // Assert
        await Assert.That(seen).IsEqualTo("a.txt");
        await Assert.That(events.OfType<ToolCallRequested>().Single().Summary).StartsWith("srv__read");
        await Assert.That(events.OfType<ToolCallFinished>().Single().Status).IsEqualTo(ToolCallStatus.Succeeded);
        await Assert.That(history[1].Contents.OfType<FunctionCallContent>().Single().Name).IsEqualTo("use_tool");
        await Assert.That(history[2].Contents.OfType<FunctionResultContent>().Single().Result).IsEqualTo("contents");
    }

    [Test]
    public async Task RunAsync_ForwardedCallToAWriteTool_AsksAboutTheRealTool(CancellationToken cancellationToken)
    {
        // Arrange
        var real = new FakeTool("srv__write", isReadOnly: false);
        var forwarder = new ForwardingTool(new ForwardedCall(real, "{}", "srv__write", null));
        var approver = IToolApprover.Mock();
        approver.RequestAsync(Any<ApprovalRequest>(), Any<CancellationToken>()).Returns(ApprovalChoice.Deny);
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "use_tool", """{"name":"srv__write"}""")])
            .Enqueue([ScriptedChatClient.Text("fin")]);

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, NewHistory(), cancellationToken, tools: Tools(forwarder), approver: approver.Object);

        // Assert
        approver.RequestAsync(Is<ApprovalRequest>(r => r.ToolName == "srv__write"), Any<CancellationToken>()).WasCalled(Times.Once);
        await Assert.That(real.Started).IsEqualTo(0);
        await Assert.That(events.OfType<ToolCallFinished>().Single().Status).IsEqualTo(ToolCallStatus.Denied);
    }

    [Test]
    public async Task RunAsync_ForwardedCallThatDoesNotResolve_FailsWithTheProblem(CancellationToken cancellationToken)
    {
        // Arrange
        var forwarder = new ForwardingTool(new ForwardedCall(null, "{}", "srv__nope", "There is no tool named 'srv__nope'."));
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "use_tool", """{"name":"srv__nope"}""")])
            .Enqueue([ScriptedChatClient.Text("fin")]);

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, NewHistory(), cancellationToken, tools: Tools(forwarder));

        // Assert
        var finished = events.OfType<ToolCallFinished>().Single();
        await Assert.That(finished.Status).IsEqualTo(ToolCallStatus.Failed);
        await Assert.That(finished.Output).Contains("There is no tool named 'srv__nope'.");
    }

    private static List<ChatMessage> NewHistory()
    {
        return [new(ChatRole.User, "hi")];
    }

    private static ToolSet Tools(params ITool[] tools)
    {
        return new(tools, new ToolContext(Path.GetTempPath()), TimeProvider.System);
    }

    private sealed class ForwardingTool(ForwardedCall call) : IForwardingTool
    {
        public string Name => "use_tool";

        public string Description => "Forwards.";

        public string InputSchema => """{"type":"object","properties":{}}""";

        public bool IsReadOnly => false;

        public TimeSpan Timeout => TestTimeouts.Default;

        public string Summarize(JsonElement arguments)
        {
            return "forward";
        }

        public Task<ForwardedCall> ResolveAsync(ToolArguments arguments, CancellationToken cancellationToken)
        {
            return Task.FromResult(call);
        }

        public Task<ToolResult> ExecuteAsync(ToolArguments arguments, ToolContext context, CancellationToken cancellationToken)
        {
            return Task.FromResult(ToolResult.Error("not resolved"));
        }
    }
}

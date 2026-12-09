using BlazeHarness.Core.Agent;
using BlazeHarness.Core.Agent.Events;
using BlazeHarness.Core.Tools;
using BlazeHarness.Tests.Shared.Agent;
using Microsoft.Extensions.AI;

namespace BlazeHarness.Core.Tests.Unit.Agent;

internal sealed class ChatRunnerTruncationTests
{
    [Test]
    public async Task RunAsync_CallInAReplyCutOff_RefusesItAndAsksAgain(CancellationToken cancellationToken)
    {
        // Arrange
        var tool = new FakeTool("write", isReadOnly: true);
        using var client = new ScriptedChatClient(CutOff("c0"))
            .Enqueue([ScriptedChatClient.Text("done")]);
        var history = NewHistory();

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, history, cancellationToken, tools: Tools(tool));

        // Assert
        await Assert.That(tool.Started).IsEqualTo(0);
        await Assert.That(events.OfType<ResponseTruncated>()).IsEmpty();
        var finished = await Assert.That(events.OfType<ToolCallFinished>()).HasSingleItem();
        await Assert.That(finished.Status).IsEqualTo(ToolCallStatus.Failed);
        await Assert.That(client.Requests).Count().IsEqualTo(2);
        var result = history[2].Contents.OfType<FunctionResultContent>().Single().Result;
        await Assert.That(result as string).Contains(ChatRunner.TruncatedCallError);
        await Assert.That(events[^1]).IsEqualTo(new Done(StopReason.Completed));
    }

    [Test]
    public async Task RunAsync_EveryReplyCutOff_StopsAfterTheRetriesWithTheWarning(CancellationToken cancellationToken)
    {
        // Arrange
        var tool = new FakeTool("write", isReadOnly: true);
        using var client = new ScriptedChatClient(CutOff("c0"));
        for (var i = 1; i <= ChatRunner.MaxTruncatedRetries; i++)
        {
            client.Enqueue(CutOff($"c{i}"));
        }

        var history = NewHistory();

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, history, cancellationToken, tools: Tools(tool));

        // Assert
        await Assert.That(tool.Started).IsEqualTo(0);
        await Assert.That(client.Requests).Count().IsEqualTo(ChatRunner.MaxTruncatedRetries + 1);
        await Assert.That(events.OfType<ResponseTruncated>()).HasSingleItem();
        await Assert.That(events[^1]).IsEqualTo(new Done(StopReason.Completed));
        await Assert.That(history[^1].Role).IsEqualTo(ChatRole.Tool);
    }

    private static ChatResponseUpdate[] CutOff(string callId)
    {
        return [ScriptedChatClient.Call(callId, "write", """{"path":"a"}"""), new ChatResponseUpdate { FinishReason = ChatFinishReason.Length }];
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

using BlazeHarness.Core.Agent;
using BlazeHarness.Core.Agent.Events;
using BlazeHarness.Core.Attachments;
using BlazeHarness.Core.Permissions;
using BlazeHarness.Core.Tools;
using BlazeHarness.Tests.Shared;
using BlazeHarness.Tests.Shared.Agent;
using Microsoft.Extensions.AI;

namespace BlazeHarness.Core.Tests.Unit.Agent;

internal sealed class ChatRunnerToolTests
{
    [Test]
    public async Task RunAsync_ReadOnlyCall_RunsItAndAnswersInSecondRound(CancellationToken cancellationToken)
    {
        // Arrange
        var read = new FakeTool("read", isReadOnly: true);
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "read", """{"a":1}""")])
            .Enqueue([ScriptedChatClient.Text("All done")]);
        var history = NewHistory();

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, history, cancellationToken, tools: Tools(read));

        // Assert
        await Assert.That(events).IsEquivalentTo(
            new AgentEvent[]
            {
                new ToolCallRequested("c1", "read", """{"a":1}""", "fake read"),
                new ToolCallRunning("c1"),
                new ToolCallFinished("c1", "read", "read done", ToolCallStatus.Succeeded),
                new NewResponse(),
                new TextDelta("All done"),
                new Done(StopReason.Completed),
            },
            CollectionOrdering.Matching);
        await Assert.That(history.Select(m => m.Role)).IsEquivalentTo(new[] { ChatRole.User, ChatRole.Assistant, ChatRole.Tool, ChatRole.Assistant }, CollectionOrdering.Matching);
        var call = await Assert.That(history[1].Contents.OfType<FunctionCallContent>()).HasSingleItem();
        await Assert.That(call.CallId).IsEqualTo("c1");
        var result = await Assert.That(history[2].Contents.OfType<FunctionResultContent>()).HasSingleItem();
        await Assert.That(result.Result).IsEqualTo("read done");
        var definition = await Assert.That(client.Options[0]!.Tools!).HasSingleItem();
        await Assert.That(definition.Name).IsEqualTo("read");
    }

    [Test]
    public async Task RunAsync_CallReturnsAnImage_SendsItInAUserMessageAfterTheResults(CancellationToken cancellationToken)
    {
        // Arrange
        var image = new DataContent(new byte[] { 1, 2, 3 }, "image/png");
        var shot = new FakeTool("shot", isReadOnly: true, (_, _) => Task.FromResult(ToolResult.WithImage("saved", image)));
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "shot")])
            .Enqueue([ScriptedChatClient.Text("Looks fine")]);
        var history = NewHistory();

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, history, cancellationToken, tools: Tools(shot));

        // Assert
        var shotCall = events.OfType<ToolCallFinished>().Single();
        var picture = await Assert.That(shotCall.Images!).HasSingleItem();
        await Assert.That(picture.Content).IsSameReferenceAs(image);
        await Assert.That(history.Select(m => m.Role)).IsEquivalentTo(new[] { ChatRole.User, ChatRole.Assistant, ChatRole.Tool, ChatRole.User, ChatRole.Assistant }, CollectionOrdering.Matching);
        await Assert.That(history[3].Contents).Count().IsEqualTo(4);
        await Assert.That(history[3].Text).IsEqualTo("<tool_response>\n[Picture from shot call c1:]\n</tool_response>");
        await Assert.That(history[3].Contents[2]).IsSameReferenceAs(image);
        await Assert.That(client.Requests[1]).Contains(history[3]);
    }

    [Test]
    public async Task RunAsync_CallReturnsImages_KeepsOnlyTheOnesWithoutACopyAndLabelsThemWithTheirIds(CancellationToken cancellationToken)
    {
        // Arrange
        var fresh = new DataContent(new byte[] { 1, 2, 3 }, "image/png");
        var saved = new AttachmentInfo("bbbbbbbb", "old.png", "image/png", 3, 0);
        var shot = new FakeTool("shot", isReadOnly: true, (_, _) => Task.FromResult(ToolResult.Ok("saved") with
        {
            Images = [new ToolImage(fresh), new ToolImage(new DataContent(new byte[] { 4, 5, 6 }, "image/png"), saved)],
        }));
        var keeper = IToolImageKeeper.Mock();
        keeper.KeepAsync("shot", fresh).Returns(new AttachmentInfo("aaaaaaaa", "shot.png", "image/png", 3, 0));
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "shot")])
            .Enqueue([ScriptedChatClient.Text("Looks fine")]);
        var history = NewHistory();

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, history, cancellationToken, tools: Tools(shot), images: keeper.Object);

        // Assert
        keeper.KeepAsync(Any<string>(), Any<DataContent>()).WasCalled(Times.Once);
        await Assert.That(events.OfType<ToolCallFinished>().Single().Images!.Select(i => i.Attachment!.Id)).IsEquivalentTo(["aaaaaaaa", "bbbbbbbb"], CollectionOrdering.Matching);
        await Assert.That(history[3].Text).Contains("[Picture 1 of 2 from shot call c1, attachment aaaaaaaa:]");
        await Assert.That(history[3].Text).Contains("[Picture 2 of 2 from shot call c1, attachment bbbbbbbb:]");
    }

    [Test]
    public async Task RunAsync_TwoReadOnlyCalls_RunThemAtTheSameTime(CancellationToken cancellationToken)
    {
        // Arrange
        var bothStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = 0;
        var read = new FakeTool("read", isReadOnly: true, async (_, ct) =>
        {
            if (Interlocked.Increment(ref started) == 2)
            {
                bothStarted.SetResult();
            }

            await bothStarted.Task.WaitAsync(TestTimeouts.Default, ct);
            return ToolResult.Ok("ok");
        });
        using var client = new ScriptedChatClient(
                [ScriptedChatClient.Call("c1", "read"), ScriptedChatClient.Call("c2", "read")])
            .Enqueue([ScriptedChatClient.Text("fin")]);

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, NewHistory(), cancellationToken, tools: Tools(read));

        // Assert
        await Assert.That(read.MaxConcurrent).IsEqualTo(2);
        await Assert.That(events.OfType<ToolCallFinished>().Select(e => e.Status)).IsEquivalentTo(new[] { ToolCallStatus.Succeeded, ToolCallStatus.Succeeded }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task RunAsync_ReadThenWriteThenRead_AsksOnlyForTheWriteAndKeepsOrder(CancellationToken cancellationToken)
    {
        // Arrange
        var read = new FakeTool("read", isReadOnly: true);
        var write = new FakeTool("write", isReadOnly: false);
        var approver = Approver(ApprovalChoice.AllowOnce);
        using var client = new ScriptedChatClient(
                [ScriptedChatClient.Call("c1", "read"), ScriptedChatClient.Call("c2", "write"), ScriptedChatClient.Call("c3", "read")])
            .Enqueue([ScriptedChatClient.Text("fin")]);
        var history = NewHistory();

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, history, cancellationToken, tools: Tools(read, write), approver: approver.Object);

        // Assert
        approver.RequestAsync(Any<ApprovalRequest>(), Any<CancellationToken>()).WasCalled(Times.Once);
        approver.RequestAsync(Is<ApprovalRequest>(r => r.ToolName == "write"), Any<CancellationToken>()).WasCalled(Times.Once);
        await Assert.That(events.OfType<ToolCallFinished>().Select(e => e.CallId)).IsEquivalentTo(["c1", "c2", "c3"], CollectionOrdering.Matching);
        var awaiting = await Assert.That(events.OfType<ToolAwaitingApproval>()).HasSingleItem();
        await Assert.That(awaiting.CallId).IsEqualTo("c2");
        await Assert.That(ContainsInOrder(events, awaiting, new ToolCallRunning("c2"))).IsTrue();
        await Assert.That(history[2].Contents.OfType<FunctionResultContent>().Select(r => r.CallId)).IsEquivalentTo(["c1", "c2", "c3"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task RunAsync_ApprovalDenied_DoesNotRunAndTellsTheModel(CancellationToken cancellationToken)
    {
        // Arrange
        var write = new FakeTool("write", isReadOnly: false);
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "write")])
            .Enqueue([ScriptedChatClient.Text("ok, skipping")]);
        var history = NewHistory();

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, history, cancellationToken, tools: Tools(write), approver: Approver(ApprovalChoice.Deny).Object);

        // Assert
        await Assert.That(write.Started).IsEqualTo(0);
        var finished = await Assert.That(events.OfType<ToolCallFinished>()).HasSingleItem();
        await Assert.That(finished.Status).IsEqualTo(ToolCallStatus.Denied);
        await Assert.That(history[2].Contents.OfType<FunctionResultContent>().Single().Result!.ToString()).Contains("denied");
    }

    [Test]
    public async Task RunAsync_NoApprover_DeniesCallThatIsNotReadOnly(CancellationToken cancellationToken)
    {
        // Arrange
        var write = new FakeTool("write", isReadOnly: false);
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "write")])
            .Enqueue([ScriptedChatClient.Text("fin")]);

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, NewHistory(), cancellationToken, tools: Tools(write));

        // Assert
        await Assert.That(write.Started).IsEqualTo(0);
        await Assert.That(events.OfType<ToolCallFinished>().Single().Status).IsEqualTo(ToolCallStatus.Denied);
        await Assert.That(events.OfType<ToolAwaitingApproval>()).IsEmpty();
    }

    [Test]
    public async Task RunAsync_UnknownTool_FailsTheCallAndListsTheTools(CancellationToken cancellationToken)
    {
        // Arrange
        var read = new FakeTool("read", isReadOnly: true);
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "nope")])
            .Enqueue([ScriptedChatClient.Text("fin")]);
        var history = NewHistory();

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, history, cancellationToken, tools: Tools(read));

        // Assert
        var finished = events.OfType<ToolCallFinished>().Single();
        await Assert.That(finished.Status).IsEqualTo(ToolCallStatus.Failed);
        await Assert.That(finished.Output).Contains("nope");
        await Assert.That(finished.Output).Contains("read");
        await Assert.That(history[2].Contents.OfType<FunctionResultContent>().Single().Result!.ToString()).StartsWith("Error: ");
    }

    [Test]
    public async Task RunAsync_ToolReturnsError_MarksTheCallFailed(CancellationToken cancellationToken)
    {
        // Arrange
        var read = new FakeTool("read", isReadOnly: true, (_, _) => Task.FromResult(ToolResult.Error("no such file")));
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "read")])
            .Enqueue([ScriptedChatClient.Text("fin")]);

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, NewHistory(), cancellationToken, tools: Tools(read));

        // Assert
        await Assert.That(events.OfType<ToolCallFinished>().Single()).IsEqualTo(new ToolCallFinished("c1", "read", "no such file", ToolCallStatus.Failed));
    }

    [Test]
    public async Task RunAsync_ToolThrows_MarksTheCallFailedAndContinues(CancellationToken cancellationToken)
    {
        // Arrange
        var read = new FakeTool("read", isReadOnly: true, (_, _) => throw new InvalidOperationException("kaput"));
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "read")])
            .Enqueue([ScriptedChatClient.Text("fin")]);

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, NewHistory(), cancellationToken, tools: Tools(read));

        // Assert
        await Assert.That(events.OfType<ToolCallFinished>().Single().Output).Contains("kaput");
        await Assert.That(events[^1]).IsEqualTo(new Done(StopReason.Completed));
    }

    [Test]
    public async Task RunAsync_NoLimitGiven_KeepsCallingPastFiftyRounds(CancellationToken cancellationToken)
    {
        // Arrange
        var read = new FakeTool("read", isReadOnly: true);
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c0", "read")]);
        for (var i = 1; i < 60; i++)
        {
            client.Enqueue([ScriptedChatClient.Call("c" + i, "read")]);
        }

        client.Enqueue([ScriptedChatClient.Text("done")]);

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, NewHistory(), cancellationToken, tools: Tools(read));

        // Assert
        await Assert.That(events[^1]).IsEqualTo(new Done(StopReason.Completed));
        await Assert.That(client.Requests).Count().IsEqualTo(61);
    }

    [Test]
    public async Task RunAsync_ReplyIsOnlyATextToolCall_TellsTheModelAndAsksAgain(CancellationToken cancellationToken)
    {
        // Arrange
        var read = new FakeTool("read", isReadOnly: true);
        using var client = new ScriptedChatClient(
                [ScriptedChatClient.Text("<tool_call><function=read><parameter=path>a</parameter></function></tool_call>")])
            .Enqueue([ScriptedChatClient.Call("c1", "read")])
            .Enqueue([ScriptedChatClient.Text("fin")]);
        var history = NewHistory();

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, history, cancellationToken, tools: Tools(read));

        // Assert
        await Assert.That(events[^1]).IsEqualTo(new Done(StopReason.Completed));
        await Assert.That(events.OfType<ToolCallFinished>()).HasSingleItem();
        await Assert.That(history.Select(m => m.Role)).IsEquivalentTo(new[] { ChatRole.User, ChatRole.Assistant, ChatRole.User, ChatRole.Assistant, ChatRole.Tool, ChatRole.Assistant }, CollectionOrdering.Matching);
        await Assert.That(history[2].Text).Contains("tool interface");
    }

    [Test]
    public async Task RunAsync_ModelKeepsWritingTextToolCalls_GivesUpAfterThreeNotices(CancellationToken cancellationToken)
    {
        // Arrange
        var read = new FakeTool("read", isReadOnly: true);
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("<tool_call>x")]);
        for (var i = 0; i < 4; i++)
        {
            client.Enqueue([ScriptedChatClient.Text("<tool_call>x")]);
        }

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, NewHistory(), cancellationToken, tools: Tools(read));

        // Assert
        await Assert.That(events[^1]).IsEqualTo(new Done(StopReason.Completed));
        await Assert.That(client.Requests).Count().IsEqualTo(4);
    }

    [Test]
    public async Task RunAsync_CancelledWhileToolRuns_AnswersEveryCallInHistory()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        var read = new FakeTool("read", isReadOnly: true);
        var write = new FakeTool("write", isReadOnly: false, async (_, ct) =>
        {
            await cts.CancelAsync();
            await Task.Delay(TimeSpan.FromSeconds(10), ct);
            return ToolResult.Ok("never");
        });
        using var client = new ScriptedChatClient(
            [ScriptedChatClient.Call("c1", "read"), ScriptedChatClient.Call("c2", "write"), ScriptedChatClient.Call("c3", "read")]);
        var history = NewHistory();

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, history, cts.Token, tools: Tools(read, write), approver: Approver(ApprovalChoice.AllowOnce).Object);

        // Assert
        await Assert.That(events.OfType<ToolCallFinished>().Select(e => (e.CallId, e.Status))).IsEquivalentTo(
            [
                ("c1", ToolCallStatus.Succeeded),
                ("c2", ToolCallStatus.Cancelled),
                ("c3", ToolCallStatus.Cancelled),
            ],
            CollectionOrdering.Matching);
        await Assert.That(events[^1]).IsEqualTo(new Done(StopReason.Cancelled));
        await Assert.That(history[^1].Contents.OfType<FunctionResultContent>().Select(r => r.CallId)).IsEquivalentTo(["c1", "c2", "c3"], CollectionOrdering.Matching);
        await Assert.That(client.Requests).HasSingleItem();
    }

    [Test]
    public async Task RunAsync_WriteWhenReadOnly_DeniesWithoutAsking(CancellationToken cancellationToken)
    {
        // Arrange
        var write = new FakeTool("write", isReadOnly: false);
        var approver = Approver(ApprovalChoice.AllowOnce);
        var permissions = new PermissionEngine { Settings = new PermissionSettings(AccessLevel.ReadOnly, ApprovalMode.AskFirst) };
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "write")])
            .Enqueue([ScriptedChatClient.Text("fin")]);
        var history = NewHistory();

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, history, cancellationToken, tools: Tools(write), approver: approver.Object, permissions: permissions);

        // Assert
        await Assert.That(write.Started).IsEqualTo(0);
        approver.RequestAsync(Any<ApprovalRequest>(), Any<CancellationToken>()).WasNeverCalled();
        await Assert.That(events.OfType<ToolCallFinished>().Single().Status).IsEqualTo(ToolCallStatus.Denied);
        await Assert.That(history[2].Contents.OfType<FunctionResultContent>().Single().Result!.ToString()).Contains("Read only");
    }

    [Test]
    public async Task RunAsync_AccessDowngradedDuringApproval_DoesNotRunTheCall(CancellationToken cancellationToken)
    {
        // Arrange
        var write = new FakeTool("write", isReadOnly: false);
        var permissions = new PermissionEngine();
        var approver = IToolApprover.Mock();
        approver.RequestAsync(Any<ApprovalRequest>(), Any<CancellationToken>()).Returns((ApprovalRequest _, CancellationToken _) =>
        {
            permissions.Settings = new PermissionSettings(AccessLevel.ReadOnly, ApprovalMode.AskFirst);
            return Task.FromResult(ApprovalChoice.AllowForChat);
        });
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "write")])
            .Enqueue([ScriptedChatClient.Text("done")]);

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, NewHistory(), cancellationToken, tools: Tools(write), approver: approver.Object, permissions: permissions);

        // Assert
        await Assert.That(write.Started).IsEqualTo(0);
        await Assert.That(events.OfType<ToolCallFinished>().Single().Status).IsEqualTo(ToolCallStatus.Denied);
        permissions.Settings = PermissionSettings.Default;
        await Assert.That(permissions.Evaluate(write, "{}", Tools(write).Context).Verdict).IsEqualTo(PermissionVerdict.Ask);
    }

    [Test]
    public async Task RunAsync_WriteWhenAutoApprove_RunsWithoutAsking(CancellationToken cancellationToken)
    {
        // Arrange
        var write = new FakeTool("write", isReadOnly: false);
        var approver = Approver(ApprovalChoice.Deny);
        var permissions = new PermissionEngine { Settings = new PermissionSettings(AccessLevel.WriteInFolder, ApprovalMode.AutoApprove) };
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "write")])
            .Enqueue([ScriptedChatClient.Text("fin")]);

        // Act
        await ChatRunnerCollector.CollectAsync(client, NewHistory(), cancellationToken, tools: Tools(write), approver: approver.Object, permissions: permissions);

        // Assert
        await Assert.That(write.Started).IsEqualTo(1);
        approver.RequestAsync(Any<ApprovalRequest>(), Any<CancellationToken>()).WasNeverCalled();
    }

    [Test]
    public async Task RunAsync_AllowedForTheChat_AsksOnlyOnce(CancellationToken cancellationToken)
    {
        // Arrange
        var write = new FakeTool("write", isReadOnly: false);
        var approver = Approver(ApprovalChoice.AllowForChat);
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "write")])
            .Enqueue([ScriptedChatClient.Call("c2", "write")])
            .Enqueue([ScriptedChatClient.Text("fin")]);

        // Act
        await ChatRunnerCollector.CollectAsync(client, NewHistory(), cancellationToken, tools: Tools(write), approver: approver.Object);

        // Assert
        await Assert.That(write.Started).IsEqualTo(2);
        approver.RequestAsync(Is<ApprovalRequest>(r => r.CanRemember), Any<CancellationToken>()).WasCalled(Times.Once);
        approver.RequestAsync(Any<ApprovalRequest>(), Any<CancellationToken>()).WasCalled(Times.Once);
    }

    [Test]
    public async Task RunAsync_AllowForChatWithoutAGrantKey_IsNotRemembered(CancellationToken cancellationToken)
    {
        // Arrange
        var write = new FakeTool("write", isReadOnly: false, pathArguments: ["path"]);
        var approver = Approver(ApprovalChoice.AllowForChat);
        var permissions = new PermissionEngine { Rules = () => [new PermissionRule(RuleTarget.FilePath, PermissionVerdict.Ask, "*")] };
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "write", """{"path":"a.txt"}""")])
            .Enqueue([ScriptedChatClient.Call("c2", "write", """{"path":"a.txt"}""")])
            .Enqueue([ScriptedChatClient.Text("fin")]);

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, NewHistory(), cancellationToken, tools: Tools(write), approver: approver.Object, permissions: permissions);

        // Assert
        await Assert.That(write.Started).IsEqualTo(2);
        approver.RequestAsync(Is<ApprovalRequest>(r => !r.CanRemember), Any<CancellationToken>()).WasCalled(Times.Exactly(2));
        await Assert.That(events.OfType<ToolAwaitingApproval>()).All(e => !e.CanRemember);
    }

    [Test]
    public async Task RunAsync_DeniedOnce_StillAsksAgainForALaterCall(CancellationToken cancellationToken)
    {
        // Arrange
        var write = new FakeTool("write", isReadOnly: false);
        var approver = Approver(ApprovalChoice.Deny);
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "write")])
            .Enqueue([ScriptedChatClient.Call("c2", "write")])
            .Enqueue([ScriptedChatClient.Text("fin")]);

        // Act
        await ChatRunnerCollector.CollectAsync(client, NewHistory(), cancellationToken, tools: Tools(write), approver: approver.Object);

        // Assert
        await Assert.That(write.Started).IsEqualTo(0);
        approver.RequestAsync(Any<ApprovalRequest>(), Any<CancellationToken>()).WasCalled(Times.Exactly(2));
    }

    [Test]
    public async Task RunAsync_AllowedForTheChat_IsNotSharedWithAnotherEngine(CancellationToken cancellationToken)
    {
        // Arrange
        var write = new FakeTool("write", isReadOnly: false);
        var approver = Approver(ApprovalChoice.AllowForChat);
        using var first = new ScriptedChatClient([ScriptedChatClient.Call("c1", "write")]).Enqueue([ScriptedChatClient.Text("fin")]);
        using var second = new ScriptedChatClient([ScriptedChatClient.Call("c2", "write")]).Enqueue([ScriptedChatClient.Text("fin")]);

        // Act
        await ChatRunnerCollector.CollectAsync(first, NewHistory(), cancellationToken, tools: Tools(write), approver: approver.Object, permissions: new PermissionEngine());
        await ChatRunnerCollector.CollectAsync(second, NewHistory(), cancellationToken, tools: Tools(write), approver: approver.Object, permissions: new PermissionEngine());

        // Assert
        approver.RequestAsync(Any<ApprovalRequest>(), Any<CancellationToken>()).WasCalled(Times.Exactly(2));
    }

    [Test]
    public async Task RunAsync_AllowedOnce_AsksAgainNextTime(CancellationToken cancellationToken)
    {
        // Arrange
        var write = new FakeTool("write", isReadOnly: false);
        var approver = Approver(ApprovalChoice.AllowOnce);
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "write")])
            .Enqueue([ScriptedChatClient.Call("c2", "write")])
            .Enqueue([ScriptedChatClient.Text("fin")]);

        // Act
        await ChatRunnerCollector.CollectAsync(client, NewHistory(), cancellationToken, tools: Tools(write), approver: approver.Object);

        // Assert
        approver.RequestAsync(Is<ApprovalRequest>(r => r.ToolName == "write"), Any<CancellationToken>()).WasCalled(Times.Exactly(2));
    }

    [Test]
    public async Task RunAsync_AskedWithAReason_TellsTheUser(CancellationToken cancellationToken)
    {
        // Arrange
        var write = new FakeTool("write", isReadOnly: false);
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "write")])
            .Enqueue([ScriptedChatClient.Text("fin")]);

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, NewHistory(), cancellationToken, tools: Tools(write), approver: Approver(ApprovalChoice.AllowOnce).Object);

        // Assert
        var awaiting = await Assert.That(events.OfType<ToolAwaitingApproval>()).HasSingleItem();
        await Assert.That(awaiting.Reason).IsNotEmpty();
        await Assert.That(awaiting.CanRemember).IsTrue();
    }

    [Test]
    public async Task RunAsync_CancelledWhileAwaitingApproval_CancelsTheCall()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        var write = new FakeTool("write", isReadOnly: false);
        var approver = IToolApprover.Mock();
        approver.RequestAsync(Any<ApprovalRequest>(), Any<CancellationToken>()).Returns(async (ApprovalRequest _, CancellationToken _) =>
        {
            await cts.CancelAsync();
            await Task.Delay(TimeSpan.FromSeconds(10), cts.Token);
            return ApprovalChoice.AllowOnce;
        });
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "write")]);
        var history = NewHistory();

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, history, cts.Token, tools: Tools(write), approver: approver.Object);

        // Assert
        await Assert.That(write.Started).IsEqualTo(0);
        await Assert.That(events.OfType<ToolCallFinished>().Single().Status).IsEqualTo(ToolCallStatus.Cancelled);
        await Assert.That(events[^1]).IsEqualTo(new Done(StopReason.Cancelled));
        await Assert.That(history[^1].Role).IsEqualTo(ChatRole.Tool);
    }

    [Test]
    public async Task RunAsync_ModelFailsAfterCalls_DropsTheCalls(CancellationToken cancellationToken)
    {
        // Arrange
        var read = new FakeTool("read", isReadOnly: true);
        using var client = new ScriptedChatClient(
            [ScriptedChatClient.Text("part"), ScriptedChatClient.Call("c1", "read")],
            new InvalidOperationException("boom"));
        var history = NewHistory();

        // Act
        var events = await ChatRunnerCollector.CollectAsync(client, history, cancellationToken, tools: Tools(read));

        // Assert
        await Assert.That(events).DoesNotContain(e => e is ToolCallRequested);
        await Assert.That(events[^1]).IsEqualTo(new Done(StopReason.Error));
        await Assert.That(history).Count().IsEqualTo(2);
        await Assert.That(history[1].Contents.OfType<FunctionCallContent>()).IsEmpty();
        await Assert.That(history[1].Text).IsEqualTo("part");
    }

    private static bool ContainsInOrder(IEnumerable<AgentEvent> events, params AgentEvent[] expected)
    {
        var next = 0;
        foreach (var e in events)
        {
            if (next < expected.Length && e.Equals(expected[next]))
            {
                next++;
            }
        }

        return next == expected.Length;
    }

    private static Mock<IToolApprover> Approver(ApprovalChoice choice)
    {
        var approver = IToolApprover.Mock();
        approver.RequestAsync(Any<ApprovalRequest>(), Any<CancellationToken>()).Returns(choice);
        return approver;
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

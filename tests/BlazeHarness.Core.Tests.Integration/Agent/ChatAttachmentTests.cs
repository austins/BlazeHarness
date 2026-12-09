using BlazeHarness.Core.Agent;
using BlazeHarness.Core.Attachments;
using BlazeHarness.Core.Chats.Events;
using BlazeHarness.Core.Providers;
using BlazeHarness.Core.Tests.Integration.Attachments;
using BlazeHarness.Core.Tools;
using BlazeHarness.Tests.Shared;
using BlazeHarness.Tests.Shared.Agent;
using BlazeHarness.Tests.Shared.Chats;
using Microsoft.Extensions.AI;

namespace BlazeHarness.Core.Tests.Integration.Agent;

public sealed class ChatAttachmentTests : IDisposable
{
    private static readonly byte[] PngBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

    private readonly TempFolder _temp = new("bh-sessattach-");
    private readonly RecordingChatLog _log = new();
    private readonly ChatAttachments _attachments;

    public ChatAttachmentTests()
    {
        _attachments = new ChatAttachments(_temp.Root);
    }

    public static bool IsWindows => OperatingSystem.IsWindows();

    public void Dispose()
    {
        _temp.Dispose();
    }

    [Fact]
    public async Task SendAsync_WithATextFile_PutsItInTheMessageAndRecordsTheDelivery()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("ok")]);
        using var sut = Create(client);
        var file = await _attachments.SaveAsync("a.txt", "hello file");

        // Act
        await sut.SendAsync("read this", [file], TestTargets.Create());

        // Assert
        var request = client.Requests.Single().Single(m => m.Role == ChatRole.User);
        request.Text.Should().Be("read this\n\nAttached file a.txt:\n```\nhello file\n```");
        sut.Entries[0].Text.Should().Be("read this");
        sut.Entries[0].Attachments.Should().Equal(new SentAttachment(file, AttachmentDelivery.Inline));
        _log.Events.OfType<UserMessageEvent>().Single().Attachments.Should().Equal(new SentAttachment(file, AttachmentDelivery.Inline));
    }

    [Fact]
    public async Task SendAsync_WithOnlyAFile_StillSends()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("ok")]);
        using var sut = Create(client);
        var file = await _attachments.SaveAsync("a.txt", "x");

        // Act
        await sut.SendAsync(string.Empty, [file], TestTargets.Create());

        // Assert
        sut.Entries.Should().HaveCount(2);
        sut.Entries[0].Text.Should().BeEmpty();
    }

    [Fact]
    public async Task SendAsync_WithAnImageForAnImageModel_SendsImageContent()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("a cat")]);
        using var sut = Create(client);
        var file = await _attachments.SaveAsync("cat.png", PngBytes);

        // Act
        await sut.SendAsync("what is it?", [file], TestTargets.Create(input: InputTypes.Text | InputTypes.Image));

        // Assert
        client.Requests.Single().Single(m => m.Role == ChatRole.User).Contents.OfType<DataContent>().Should().ContainSingle();
    }

    [Fact]
    public async Task SendAsync_WithAnImageForATextOnlyModel_SendsANoteInsteadAndKeepsTheHistoryIntact()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("can't see")]);
        using var sut = Create(client);
        var file = await _attachments.SaveAsync("cat.png", PngBytes);

        // Act
        await sut.SendAsync("what is it?", [file], TestTargets.Create());

        // Assert
        var sent = client.Requests.Single().Single(m => m.Role == ChatRole.User);
        sent.Contents.OfType<DataContent>().Should().BeEmpty();
        sent.Text.Should().Contain("this model can't view images");
        sut.GetHistory()[0].Contents.OfType<DataContent>().Should().ContainSingle();
    }

    [Fact]
    public async Task SendAsync_ToolReturnsAnImage_KeepsACopyThatRestoreSendsAgain()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "shot")])
            .Enqueue([ScriptedChatClient.Text("looks right")]);
        using var first = Create(client, ImageTool());
        await first.SendAsync("check", TestTargets.Create(input: InputTypes.Text | InputTypes.Image));
        using var restored = Create(client);

        // Act
        restored.Restore(_log.Events);

        // Assert
        var kept = first.Entries[1].ToolCalls.Single().Images.Should().ContainSingle().Subject;
        _attachments.Find(kept.Id).Should().NotBeNull();
        _log.Events.OfType<ToolResultEvent>().Single().Images.Should().Equal(kept);
        first.GetHistory()[3].Text.Should().Contain($"attachment {kept.Id}");
        client.Requests[1][^1].Contents.OfType<DataContent>().Single().Data.ToArray().Should().Equal(PngBytes);
        var picture = restored.GetHistory()[3];
        picture.Text.Should().Be(first.GetHistory()[3].Text);
        picture.Contents.OfType<DataContent>().Single().Data.ToArray().Should().Equal(PngBytes);
    }

    [Fact]
    public async Task SendAsync_ToolReturnsAnImageForATextOnlyModel_SendsANoteInsteadAndKeepsTheHistoryIntact()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "shot")])
            .Enqueue([ScriptedChatClient.Text("ok")]);
        using var sut = Create(client, ImageTool());

        // Act
        await sut.SendAsync("check", TestTargets.Create());

        // Assert
        var sent = client.Requests[1][^1];
        sent.Contents.OfType<DataContent>().Should().BeEmpty();
        sent.Text.Should().Contain("this model can't view images");
        sut.GetHistory()[3].Contents.OfType<DataContent>().Should().ContainSingle();
    }

    [Fact]
    public async Task SendAsync_TooManyFiles_Throws()
    {
        // Act
        var act = async () =>
        {
            using var client = new ScriptedChatClient([ScriptedChatClient.Text("ok")]);
            using var sut = Create(client);
            var file = await _attachments.SaveAsync("a.txt", "x");
            await sut.SendAsync("x", [.. Enumerable.Repeat(file, ChatAttachments.MaxFilesPerMessage + 1)], TestTargets.Create());
        };

        // Assert
        await act.Should().ThrowAsync<ArgumentException>().WithMessage("*at most*");
    }

    [Fact]
    public async Task SendAsync_FileFromAnotherChat_Throws()
    {
        // Act
        var act = async () =>
        {
            using var client = new ScriptedChatClient([ScriptedChatClient.Text("ok")]);
            using var sut = Create(client);
            await sut.SendAsync("x", [new AttachmentInfo("0123abcd", "x.txt", "text/plain", 1, 1)], TestTargets.Create());
        };

        // Assert
        await act.Should().ThrowAsync<ArgumentException>().WithMessage("*not saved*");
    }

    [Fact]
    public async Task Restore_MessageWithAttachments_RebuildsTheSameHistoryMessage()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("ok")]);
        using var first = Create(client);
        var file = await _attachments.SaveAsync("a.txt", "hello file");
        await first.SendAsync("read this", [file], TestTargets.Create());
        using var restored = Create(client);

        // Act
        restored.Restore(_log.Events);

        // Assert
        restored.Entries[0].Attachments.Should().Equal(first.Entries[0].Attachments);
        restored.GetHistory()[0].Text.Should().Be(first.GetHistory()[0].Text);
    }

    [Fact]
    public async Task EditAsync_KeepsTheAttachmentsOfTheEditedMessage()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("one")]).Enqueue([ScriptedChatClient.Text("two")]);
        using var sut = Create(client);
        var file = await _attachments.SaveAsync("a.txt", "hello file");
        await sut.SendAsync("first", [file], TestTargets.Create());

        // Act
        await sut.EditAsync(sut.Entries[0].Id, "second", TestTargets.Create());

        // Assert
        sut.Entries[0].Attachments.Should().ContainSingle().Which.File.Should().Be(file);
        client.Requests[1].Single(m => m.Role == ChatRole.User).Text.Should().Contain("second").And.Contain("hello file");
        _log.Events.OfType<UserMessageEvent>().Last().Attachments.Should().ContainSingle();
    }

    [Fact]
    public async Task SendAsync_FilesAddUpToMoreThanTheMessageLimit_Throws()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("ok")]);
        using var sut = Create(client);
        var half = new AttachmentInfo("a", "a.txt", "text/plain", (ChatAttachments.MaxMessageBytes / 2) + 1, 1);
        var other = half with { Id = "b", Name = "b.txt" };

        // Act
        var act = async () => await sut.SendAsync("x", [half, other], TestTargets.Create());

        // Assert
        await act.Should().ThrowAsync<ArgumentException>().WithMessage("*at most 50 MB*");
        sut.Entries.Should().BeEmpty();
    }

    [Fact]
    public async Task EditAsync_ToAModelWithASmallerWindow_PlansTheFilesAgainForTheNewModel()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("one")]).Enqueue([ScriptedChatClient.Text("two")]);
        using var sut = Create(client);
        var file = await _attachments.SaveAsync("big.txt", new string('x', 20_000));
        await sut.SendAsync("first", [file], TestTargets.Create("p", "m", contextWindow: 1_000_000));

        // Act
        await sut.EditAsync(sut.Entries[0].Id, "second", TestTargets.Create("p", "m", contextWindow: 8000));

        // Assert
        sut.Entries[0].Attachments.Should().Equal(new SentAttachment(file, AttachmentDelivery.OnDemand));
        client.Requests[1].Single(m => m.Role == ChatRole.User).Text.Should().Contain("read_attachment").And.NotContain("xxxxxxxxxx");
        _log.Events.OfType<UserMessageEvent>().Last().Attachments.Should().Equal(new SentAttachment(file, AttachmentDelivery.OnDemand));
    }

    [Fact(Skip = "Needs a named pipe, which Windows cannot make with mkfifo.", SkipWhen = nameof(IsWindows))]
    public async Task SendAsync_WhileAFileIsBeingRead_DoesNotBlockReadersOfTheChat()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("ok")]);
        using var sut = Create(client);
        var file = await _attachments.SaveAsync("a.txt", "x");
        var path = _attachments.Find(file.Id)!.Path;
        File.Delete(path);
#pragma warning disable IDISP013 // The process is only disposed after the awaits that wait for it.
        using var mkfifo = System.Diagnostics.Process.Start("mkfifo", path);
        await mkfifo.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(TestTimeouts.Default, TestContext.Current.CancellationToken);

        var target = TestTargets.Create();
        var send = Task.Run(() => sut.SendAsync("read", [file], target), TestContext.Current.CancellationToken);

        // Opening the write end only returns once the chat has started reading the file.
        await using var writer = await Task.Run(() => new FileStream(path, FileMode.Open, FileAccess.Write), TestContext.Current.CancellationToken)
            .WaitAsync(TestTimeouts.Default, TestContext.Current.CancellationToken);
#pragma warning restore IDISP013

        // Act
        var status = await Task.Run(() => sut.GetContextStatus(target), TestContext.Current.CancellationToken)
            .WaitAsync(TestTimeouts.Default, TestContext.Current.CancellationToken);
        await writer.DisposeAsync();
        await send.WaitAsync(TestTimeouts.Default, TestContext.Current.CancellationToken);

        // Assert
        status.Should().NotBeNull();
        sut.Entries.Should().HaveCount(2);
    }

    [Fact]
    public async Task Queue_SteerWithAttachment_InjectsFileIntoModelRequestEntryAndLog()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "hold")])
            .Enqueue([ScriptedChatClient.Text("saw file")]);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var hold = HoldTool(started, release);
        using var sut = Create(client, hold);
        var textFile = await _attachments.SaveAsync("note.txt", "steer content");
        var imageFile = await _attachments.SaveAsync("shot.png", PngBytes);
        var turn = sut.SendAsync("start", TestTargets.Create(input: InputTypes.Text | InputTypes.Image));
        await started.Task.Bounded();

        // Act
        var queuedText = sut.Queue("check this", [textFile]);
        var queuedImageOnly = sut.Queue(string.Empty, [imageFile]);
        release.SetResult();
        await turn.Bounded();

        // Assert
        queuedText.Should().BeTrue();
        queuedImageOnly.Should().BeTrue();
        var injectedEntry = sut.Entries.Single(e => e.Origin == UserMessageOrigin.Steer);
        injectedEntry.Text.Should().Be("check this");
        injectedEntry.Attachments.Should().Equal(
            new SentAttachment(textFile, AttachmentDelivery.Inline),
            new SentAttachment(imageFile, AttachmentDelivery.Image));
        var injectedRequest = client.Requests[1][^1];
        injectedRequest.Text.Should().Contain("check this").And.Contain("steer content");
        injectedRequest.Contents.OfType<DataContent>().Should().ContainSingle();
        _log.Events.OfType<UserMessageEvent>().Single(e => e.Origin == UserMessageOrigin.Steer).Attachments.Should().HaveCount(2);
    }

    [Fact]
    public async Task TakeQueued_AfterStopWithQueuedAttachment_ReturnsAttachmentInfo()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "hold")]);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var hold = HoldTool(started, release);
        using var sut = Create(client, hold);
        var file = await _attachments.SaveAsync("a.txt", "keep");
        var turn = sut.SendAsync("start", TestTargets.Create());
        await started.Task.Bounded();
        sut.Queue("waiting", [file]).Should().BeTrue();

        // Act
        sut.Stop();
        await turn.Bounded();
        var returned = sut.TakeQueued();

        // Assert
        returned.Should().ContainSingle();
        returned[0].Text.Should().Be("waiting");
        returned[0].Attachments.Should().Equal(file);
    }

    [Fact]
    public async Task RemoveQueued_StaleIdOfConsumedAttachmentOnlyMessage_KeepsRemainingAttachmentOnlyMessage()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "hold")])
            .Enqueue([ScriptedChatClient.Call("c2", "hold")])
            .Enqueue([ScriptedChatClient.Text("done")])
            .Enqueue([ScriptedChatClient.Text("after")]);
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var hold = Substitute.For<ITool>();
        hold.Name.Returns("hold");
        hold.Description.Returns("hold");
        hold.InputSchema.Returns("""{"type":"object","properties":{}}""");
        hold.IsReadOnly.Returns(true);
        hold.PathArguments.Returns([]);
        hold.Timeout.Returns(TimeSpan.FromSeconds(10));
        hold.Summarize(Arg.Any<System.Text.Json.JsonElement>()).Returns("hold");
        hold.ExecuteAsync(Arg.Any<ToolArguments>(), Arg.Any<ToolContext>(), Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                if (Interlocked.Increment(ref calls) == 1)
                {
                    firstStarted.SetResult();
                    await firstRelease.Task.WaitAsync(TestTimeouts.Default, call.ArgAt<CancellationToken>(2));
                }
                else
                {
                    secondStarted.SetResult();
                    await secondRelease.Task.WaitAsync(TestTimeouts.Default, call.ArgAt<CancellationToken>(2));
                }

                return ToolResult.Ok("ok");
            });
        using var sut = Create(client, hold);
        var firstFile = await _attachments.SaveAsync("a.txt", "first");
        var secondFile = await _attachments.SaveAsync("b.txt", "second");
        var turn = sut.SendAsync("start", TestTargets.Create());
        await firstStarted.Task.Bounded();
        sut.Queue(string.Empty, [firstFile], QueueMode.Steer).Should().BeTrue();
        sut.Queue(string.Empty, [secondFile], QueueMode.AfterReply).Should().BeTrue();
        var staleId = sut.GetQueued()[0].Id;

        // Act
        firstRelease.SetResult();
        await secondStarted.Task.Bounded();
        var removed = sut.RemoveQueued(staleId);
        var remaining = sut.GetQueued();
        secondRelease.SetResult();
        await turn.Bounded();

        // Assert
        removed.Should().BeFalse();
        remaining.Should().ContainSingle();
        remaining[0].Attachments.Should().Equal(secondFile);
    }

    private static ITool HoldTool(TaskCompletionSource started, TaskCompletionSource release)
    {
        var tool = Substitute.For<ITool>();
        tool.Name.Returns("hold");
        tool.Description.Returns("Holds.");
        tool.InputSchema.Returns("""{"type":"object","properties":{}}""");
        tool.IsReadOnly.Returns(true);
        tool.PathArguments.Returns([]);
        tool.Timeout.Returns(TimeSpan.FromSeconds(10));
        tool.Summarize(Arg.Any<System.Text.Json.JsonElement>()).Returns("hold");
        tool.ExecuteAsync(Arg.Any<ToolArguments>(), Arg.Any<ToolContext>(), Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                started.TrySetResult();
                await release.Task.WaitAsync(TestTimeouts.Default, call.ArgAt<CancellationToken>(2));
                return ToolResult.Ok("done");
            });
        return tool;
    }

    private static ITool ImageTool()
    {
        var tool = Substitute.For<ITool>();
        tool.Name.Returns("shot");
        tool.Description.Returns("Takes a picture.");
        tool.InputSchema.Returns("""{"type":"object","properties":{}}""");
        tool.IsReadOnly.Returns(true);
        tool.PathArguments.Returns([]);
        tool.Timeout.Returns(TestTimeouts.Default);
        tool.Summarize(default).ReturnsForAnyArgs("shot");
        tool.ExecuteAsync(default!, default!, default).ReturnsForAnyArgs(ToolResult.WithImage("saved", new DataContent(PngBytes, "image/png")));
        return tool;
    }

    private Chat Create(ScriptedChatClient client, params ITool[] tools)
    {
        return new Chat((_, _) => Task.FromResult<IChatClient>(client), TimeProvider.System, _log)
        {
            Attachments = _attachments,
            Tools = tools.Length == 0 ? null : new ToolSet(tools, new ToolContext(_temp.Root), TimeProvider.System),
        };
    }
}

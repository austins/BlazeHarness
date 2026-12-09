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

internal sealed class ChatAttachmentTests : IDisposable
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

    [Test]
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
        await Assert.That(request.Text).IsEqualTo("read this\n\nAttached file a.txt:\n```\nhello file\n```");
        await Assert.That(sut.Entries[0].Text).IsEqualTo("read this");
        await Assert.That(sut.Entries[0].Attachments).IsEquivalentTo(new[] { new SentAttachment(file, AttachmentDelivery.Inline) }, CollectionOrdering.Matching);
        await Assert.That(_log.Events.OfType<UserMessageEvent>().Single().Attachments).IsEquivalentTo(new[] { new SentAttachment(file, AttachmentDelivery.Inline) }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task SendAsync_WithOnlyAFile_StillSends()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("ok")]);
        using var sut = Create(client);
        var file = await _attachments.SaveAsync("a.txt", "x");

        // Act
        await sut.SendAsync(string.Empty, [file], TestTargets.Create());

        // Assert
        await Assert.That(sut.Entries).Count().IsEqualTo(2);
        await Assert.That(sut.Entries[0].Text).IsEmpty();
    }

    [Test]
    public async Task SendAsync_WithAnImageForAnImageModel_SendsImageContent()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("a cat")]);
        using var sut = Create(client);
        var file = await _attachments.SaveAsync("cat.png", PngBytes);

        // Act
        await sut.SendAsync("what is it?", [file], TestTargets.Create(input: InputTypes.Text | InputTypes.Image));

        // Assert
        await Assert.That(client.Requests.Single().Single(m => m.Role == ChatRole.User).Contents.OfType<DataContent>()).HasSingleItem();
    }

    [Test]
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
        await Assert.That(sent.Contents.OfType<DataContent>()).IsEmpty();
        await Assert.That(sent.Text).Contains("this model can't view images");
        await Assert.That(sut.GetHistory()[0].Contents.OfType<DataContent>()).HasSingleItem();
    }

    [Test]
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
        var kept = await Assert.That(first.Entries[1].ToolCalls.Single().Images).HasSingleItem();
        await Assert.That(_attachments.Find(kept.Id)).IsNotNull();
        await Assert.That(_log.Events.OfType<ToolResultEvent>().Single().Images).IsEquivalentTo(new[] { kept }, CollectionOrdering.Matching);
        await Assert.That(first.GetHistory()[3].Text).Contains($"attachment {kept.Id}");
        await Assert.That(client.Requests[1][^1].Contents.OfType<DataContent>().Single().Data.ToArray()).IsEquivalentTo(PngBytes, CollectionOrdering.Matching);
        var picture = restored.GetHistory()[3];
        await Assert.That(picture.Text).IsEqualTo(first.GetHistory()[3].Text);
        await Assert.That(picture.Contents.OfType<DataContent>().Single().Data.ToArray()).IsEquivalentTo(PngBytes, CollectionOrdering.Matching);
    }

    [Test]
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
        await Assert.That(sent.Contents.OfType<DataContent>()).IsEmpty();
        await Assert.That(sent.Text).Contains("this model can't view images");
        await Assert.That(sut.GetHistory()[3].Contents.OfType<DataContent>()).HasSingleItem();
    }

    [Test]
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
        var error = await Assert.That(act).Throws<ArgumentException>();
        await Assert.That(error!.Message).Contains("at most", StringComparison.Ordinal);
    }

    [Test]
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
        var error = await Assert.That(act).Throws<ArgumentException>();
        await Assert.That(error!.Message).Contains("not saved", StringComparison.Ordinal);
    }

    [Test]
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
        await Assert.That(restored.Entries[0].Attachments).IsEquivalentTo(first.Entries[0].Attachments, CollectionOrdering.Matching);
        await Assert.That(restored.GetHistory()[0].Text).IsEqualTo(first.GetHistory()[0].Text);
    }

    [Test]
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
        var attachment = await Assert.That(sut.Entries[0].Attachments).HasSingleItem();
        await Assert.That(attachment.File).IsEqualTo(file);
        await Assert.That(client.Requests[1].Single(m => m.Role == ChatRole.User).Text).Contains("second");
        await Assert.That(client.Requests[1].Single(m => m.Role == ChatRole.User).Text).Contains("hello file");
        await Assert.That(_log.Events.OfType<UserMessageEvent>().Last().Attachments).HasSingleItem();
    }

    [Test]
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
        var error = await Assert.That(act).Throws<ArgumentException>();
        await Assert.That(error!.Message).Contains("at most 50 MB", StringComparison.Ordinal);
        await Assert.That(sut.Entries).IsEmpty();
    }

    [Test]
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
        await Assert.That(sut.Entries[0].Attachments).IsEquivalentTo(new[] { new SentAttachment(file, AttachmentDelivery.OnDemand) }, CollectionOrdering.Matching);
        var sent = client.Requests[1].Single(m => m.Role == ChatRole.User).Text;
        await Assert.That(sent).Contains("read_attachment");
        await Assert.That(sent).DoesNotContain("xxxxxxxxxx");
        await Assert.That(_log.Events.OfType<UserMessageEvent>().Last().Attachments).IsEquivalentTo(new[] { new SentAttachment(file, AttachmentDelivery.OnDemand) }, CollectionOrdering.Matching);
    }

    [Test]
    [SkipWhen("Needs a named pipe, which Windows cannot make with mkfifo.", nameof(IsWindows))]
    public async Task SendAsync_WhileAFileIsBeingRead_DoesNotBlockReadersOfTheChat(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("ok")]);
        using var sut = Create(client);
        var file = await _attachments.SaveAsync("a.txt", "x");
        var path = _attachments.Find(file.Id)!.Path;
        File.Delete(path);
#pragma warning disable IDISP013 // The process is only disposed after the awaits that wait for it.
        using var mkfifo = System.Diagnostics.Process.Start("/usr/bin/mkfifo", path);
        await mkfifo.WaitForExitAsync(cancellationToken).WaitAsync(TestTimeouts.Default, cancellationToken);

        var target = TestTargets.Create();
        var send = Task.Run(() => sut.SendAsync("read", [file], target), cancellationToken);

        // Opening the write end only returns once the chat has started reading the file.
        await using var writer = await Task.Run(() => new FileStream(path, FileMode.Open, FileAccess.Write), cancellationToken)
            .WaitAsync(TestTimeouts.Default, cancellationToken);
#pragma warning restore IDISP013

        // Act
        var status = await Task.Run(() => sut.GetContextStatus(target), cancellationToken)
            .WaitAsync(TestTimeouts.Default, cancellationToken);
        await writer.DisposeAsync();
        await send.WaitAsync(TestTimeouts.Default, cancellationToken);

        // Assert
        await Assert.That(status).IsNotNull();
        await Assert.That(sut.Entries).Count().IsEqualTo(2);
    }

    [Test]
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
        await Assert.That(queuedText).IsTrue();
        await Assert.That(queuedImageOnly).IsTrue();
        var injectedEntry = sut.Entries.Single(e => e.Origin == UserMessageOrigin.Steer);
        await Assert.That(injectedEntry.Text).IsEqualTo("check this");
        await Assert.That(injectedEntry.Attachments).IsEquivalentTo(
            new[]
            {
                new SentAttachment(textFile, AttachmentDelivery.Inline),
                new SentAttachment(imageFile, AttachmentDelivery.Image),
            },
            CollectionOrdering.Matching);
        var injectedRequest = client.Requests[1][^1];
        await Assert.That(injectedRequest.Text).Contains("check this");
        await Assert.That(injectedRequest.Text).Contains("steer content");
        await Assert.That(injectedRequest.Contents.OfType<DataContent>()).HasSingleItem();
        await Assert.That(_log.Events.OfType<UserMessageEvent>().Single(e => e.Origin == UserMessageOrigin.Steer).Attachments).Count().IsEqualTo(2);
    }

    [Test]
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
        await Assert.That(sut.Queue("waiting", [file])).IsTrue();

        // Act
        sut.Stop();
        await turn.Bounded();
        var returned = sut.TakeQueued();

        // Assert
        await Assert.That(returned).HasSingleItem();
        await Assert.That(returned[0].Text).IsEqualTo("waiting");
        await Assert.That(returned[0].Attachments).IsEquivalentTo(new[] { file }, CollectionOrdering.Matching);
    }

    [Test]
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
        var hold = ITool.Mock();
        hold.Name.Returns("hold");
        hold.Description.Returns("hold");
        hold.InputSchema.Returns("""{"type":"object","properties":{}}""");
        hold.IsReadOnly.Returns(true);
        hold.PathArguments.Returns([]);
        hold.Timeout.Returns(TimeSpan.FromSeconds(10));
        hold.Summarize(Any<System.Text.Json.JsonElement>()).Returns("hold");
        hold.ExecuteAsync(Any<ToolArguments>(), Any<ToolContext>(), Any<CancellationToken>())
            .Returns(async (ToolArguments _, ToolContext _, CancellationToken ct) =>
            {
                if (Interlocked.Increment(ref calls) == 1)
                {
                    firstStarted.SetResult();
                    await firstRelease.Task.WaitAsync(TestTimeouts.Default, ct);
                }
                else
                {
                    secondStarted.SetResult();
                    await secondRelease.Task.WaitAsync(TestTimeouts.Default, ct);
                }

                return ToolResult.Ok("ok");
            });
        using var sut = Create(client, hold.Object);
        var firstFile = await _attachments.SaveAsync("a.txt", "first");
        var secondFile = await _attachments.SaveAsync("b.txt", "second");
        var turn = sut.SendAsync("start", TestTargets.Create());
        await firstStarted.Task.Bounded();
        await Assert.That(sut.Queue(string.Empty, [firstFile], QueueMode.Steer)).IsTrue();
        await Assert.That(sut.Queue(string.Empty, [secondFile], QueueMode.AfterReply)).IsTrue();
        var staleId = sut.GetQueued()[0].Id;

        // Act
        firstRelease.SetResult();
        await secondStarted.Task.Bounded();
        var removed = sut.RemoveQueued(staleId);
        var remaining = sut.GetQueued();
        secondRelease.SetResult();
        await turn.Bounded();

        // Assert
        await Assert.That(removed).IsFalse();
        await Assert.That(remaining).HasSingleItem();
        await Assert.That(remaining[0].Attachments).IsEquivalentTo(new[] { secondFile }, CollectionOrdering.Matching);
    }

    private static ITool HoldTool(TaskCompletionSource started, TaskCompletionSource release)
    {
        var tool = ITool.Mock();
        tool.Name.Returns("hold");
        tool.Description.Returns("Holds.");
        tool.InputSchema.Returns("""{"type":"object","properties":{}}""");
        tool.IsReadOnly.Returns(true);
        tool.PathArguments.Returns([]);
        tool.Timeout.Returns(TimeSpan.FromSeconds(10));
        tool.Summarize(Any<System.Text.Json.JsonElement>()).Returns("hold");
        tool.ExecuteAsync(Any<ToolArguments>(), Any<ToolContext>(), Any<CancellationToken>())
            .Returns(async (ToolArguments _, ToolContext _, CancellationToken ct) =>
            {
                started.TrySetResult();
                await release.Task.WaitAsync(TestTimeouts.Default, ct);
                return ToolResult.Ok("done");
            });
        return tool.Object;
    }

    private static ITool ImageTool()
    {
        var tool = ITool.Mock();
        tool.Name.Returns("shot");
        tool.Description.Returns("Takes a picture.");
        tool.InputSchema.Returns("""{"type":"object","properties":{}}""");
        tool.IsReadOnly.Returns(true);
        tool.PathArguments.Returns([]);
        tool.Timeout.Returns(TestTimeouts.Default);
        tool.Summarize(Any<System.Text.Json.JsonElement>()).Returns("shot");
        tool.ExecuteAsync(Any<ToolArguments>(), Any<ToolContext>(), Any<CancellationToken>()).Returns(ToolResult.WithImage("saved", new DataContent(PngBytes, "image/png")));
        return tool.Object;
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

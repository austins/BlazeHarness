#pragma warning disable IDISP001 // The fixture disposes every service it creates.
using BlazeHarness.Core.Agent;
using BlazeHarness.Core.Chats.Events;
using BlazeHarness.Core.Chats.Titles;
using BlazeHarness.Core.Config;
using BlazeHarness.Core.Permissions;
using BlazeHarness.Tests.Shared;
using BlazeHarness.Tests.Shared.Agent;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using ChatService = BlazeHarness.Core.Chats.ChatService;
using ChatStore = BlazeHarness.Core.Chats.ChatStore;

namespace BlazeHarness.Core.Tests.Integration.Chats;

internal sealed class ChatServiceTests : IDisposable
{
    private static readonly string[] EditedEntries = ["better question", "two"];

    private readonly TempFolder _temp = new("bh-service-");
    private readonly AppPaths _paths;
    private readonly List<IDisposable> _disposables = [];

    public ChatServiceTests()
    {
        _paths = new AppPaths(Path.Combine(_temp.Root, "app"), _temp.Root);
    }

    public void Dispose()
    {
        foreach (var d in _disposables)
        {
            d.Dispose();
        }

        _temp.Dispose();
    }

    [Test]
    public async Task SendAsync_SavesTheConversationAndRemembersTheTarget(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("Hello")]);
        var sut = Create(client);
        var info = await sut.CreateAsync(cancellationToken: cancellationToken);

        // Act
        await sut.SendAsync(info.Id, "  What is\n the weather?  ", TestTargets.Create("p1", "fast"), cancellationToken: cancellationToken);

        // Assert
        var saved = sut.Store.Find(info.Id)!;
        await Assert.That(saved.Title).IsEqualTo("What is the weather?");
        await Assert.That(saved.TitleSource).IsEqualTo(TitleSource.Placeholder);
        await Assert.That(saved.ProviderId).IsEqualTo("p1");
        await Assert.That(saved.ModelId).IsEqualTo("fast");
        await Assert.That(await sut.Store.GetLog(info.Id).ReadAsync(cancellationToken)).Count().IsEqualTo(4);
    }

    [Test]
    public async Task SendAsync_LongFirstMessage_GetsAShortPlaceholderTitle(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("ok")]);
        var sut = Create(client);
        var info = await sut.CreateAsync(cancellationToken: cancellationToken);

        // Act
        await sut.SendAsync(info.Id, new string('a', 200), TestTargets.Create("p1", "fast"), cancellationToken: cancellationToken);

        // Assert
        await Assert.That(sut.Store.Find(info.Id)!.Title).Length().IsEqualTo(49);
        await Assert.That(sut.Store.Find(info.Id)!.Title).EndsWith("…");
    }

    [Test]
    public async Task OpenAsync_AfterARestart_RestoresTheConversation(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("Hello")]);
        var first = Create(client);
        var info = await first.CreateAsync(cancellationToken: cancellationToken);
        await first.SendAsync(info.Id, "hi", TestTargets.Create("p1", "fast"), cancellationToken: cancellationToken);

        // Act
        var second = Create(client);
        var chat = await second.OpenAsync(info.Id, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(chat).IsNotNull();
        await Assert.That(chat.Entries.Select(e => (e.Role, e.Text))).IsEquivalentTo(new[] { (ChatRole.User, "hi"), (ChatRole.Assistant, "Hello") }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task SetPermissionsAsync_ChangedSettings_AreSavedLoggedAndRestored(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient();
        var first = Create(client);
        var info = await first.CreateAsync(cancellationToken: cancellationToken);
        var settings = new PermissionSettings(AccessLevel.ReadOnly, ApprovalMode.AutoApprove);

        // Act
        await first.SetPermissionsAsync(info.Id, settings, cancellationToken: cancellationToken);
        var second = Create(client);
        var chat = await second.OpenAsync(info.Id, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(first.Store.Find(info.Id)!.Permissions).IsEqualTo(settings);
        await Assert.That(chat!.Permissions.Settings).IsEqualTo(settings);
        var changed = await Assert.That(await first.Store.GetLog(info.Id).ReadAsync(cancellationToken)).HasSingleItem();
        await Assert.That(changed).IsTypeOf<PermissionsChangedEvent>();
        await Assert.That(((PermissionsChangedEvent)changed).Access).IsEqualTo(AccessLevel.ReadOnly);
    }

    [Test]
    public async Task SetPermissionsAsync_BackToDefaults_ClearsTheSavedChoice(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient();
        var sut = Create(client);
        var info = await sut.CreateAsync(cancellationToken: cancellationToken);
        await sut.SetPermissionsAsync(info.Id, new PermissionSettings(AccessLevel.Unrestricted, ApprovalMode.NeverAsk), cancellationToken: cancellationToken);

        // Act
        await sut.SetPermissionsAsync(info.Id, PermissionSettings.Default, cancellationToken: cancellationToken);

        // Assert
        var saved = sut.Store.Find(info.Id)!;
        await Assert.That(saved.Access).IsNull();
        await Assert.That(saved.Approvals).IsNull();
    }

    [Test]
    public async Task OpenAsync_NewChat_ProtectsTheAppFolderExceptItsOwn(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient();
        var sut = Create(client);
        var info = await sut.CreateAsync(cancellationToken: cancellationToken);

        // Act
        var chat = await sut.OpenAsync(info.Id, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(chat!.Permissions.Sensitive().IsProtected(_paths.ConfigFile)).IsTrue();
        await Assert.That(chat.Permissions.Sensitive().IsProtected(Path.Combine(_paths.ChatDirectory(info.Id), "outputs", "a.txt"))).IsFalse();
        var folder = await Assert.That(chat.Permissions.ReadableFolders()).HasSingleItem();
        await Assert.That(folder).IsEqualTo(chat.Attachments!.Directory);
    }

    [Test]
    public async Task OpenAsync_UnknownChat_ReturnsNull(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient();
        var sut = Create(client);

        // Act
        var chat = await sut.OpenAsync("missing", cancellationToken: cancellationToken);

        // Assert
        await Assert.That(chat).IsNull();
    }

    [Test]
    public async Task OpenAsync_CancelledCaller_DoesNotOpenAndAllowsRetry(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient();
        var sut = Create(client);
        var info = await sut.Store.CreateAsync(cancellationToken: cancellationToken);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        // Act
        Func<Task> open = async () => { await sut.OpenAsync(info.Id, cancellation.Token).Bounded(); };

        // Assert
        await Assert.That(open).Throws<OperationCanceledException>();
        await Assert.That(await sut.OpenAsync(info.Id, cancellationToken).Bounded()).IsNotNull();
    }

    [Test]
    [Arguments("permissions")]
    [Arguments("mcp")]
    [Arguments("skill")]
    [Arguments("delete")]
    [Arguments("send")]
    [Arguments("edit")]
    [Arguments("retry")]
    [Arguments("compact")]
    [Arguments("refresh")]
    public async Task ChatOperation_CancelledCaller_LeavesChatUnchanged(string operation, CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient();
        var sut = Create(client);
        var info = await sut.CreateAsync(cancellationToken: cancellationToken);
        var chat = await sut.OpenAsync(info.Id, cancellationToken);
        var target = TestTargets.Create();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var token = cancellation.Token;
        Func<Task> act = operation switch
        {
            "permissions" => async () => { await sut.SetPermissionsAsync(info.Id, new PermissionSettings(AccessLevel.Unrestricted, ApprovalMode.NeverAsk), token); },
            "mcp" => async () => { await sut.SetMcpServerAsync(info.Id, "server", true, token); },
            "skill" => async () => { await sut.SetSkillAsync(info.Id, "skill", false, token); },
            "delete" => async () => { await sut.DeleteAsync(info.Id, cancellationToken: token); },
            "send" => async () => { await sut.SendAsync(info.Id, "hello", target, token); },
            "edit" => async () => { await sut.EditAsync(info.Id, Guid.NewGuid(), "hello", target, token); },
            "retry" => async () => { await sut.RetryAsync(info.Id, target, token); },
            "compact" => async () => { await sut.CompactAsync(info.Id, target, token); },
            "refresh" => async () => { await sut.RefreshProjectsAsync(token); },
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };

        // Act / Assert
        await Assert.That(act).Throws<OperationCanceledException>();
        await Assert.That(sut.Store.Find(info.Id)).IsEqualTo(info);
        await Assert.That(chat).IsNotNull();
        await Assert.That(chat!.Entries).IsEmpty();
        await Assert.That(chat.Permissions.Settings).IsEqualTo(info.Permissions);
    }

    [Test]
    public async Task SetPermissionsAsync_CallerCancelsAfterChangeBegins_CompletesBothSaves(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient();
        var sut = Create(client);
        var info = await sut.CreateAsync(cancellationToken: cancellationToken);
        var chat = await sut.OpenAsync(info.Id, cancellationToken);
        using var cancellation = new CancellationTokenSource();
        chat!.Changed += (_, _) => cancellation.Cancel();
        var settings = new PermissionSettings(AccessLevel.Unrestricted, ApprovalMode.NeverAsk);

        // Act
        await sut.SetPermissionsAsync(info.Id, settings, cancellation.Token).Bounded();

        // Assert
        await Assert.That(cancellation.IsCancellationRequested).IsTrue();
        await Assert.That(chat.Permissions.Settings).IsEqualTo(settings);
        await Assert.That(sut.Store.Find(info.Id)!.Permissions).IsEqualTo(settings);
        var changed = await Assert.That((await sut.Store.GetLog(info.Id).ReadAsync(cancellationToken)).OfType<PermissionsChangedEvent>()).HasSingleItem();
        await Assert.That(changed).IsNotNull();
    }

    [Test]
    public async Task SendAsync_CallerCancelsAfterReplyStarts_ReplyCompletes(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new GatedChatClient();
        var sut = Create(client);
        var info = await sut.CreateAsync(cancellationToken: cancellationToken);
        using var cancellation = new CancellationTokenSource();

        // Act
        var send = sut.SendAsync(info.Id, "hello", TestTargets.Create(), cancellation.Token);
        await client.Started.Bounded();
        await cancellation.CancelAsync();
        client.Release();
        await send.Bounded();

        // Assert
        var chat = await sut.OpenAsync(info.Id, cancellationToken);
        await Assert.That(chat!.Entries[^1].Text).IsEqualTo("Hello");
        await Assert.That(chat.Entries[^1].Status).IsEqualTo(EntryStatus.Done);
    }

    [Test]
    public async Task OpenAsync_LogReadFails_PropagatesErrorAndAllowsRetry(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient();
        var sut = Create(client);
        var info = await sut.Store.CreateAsync(cancellationToken: cancellationToken);
        var path = Path.Combine(_paths.ChatDirectory(info.Id), "messages.jsonl");
        var messageId = Guid.NewGuid();
        await sut.Store.GetLog(info.Id).AppendAsync([new UserMessageEvent(DateTimeOffset.UnixEpoch, messageId, "hello")], cancellationToken);
        Func<Task> open = async () => { await sut.OpenAsync(info.Id, cancellationToken).Bounded(); };

        // Act
        await using (var locked = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await Assert.That(open).Throws<IOException>();
        }

        var chat = await sut.OpenAsync(info.Id, cancellationToken: cancellationToken).Bounded();

        // Assert
        await Assert.That(chat).IsNotNull();
        var single = await Assert.That(chat!.Entries).HasSingleItem();
        await Assert.That(single.Id).IsEqualTo(messageId);
        await Assert.That(await sut.OpenAsync(info.Id, cancellationToken: cancellationToken).Bounded()).IsSameReferenceAs(chat);
    }

    [Test]
    public async Task OpenAsync_Twice_ReturnsTheSameLiveChat(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient();
        var sut = Create(client);
        var info = await sut.CreateAsync(cancellationToken: cancellationToken);

        // Act
        var a = await sut.OpenAsync(info.Id, cancellationToken: cancellationToken);
        var b = await sut.OpenAsync(info.Id, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(b).IsSameReferenceAs(a);
    }

    [Test]
    public async Task OpenAsync_ReplyCutOffByARestart_IsInterruptedAndCanBeRetried(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient();
        var first = Create(client);
        var info = await first.CreateAsync(cancellationToken: cancellationToken);
        var user = Guid.NewGuid();
        var reply = Guid.NewGuid();
        await first.Store.GetLog(info.Id).AppendAsync(
        [
            new UserMessageEvent(DateTimeOffset.UnixEpoch, user, "hi"),
            new AssistantStartEvent(DateTimeOffset.UnixEpoch, reply, "P1 · fast"),
            new AssistantDeltaEvent(DateTimeOffset.UnixEpoch, reply, "half", string.Empty),
        ],
        cancellationToken);

        // Act
        var chat = await Create(client).OpenAsync(info.Id, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(chat).IsNotNull();
        await Assert.That(chat!.Entries[1].Status).IsEqualTo(EntryStatus.Interrupted);
        await Assert.That(chat.Entries[1].Text).IsEqualTo("half");
        await Assert.That(chat.CanRetry).IsTrue();
    }

    [Test]
    public async Task SendAsync_WithNoPageAttached_FinishesAndIsSavedForLater(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new GatedChatClient();
        var sut = Create(client);
        var info = await sut.CreateAsync(cancellationToken: cancellationToken);

        // Act
        var turn = sut.SendAsync(info.Id, "hi", TestTargets.Create("p1", "fast"), cancellationToken: cancellationToken);
        await client.Started.WaitAsync(TestTimeouts.Default, cancellationToken);
        client.Release();
        await turn.Bounded();

        // Assert
        var reopened = await Create(client).OpenAsync(info.Id, cancellationToken: cancellationToken);
        await Assert.That(reopened).IsNotNull();
        await Assert.That(reopened!.Entries[1].Text).IsEqualTo("Hello");
        await Assert.That(reopened.Entries[1].Status).IsEqualTo(EntryStatus.Done);
    }

    [Test]
    public async Task OpenAsync_WhileAReplyStreams_AttachesAndFollowsTheLiveReply(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new GatedChatClient();
        var sut = Create(client);
        var info = await sut.CreateAsync(cancellationToken: cancellationToken);
        var turn = sut.SendAsync(info.Id, "hi", TestTargets.Create("p1", "fast"), cancellationToken: cancellationToken);
        await client.Started.WaitAsync(TestTimeouts.Default, cancellationToken);

        // Act
        var secondTab = await sut.OpenAsync(info.Id, cancellationToken: cancellationToken);
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        secondTab!.Changed += (_, _) =>
        {
            if (!secondTab.IsRunning)
            {
                finished.TrySetResult();
            }
        };
        var seenWhileRunning = (secondTab.IsRunning, secondTab.Entries[1].Text);
        client.Release();
        await finished.Task.WaitAsync(TestTimeouts.Default, cancellationToken);
        await turn.Bounded();

        // Assert
        await Assert.That(seenWhileRunning).IsEqualTo((true, "Hel"));
        await Assert.That(secondTab.Entries[1].Text).IsEqualTo("Hello");
        await Assert.That(sut.IsRunning(info.Id)).IsFalse();
    }

    [Test]
    public async Task DeleteAsync_WhileRunning_RefusesAndKeepsTheChat(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new GatedChatClient();
        var sut = Create(client);
        var info = await sut.CreateAsync(cancellationToken: cancellationToken);
        var turn = sut.SendAsync(info.Id, "hi", TestTargets.Create("p1", "fast"), cancellationToken: cancellationToken);
        await client.Started.WaitAsync(TestTimeouts.Default, cancellationToken);

        // Act
        var deleted = await sut.DeleteAsync(info.Id, cancellationToken: cancellationToken);
        client.Release();
        await turn.Bounded();

        // Assert
        await Assert.That(deleted).IsFalse();
        await Assert.That(sut.Store.Find(info.Id)).IsNotNull();
    }

    [Test]
    public async Task EditAsync_FirstMessage_UpdatesAPlaceholderTitleAndSurvivesARestart(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("one")]).Enqueue([ScriptedChatClient.Text("two")]);
        var sut = Create(client);
        var info = await sut.CreateAsync(cancellationToken: cancellationToken);
        await sut.SendAsync(info.Id, "first draft", TestTargets.Create("p1", "fast"), cancellationToken: cancellationToken);
        var entryId = (await sut.OpenAsync(info.Id, cancellationToken: cancellationToken))!.Entries[0].Id;

        // Act
        await sut.EditAsync(info.Id, entryId, "better question", TestTargets.Create("p1", "fast"), cancellationToken: cancellationToken);

        // Assert
        await Assert.That(sut.Store.Find(info.Id)!.Title).IsEqualTo("better question");
        var reopened = await Create(client).OpenAsync(info.Id, cancellationToken: cancellationToken);
        await Assert.That(reopened!.Entries.Select(e => e.Text)).IsEquivalentTo(EditedEntries, CollectionOrdering.Matching);
    }

    [Test]
    public async Task EditAsync_LaterMessage_KeepsTheTitle(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("one")])
            .Enqueue([ScriptedChatClient.Text("two")])
            .Enqueue([ScriptedChatClient.Text("three")]);
        var sut = Create(client);
        var info = await sut.CreateAsync(cancellationToken: cancellationToken);
        await sut.SendAsync(info.Id, "topic", TestTargets.Create("p1", "fast"), cancellationToken: cancellationToken);
        await sut.SendAsync(info.Id, "follow up", TestTargets.Create("p1", "fast"), cancellationToken: cancellationToken);
        var entryId = (await sut.OpenAsync(info.Id, cancellationToken: cancellationToken))!.Entries[2].Id;

        // Act
        await sut.EditAsync(info.Id, entryId, "other follow up", TestTargets.Create("p1", "fast"), cancellationToken: cancellationToken);

        // Assert
        await Assert.That(sut.Store.Find(info.Id)!.Title).IsEqualTo("topic");
    }

    [Test]
    public async Task EditAsync_WhileRunning_DoesNothing(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new GatedChatClient();
        var sut = Create(client);
        var info = await sut.CreateAsync(cancellationToken: cancellationToken);
        var turn = sut.SendAsync(info.Id, "hi", TestTargets.Create("p1", "fast"), cancellationToken: cancellationToken);
        await client.Started.WaitAsync(TestTimeouts.Default, cancellationToken);
        var chat = (await sut.OpenAsync(info.Id, cancellationToken: cancellationToken))!;

        // Act
        await sut.EditAsync(info.Id, chat.Entries[0].Id, "changed", TestTargets.Create("p1", "fast"), cancellationToken: cancellationToken);
        client.Release();
        await turn.Bounded();

        // Assert
        await Assert.That(chat.Entries[0].Text).IsEqualTo("hi");
    }

    [Test]
    public async Task DeleteAsync_WhenIdle_RemovesTheChatFromDisk(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("ok")]);
        var sut = Create(client);
        var info = await sut.CreateAsync(cancellationToken: cancellationToken);
        await sut.SendAsync(info.Id, "hi", TestTargets.Create("p1", "fast"), cancellationToken: cancellationToken);

        // Act
        var deleted = await sut.DeleteAsync(info.Id, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(deleted).IsTrue();
        await Assert.That(await sut.OpenAsync(info.Id, cancellationToken: cancellationToken)).IsNull();
        await Assert.That(Directory.GetDirectories(_paths.ChatsDirectory)).IsEmpty();
    }

    [Test]
    public async Task SendAsync_OnAChatThatWasDeleted_DoesNotStartAReply(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("ok")]);
        var sut = Create(client);
        var info = await sut.CreateAsync(cancellationToken: cancellationToken);
        var chat = (await sut.OpenAsync(info.Id, cancellationToken: cancellationToken))!;
        await sut.DeleteAsync(info.Id, cancellationToken: cancellationToken);

        // Act
        await chat.SendAsync("late", [], TestTargets.Create("p1", "fast"));

        // Assert
        await Assert.That(client.Requests).IsEmpty();
        await Assert.That(chat.Entries).IsEmpty();
    }

    [Test]
    public async Task SendAsync_OnADisposedChat_DoesNotStartAReply(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("ok")]);
        var sut = Create(client);
        var info = await sut.CreateAsync(cancellationToken: cancellationToken);
        var chat = (await sut.OpenAsync(info.Id, cancellationToken: cancellationToken))!;
#pragma warning disable IDISP016, IDISP017 // Disposing explicitly is the act under test, and the service disposes the chat again at the end.
        chat.Dispose();

        // Act
        await chat.SendAsync("late", [], TestTargets.Create("p1", "fast"));

        // Assert
        await Assert.That(client.Requests).IsEmpty();
        await Assert.That(chat.Entries).IsEmpty();
#pragma warning restore IDISP016, IDISP017
    }

    [Test]
    public async Task ActivityChanged_ReplyStartsAndEnds_IsRaisedForBoth(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new GatedChatClient();
        var sut = Create(client);
        var info = await sut.CreateAsync(cancellationToken: cancellationToken);
        var seen = new List<bool>();
        sut.ActivityChanged += (_, _) =>
        {
            lock (seen)
            {
                seen.Add(sut.IsRunning(info.Id));
            }
        };

        // Act
        var turn = sut.SendAsync(info.Id, "hi", TestTargets.Create("p1", "fast"), cancellationToken: cancellationToken);
        await client.Started.WaitAsync(TestTimeouts.Default, cancellationToken);
        client.Release();
        await turn.Bounded();

        // Assert
        bool[] snapshot;
        lock (seen)
        {
            snapshot = seen.ToArray();
        }

        await Assert.That(snapshot).Contains(true);

        await Assert.That(sut.IsRunning(info.Id)).IsFalse();
    }

    [Test]
    public async Task SendAsync_WithATitleGenerator_ReplacesThePlaceholderAfterTheFirstExchange(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("Hello")]);
        var titles = ITitleGenerator.Mock();
        titles.GenerateAsync(Any<ChatTarget>(), Any<string>(), Any<string>(), Any<CancellationToken>()).Returns("Greeting");
        var sut = Create(client, titles.Object);
        var info = await sut.CreateAsync(cancellationToken: cancellationToken);

        // Act
        await sut.SendAsync(info.Id, "hi there", TestTargets.Create("p1", "fast"), cancellationToken: cancellationToken);
        await sut.PendingTitleAsync(info.Id);

        // Assert
        var saved = sut.Store.Find(info.Id)!;
        await Assert.That(saved.Title).IsEqualTo("Greeting");
        await Assert.That(saved.TitleSource).IsEqualTo(TitleSource.Generated);
        titles.GenerateAsync(Any<ChatTarget>(), Is<string>(s => s == "hi there"), Is<string>(s => s == "Hello"), Any<CancellationToken>()).WasCalled(Times.Once);
    }

    [Test]
    public async Task SendAsync_AfterAToolChainWhoseFirstResponseHasNoText_TitlesFromTheFirstTextReply(CancellationToken cancellationToken)
    {
        // Arrange
        var folder = Path.Combine(_temp.Root, "work");
        Directory.CreateDirectory(folder);
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "list_files")])
            .Enqueue([ScriptedChatClient.Text("The folder is empty.")]);
        var titles = ITitleGenerator.Mock();
        titles.GenerateAsync(Any<ChatTarget>(), Any<string>(), Any<string>(), Any<CancellationToken>()).Returns("Empty folder");
        var sut = Create(client, titles.Object);
        var info = await sut.CreateAsync(folder, cancellationToken);

        // Act
        await sut.SendAsync(info.Id, "what is here?", TestTargets.Create("p1", "fast"), cancellationToken: cancellationToken);
        await sut.PendingTitleAsync(info.Id);

        // Assert
        await Assert.That(sut.Store.Find(info.Id)!.Title).IsEqualTo("Empty folder");
        titles.GenerateAsync(Any<ChatTarget>(), Is<string>(s => s == "what is here?"), Is<string>(s => s == "The folder is empty."), Any<CancellationToken>()).WasCalled(Times.Once);
    }

    [Test]
    public async Task SendAsync_AfterAGeneratedTitle_DoesNotAskAgain(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("Hello")]).Enqueue([ScriptedChatClient.Text("Again")]);
        var titles = ITitleGenerator.Mock();
        titles.GenerateAsync(Any<ChatTarget>(), Any<string>(), Any<string>(), Any<CancellationToken>()).Returns("Greeting");
        var sut = Create(client, titles.Object);
        var info = await sut.CreateAsync(cancellationToken: cancellationToken);
        await sut.SendAsync(info.Id, "hi", TestTargets.Create("p1", "fast"), cancellationToken: cancellationToken);
        await sut.PendingTitleAsync(info.Id);

        // Act
        await sut.SendAsync(info.Id, "more", TestTargets.Create("p1", "fast"), cancellationToken: cancellationToken);
        await sut.PendingTitleAsync(info.Id);

        // Assert
        titles.GenerateAsync(Any<ChatTarget>(), Any<string>(), Any<string>(), Any<CancellationToken>()).WasCalled(Times.Once);
    }

    [Test]
    public async Task SendAsync_WhenTheTitleRequestFails_KeepsThePlaceholder(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("Hello")]);
        var titles = ITitleGenerator.Mock();
        titles.GenerateAsync(Any<ChatTarget>(), Any<string>(), Any<string>(), Any<CancellationToken>())
            .Throws(new InvalidOperationException("boom"));
        var sut = Create(client, titles.Object);
        var info = await sut.CreateAsync(cancellationToken: cancellationToken);

        // Act
        await sut.SendAsync(info.Id, "hi", TestTargets.Create("p1", "fast"), cancellationToken: cancellationToken);
        await sut.PendingTitleAsync(info.Id);

        // Assert
        var saved = sut.Store.Find(info.Id)!;
        await Assert.That(saved.Title).IsEqualTo("hi");
        await Assert.That(saved.TitleSource).IsEqualTo(TitleSource.Placeholder);
    }

    [Test]
    public async Task SendAsync_AfterThreeFailedTitleRequests_StopsAskingForATitle(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([.. Enumerable.Repeat(0, 5).Select(_ => ScriptedChatClient.Text("Hello"))]);
        var titles = ITitleGenerator.Mock();
        titles.GenerateAsync(Any<ChatTarget>(), Any<string>(), Any<string>(), Any<CancellationToken>())
            .Throws(new InvalidOperationException("boom"));
        var sut = Create(client, titles.Object);
        var info = await sut.CreateAsync(cancellationToken: cancellationToken);
        var target = TestTargets.Create("p1", "fast");

        // Act
        for (var i = 0; i < 5; i++)
        {
            await sut.SendAsync(info.Id, "hi " + i, target, cancellationToken: cancellationToken);
            await sut.PendingTitleAsync(info.Id);
        }

        // Assert
        titles.GenerateAsync(Any<ChatTarget>(), Any<string>(), Any<string>(), Any<CancellationToken>()).WasCalled(Times.Exactly(3));
    }

    [Test]
    public async Task SendAsync_WhenTheUserRenamesWhileTitling_KeepsTheUsersTitle(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("Hello")]);
        var release = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var titles = ITitleGenerator.Mock();
#pragma warning disable VSTHRD003, IDISP013 // The source is completed by this test, and the client outlives the call.
        titles.GenerateAsync(Any<ChatTarget>(), Any<string>(), Any<string>(), Any<CancellationToken>()).Returns((ChatTarget _, string _, string _, CancellationToken _) => release.Task);
#pragma warning restore VSTHRD003, IDISP013
        var sut = Create(client, titles.Object);
        var info = await sut.CreateAsync(cancellationToken: cancellationToken);
        await sut.SendAsync(info.Id, "hi", TestTargets.Create("p1", "fast"), cancellationToken: cancellationToken);

        // Act
        await sut.Store.RenameAsync(info.Id, "Mine", cancellationToken);
        release.SetResult("Generated");
        await sut.PendingTitleAsync(info.Id);

        // Assert
        var saved = sut.Store.Find(info.Id)!;
        await Assert.That(saved.Title).IsEqualTo("Mine");
        await Assert.That(saved.TitleSource).IsEqualTo(TitleSource.User);
    }

    [Test]
    public async Task SendAsync_WhenTheReplyFails_DoesNotAskForATitle(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("Hel")], failure: new InvalidOperationException("down"));
        var titles = ITitleGenerator.Mock();
        var sut = Create(client, titles.Object);
        var info = await sut.CreateAsync(cancellationToken: cancellationToken);

        // Act
        await sut.SendAsync(info.Id, "hi", TestTargets.Create("p1", "fast"), cancellationToken: cancellationToken);
        await sut.PendingTitleAsync(info.Id);

        // Assert
        titles.GenerateAsync(Any<ChatTarget>(), Any<string>(), Any<string>(), Any<CancellationToken>()).WasNeverCalled();
    }

    [Test]
    public async Task SendAsync_ChatInAFolder_LetsTheModelReadFilesThere(CancellationToken cancellationToken)
    {
        // Arrange
        var folder = Path.Combine(_temp.Root, "work");
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "notes.txt"), "secret plans", cancellationToken);
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c1", "read_file", """{"path":"notes.txt"}""")])
            .Enqueue([ScriptedChatClient.Text("It says secret plans.")]);
        var sut = Create(client);
        var info = await sut.CreateAsync(folder, cancellationToken);

        // Act
        await sut.SendAsync(info.Id, "read notes", TestTargets.Create("p1", "fast"), cancellationToken: cancellationToken);

        // Assert
        var chat = (await sut.OpenAsync(info.Id, cancellationToken: cancellationToken))!;
        await Assert.That(chat.Entries[1].ToolCalls.Single().Output).Contains("secret plans");
        await Assert.That(client.Options[0]!.Tools!.Select(t => t.Name)).Contains("write_file");
        await Assert.That(client.Requests[0][0].Role).IsEqualTo(ChatRole.System);
        await Assert.That(client.Requests[0][0].Text).Contains(AppConstants.AppName);
    }

    [Test]
    public async Task SendAsync_SearchChatInFolderScope_FindsAnotherChatOfTheFolder(CancellationToken cancellationToken)
    {
        // Arrange
        var folder = Path.Combine(_temp.Root, "work");
        Directory.CreateDirectory(folder);
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("Noted.")])
            .Enqueue([ScriptedChatClient.Call("c1", "search_chat", """{"query":"zebra","scope":"folder"}""")])
            .Enqueue([ScriptedChatClient.Text("Found it.")]);
        var sut = Create(client);
        var earlier = await sut.CreateAsync(folder, cancellationToken);
        var current = await sut.CreateAsync(folder, cancellationToken);
        await sut.SendAsync(earlier.Id, "the codename is zebra", TestTargets.Create("p1", "fast"), cancellationToken: cancellationToken);

        // Act
        await sut.SendAsync(current.Id, "what was the codename?", TestTargets.Create("p1", "fast"), cancellationToken: cancellationToken);

        // Assert
        var chat = (await sut.OpenAsync(current.Id, cancellationToken: cancellationToken))!;
        await Assert.That(chat.Entries[1].ToolCalls.Single().Output).Contains("the codename is zebra");
        await Assert.That(chat.Entries[1].ToolCalls.Single().Output).Contains("[the codename is zebra]");
    }

    [Test]
    public async Task SendAsync_ChatWithoutAFolder_WorksInItsOutputsFolder(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("Hello")]);
        var sut = Create(client);
        var info = await sut.CreateAsync(cancellationToken: cancellationToken);

        // Act
        await sut.SendAsync(info.Id, "hi", TestTargets.Create("p1", "fast"), cancellationToken: cancellationToken);

        // Assert
        var toolNames = client.Options[0]!.Tools!.Select(t => t.Name);
        await Assert.That(toolNames).Contains("write_file");
        await Assert.That(toolNames).Contains("read_attachment");
        var outputs = sut.Store.OutputsDirectory(info.Id);
        await Assert.That(Directory.Exists(outputs)).IsTrue();
        await Assert.That(client.Requests[0][0].Role).IsEqualTo(ChatRole.System);
        await Assert.That(client.Requests[0][0].Text).Contains(Path.Combine("chats", info.Id, "outputs"));
    }

    [Test]
    public async Task CreateAsync_WithGlobalDefaults_StartsWithThem(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([]);
        var defaults = await NewDefaultsAsync(new PermissionSettings(AccessLevel.ReadOnly, ApprovalMode.AutoApprove), allowBypass: true, cancellationToken);
        var sut = Create(client, defaults: defaults);

        // Act
        var info = await sut.CreateAsync(_temp.Root, cancellationToken);
        var chat = await sut.OpenAsync(info.Id, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(info.Permissions).IsEqualTo(new PermissionSettings(AccessLevel.ReadOnly, ApprovalMode.AutoApprove));
        await Assert.That(chat!.Permissions.Settings).IsEqualTo(info.Permissions);
    }

    [Test]
    public async Task OpenAsync_BypassTurnedOff_RunsARiskyChatAsTheSaferOptions(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([]);
        var defaults = await NewDefaultsAsync(PermissionSettings.Default, allowBypass: true, cancellationToken);
        var sut = Create(client, defaults: defaults);
        var info = await sut.CreateAsync(_temp.Root, cancellationToken);
        await sut.SetPermissionsAsync(info.Id, new PermissionSettings(AccessLevel.Unrestricted, ApprovalMode.NeverAsk), cancellationToken: cancellationToken);
        var chat = await sut.OpenAsync(info.Id, cancellationToken: cancellationToken);

        // Act
        await defaults.SaveAsync(PermissionSettings.Default, allowBypass: false, cancellationToken);

        // Assert
        await Assert.That(chat!.Permissions.Settings).IsEqualTo(new PermissionSettings(AccessLevel.WriteInFolder, ApprovalMode.AutoApprove));
        await Assert.That(sut.Store.Find(info.Id)!.Permissions).IsEqualTo(new PermissionSettings(AccessLevel.Unrestricted, ApprovalMode.NeverAsk));
    }

    [Test]
    public async Task CreateAsync_WithoutAFolder_StartsReadOnly(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([]);
        var sut = Create(client);

        // Act
        var info = await sut.CreateAsync(cancellationToken: cancellationToken);
        var chat = await sut.OpenAsync(info.Id, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(info.Permissions.Access).IsEqualTo(AccessLevel.ReadOnly);
        await Assert.That(chat!.Permissions.Settings.Access).IsEqualTo(AccessLevel.ReadOnly);
        await Assert.That(sut.Store.Find(info.Id)!.Permissions.Approvals).IsEqualTo(ApprovalMode.AskFirst);
    }

    [Test]
    public async Task SendAsync_WithAnAttachedFile_PutsTheFileInTheMessageAndServesItAfterwards(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("Got it")]);
        var sut = Create(client);
        var info = await sut.CreateAsync(cancellationToken: cancellationToken);
        await using var content = new MemoryStream("some notes"u8.ToArray());
        var file = await sut.SaveAttachmentAsync(info.Id, "notes.txt", content, cancellationToken);

        // Act
        await sut.SendAsync(info.Id, "summarize", [file!], TestTargets.Create("p1", "fast"), cancellationToken: cancellationToken);

        // Assert
        await Assert.That(client.Requests[0].Any(m => m.Role == ChatRole.User && m.Text.Contains("summarize", StringComparison.Ordinal) && m.Text.Contains("some notes", StringComparison.Ordinal))).IsTrue();
        await Assert.That(sut.FindAttachment(info.Id, file!.Id)).Satisfies(f => f is not null && f.Name == "notes.txt");
        await Assert.That(sut.Store.Find(info.Id)!.Title).IsEqualTo("summarize");
    }

    [Test]
    public async Task SendAsync_AttachedFileWithoutText_TitlesTheChatWithTheFileName(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("Got it")]);
        var sut = Create(client);
        var info = await sut.CreateAsync(cancellationToken: cancellationToken);
        await using var content = new MemoryStream("some notes"u8.ToArray());
        var file = await sut.SaveAttachmentAsync(info.Id, "notes.txt", content, cancellationToken);

        // Act
        await sut.SendAsync(info.Id, string.Empty, [file!], TestTargets.Create("p1", "fast"), cancellationToken: cancellationToken);

        // Assert
        await Assert.That(sut.Store.Find(info.Id)!.Title).IsEqualTo("notes.txt");
    }

    [Test]
    public async Task SaveAttachmentAsync_UnknownChat_ReturnsNull(CancellationToken cancellationToken)
    {
        // Arrange
        await using var content = new MemoryStream("x"u8.ToArray());
        using var client = new ScriptedChatClient([]);
        var sut = Create(client);

        // Act
        var file = await sut.SaveAttachmentAsync("nope", "a.txt", content, cancellationToken);

        // Assert
        await Assert.That(file).IsNull();
        await Assert.That(sut.FindAttachment("nope", "0123abcd")).IsNull();
    }

    [Test]
    public async Task FindFolderImage_ImageInsideTheChatFolderOrItsFiles_IsFoundAndAnythingElseIsNot(CancellationToken cancellationToken)
    {
        // Arrange
        var folder = Path.Combine(_temp.Root, "work");
        Directory.CreateDirectory(folder);
        await File.WriteAllBytesAsync(Path.Combine(folder, "a.png"), [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1], cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(folder, "a.txt"), "text", cancellationToken);
        await File.WriteAllBytesAsync(Path.Combine(_temp.Root, "outside.png"), [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1], cancellationToken);
        using var client = new ScriptedChatClient([]);
        var sut = Create(client);
        var info = await sut.CreateAsync(folder, cancellationToken);
        var withoutFolder = await sut.CreateAsync(cancellationToken: cancellationToken);

        // Act
        var found = sut.FindFolderImage(info.Id, "a.png");

        // Assert
        await Assert.That(found).Satisfies(f => f is not null && f.MediaType == "image/png");
        await Assert.That(sut.FindFolderImage(info.Id, "a.txt")).IsNull();
        await Assert.That(sut.FindFolderImage(info.Id, "../outside.png")).IsNull();
        await Assert.That(sut.FindFolderImage(withoutFolder.Id, "a.png")).IsNull();
        await Assert.That(sut.FindFolderImage("nope", "a.png")).IsNull();

        // Act
        var outputs = Path.Combine(_paths.ChatDirectory(withoutFolder.Id), "outputs");
        Directory.CreateDirectory(outputs);
        await File.WriteAllBytesAsync(Path.Combine(outputs, "a.png"), [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1], cancellationToken);

        // Assert
        await Assert.That(sut.FindFolderImage(withoutFolder.Id, "a.png")).Satisfies(f => f is not null && f.MediaType == "image/png");
    }

    [Test]
    public async Task OpenAsync_ExceedingMaxIdleChats_EvictsOldestUnattachedAndKeepsAttached(CancellationToken cancellationToken)
    {
        // Arrange
        using var client = new ScriptedChatClient([]);
        var sut = Create(client, maxIdleChats: 2);

        var pinnedInfo = await sut.CreateAsync(cancellationToken: cancellationToken);
        var oldestIdleInfo = await sut.CreateAsync(cancellationToken: cancellationToken);
        var recentIdleInfo = await sut.CreateAsync(cancellationToken: cancellationToken);
        var newestIdleInfo = await sut.CreateAsync(cancellationToken: cancellationToken);

        var pinned = await sut.OpenAsync(pinnedInfo.Id, cancellationToken);
        EventHandler pinnedHandler = (_, _) => { };
        pinned!.Changed += pinnedHandler;
        var oldestIdle = await sut.OpenAsync(oldestIdleInfo.Id, cancellationToken);
        var recentIdle = await sut.OpenAsync(recentIdleInfo.Id, cancellationToken);

        // Act
        _ = await sut.OpenAsync(newestIdleInfo.Id, cancellationToken);

        // Assert
        await Assert.That(await sut.OpenAsync(pinnedInfo.Id, cancellationToken)).IsSameReferenceAs(pinned);
        await Assert.That(await sut.OpenAsync(recentIdleInfo.Id, cancellationToken)).IsSameReferenceAs(recentIdle);
        await Assert.That(await sut.OpenAsync(oldestIdleInfo.Id, cancellationToken)).IsNotSameReferenceAs(oldestIdle);
        pinned.Changed -= pinnedHandler;
    }

    private async Task<PermissionDefaults> NewDefaultsAsync(PermissionSettings settings, bool allowBypass, CancellationToken cancellationToken)
    {
        var config = new JsonFileStore<AppConfig>(Path.Combine(_temp.Root, "config.json"), NullLogger<JsonFileStore<AppConfig>>.Instance, TimeProvider.System, watch: false);
        _disposables.Add(config);
        var defaults = new PermissionDefaults(config, _paths);
        await defaults.SaveAsync(settings, allowBypass, cancellationToken);
        return defaults;
    }

    private ChatService Create(IChatClient client, ITitleGenerator? titles = null, PermissionDefaults? defaults = null, int maxIdleChats = 12)
    {
        var store = new ChatStore(_paths, NullLoggerFactory.Instance, TimeProvider.System);
        var service = new ChatService(
            store,
            (_, _) => Task.FromResult(client),
            NullLoggerFactory.Instance,
            TimeProvider.System,
            new BlazeHarness.Core.Chats.ChatServiceOptions { Titles = titles, Defaults = defaults, MaxIdleChats = maxIdleChats });
        _disposables.Add(service);
        _disposables.Add(store);
        return service;
    }
}

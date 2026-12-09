using BlazeHarness.Core.Agent;
using BlazeHarness.Core.Chats.Events;
using BlazeHarness.Core.Chats.Titles;
using BlazeHarness.Core.Config;
using BlazeHarness.Core.Permissions;
using BlazeHarness.Core.Providers;
using BlazeHarness.Core.Secrets;
using BlazeHarness.Core.Tools;
using BlazeHarness.Tests.Shared;
using BlazeHarness.Tests.Shared.Agent;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using ChatInfo = BlazeHarness.Core.Chats.ChatInfo;
using ChatService = BlazeHarness.Core.Chats.ChatService;
using ChatStore = BlazeHarness.Core.Chats.ChatStore;

namespace BlazeHarness.Core.Tests.Integration.Chats;

internal sealed class ChatServiceSendToChatTests : IAsyncDisposable
{
    private readonly TempFolder _temp = new("bh-svc-send-");
    private readonly JsonFileStore<AppConfig> _config;
    private readonly JsonFileStore<ProvidersDocument> _providersFile;
    private readonly FileSecretStore _secrets;
    private readonly ProviderService _providers;
    private readonly ChatStore _store;
    private readonly ScriptedChatClient _client = new([ScriptedChatClient.Text("done")]);
    private readonly ChatService _sut;
    private readonly List<ChatService> _extra = [];

    public ChatServiceSendToChatTests()
    {
        var paths = new AppPaths(Path.Combine(_temp.Root, "app"), _temp.Root);
        _config = new JsonFileStore<AppConfig>(Path.Combine(_temp.Root, "config.json"), NullLogger<JsonFileStore<AppConfig>>.Instance, TimeProvider.System, watch: false);
        _providersFile = new JsonFileStore<ProvidersDocument>(Path.Combine(_temp.Root, "providers.json"), NullLogger<JsonFileStore<ProvidersDocument>>.Instance, TimeProvider.System, watch: false);
        _secrets = new FileSecretStore(Path.Combine(_temp.Root, "secrets.json"));
        _providers = new ProviderService(_config, _providersFile, _secrets, new ApiKeyResolver(_secrets, _ => null));
        _store = new ChatStore(paths, NullLoggerFactory.Instance, TimeProvider.System);
        _sut = new ChatService(_store, (_, _) => Task.FromResult<IChatClient>(_client), NullLoggerFactory.Instance, TimeProvider.System, providers: _providers);
    }

    [Before(Test)]
    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await _providers.SaveAsync(
            new ProviderConfig
            {
                Id = "p",
                DisplayName = "p",
                BaseUrl = new Uri("https://api.example.com/v1"),
                Models = [new ModelConfig { Id = "m", ContextWindow = 8000, MaxOutputTokens = 1000 }],
            },
            null,
            cancellationToken);
    }

    public ValueTask DisposeAsync()
    {
        foreach (var service in _extra)
        {
            service.Dispose();
        }

        _sut.Dispose();
        _store.Dispose();
        _config.Dispose();
        _providersFile.Dispose();
        _secrets.Dispose();
        _client.Dispose();
        _temp.Dispose();
        return ValueTask.CompletedTask;
    }

    [Test]
    public async Task ResolveSendToChat_ReferenceOrExactTitle_FindsTheChat(CancellationToken cancellationToken)
    {
        // Arrange
        var (source, destination) = await TwoChatsAsync(cancellationToken);

        // Act
        var byReference = _sut.ResolveSendToChat(source.Id, ChatReferenceOf(destination.Id), null, "go");
        var byTitle = _sut.ResolveSendToChat(source.Id, "story 2", null, "go");

        // Assert
        await Assert.That(byReference.Plan).Satisfies(p => p is not null && p.ChatId == destination.Id && p.SameScope);
        await Assert.That(byTitle.Plan).Satisfies(p => p is not null && p.ChatId == destination.Id);
    }

    [Test]
    public async Task ResolveSendToChat_SameTitleTwice_ListsTheCandidates(CancellationToken cancellationToken)
    {
        // Arrange
        var (source, _) = await TwoChatsAsync(cancellationToken);
        var twin = await _sut.CreateAsync(cancellationToken: cancellationToken);
        await _store.RenameAsync(twin.Id, "Story 2", cancellationToken);

        // Act
        var result = _sut.ResolveSendToChat(source.Id, "Story 2", null, "go");

        // Assert
        await Assert.That(result.Plan).IsNull();
        await Assert.That(result.Error).Contains("2 chats");
        await Assert.That(result.Error).Contains("chat:" + twin.Id);
    }

    [Test]
    public async Task ResolveSendToChat_OwnChatOrUnknownChat_IsRefused(CancellationToken cancellationToken)
    {
        // Arrange
        var (source, _) = await TwoChatsAsync(cancellationToken);

        // Act
        var self = _sut.ResolveSendToChat(source.Id, ChatReferenceOf(source.Id), null, "go");
        var unknown = _sut.ResolveSendToChat(source.Id, "chat:nope", null, "go");

        // Assert
        await Assert.That(self.Plan).IsNull();
        await Assert.That(self.Error).Contains("itself");
        await Assert.That(unknown.Plan).IsNull();
    }

    [Test]
    public async Task ResolveSendToChat_ChatInAnotherFolder_IsNotTheSameScope(CancellationToken cancellationToken)
    {
        // Arrange
        var other = _temp.CreateDirectory("other");
        var source = await _sut.CreateAsync(_temp.CreateDirectory("work"), cancellationToken);
        var destination = await _sut.CreateAsync(other, cancellationToken);
        var general = await _sut.CreateAsync(cancellationToken: cancellationToken);

        // Act
        var toFolder = _sut.ResolveSendToChat(source.Id, ChatReferenceOf(destination.Id), null, "go");
        var toGeneral = _sut.ResolveSendToChat(source.Id, ChatReferenceOf(general.Id), null, "go");

        // Assert
        await Assert.That(toFolder.Plan!.SameScope).IsFalse();
        await Assert.That(toGeneral.Plan!.SameScope).IsFalse();
    }

    [Test]
    public async Task ResolveSendToChat_NewChat_UsesTheSourceFolderUnlessToldOtherwise(CancellationToken cancellationToken)
    {
        // Arrange
        var work = _temp.CreateDirectory("work");
        var source = await _sut.CreateAsync(work, cancellationToken);

        // Act
        var inherited = _sut.ResolveSendToChat(source.Id, "new", null, "go");
        var none = _sut.ResolveSendToChat(source.Id, "NEW", "none", "go");
        var unknown = _sut.ResolveSendToChat(source.Id, "new", Path.Combine(_temp.Root, "unknown"), "go");

        // Assert
        await Assert.That(inherited.Plan!.Creates).IsTrue();
        await Assert.That(inherited.Plan.FolderPath).IsEqualTo(source.FolderPath);
        await Assert.That(inherited.Plan.SameScope).IsTrue();
        await Assert.That(none.Plan!.FolderPath).IsNull();
        await Assert.That(none.Plan.SameScope).IsFalse();
        await Assert.That(unknown.Plan).IsNull();
    }

    [Test]
    public async Task SendToChatAsync_IdleChat_StartsATurnWithTheAttributedMessage(CancellationToken cancellationToken)
    {
        // Arrange
        var (source, destination) = await TwoChatsAsync(cancellationToken);
        var plan = Plan(destination.Id);

        // Act
        var result = await _sut.SendToChatAsync(source.Id, (await _sut.OpenAsync(source.Id, cancellationToken))!, plan, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(result.Output).Contains("A turn started there");
        var chat = (await _sut.OpenAsync(destination.Id, cancellationToken))!;
        await WaitForAsync(() => !chat.IsReplying && chat.Entries.Any(e => e.Role == ChatRole.Assistant));
        var user = chat.Entries.First(e => e.Role == ChatRole.User);
        await Assert.That(user.Origin).IsEqualTo(UserMessageOrigin.FromChat);
        await Assert.That(user.Source).IsEqualTo(new ChatSource(source.Id, source.Title, 1));
        await Assert.That(user.Text).Contains("Story 1");
        await Assert.That(user.Text).Contains("Build the parser.");
        await Assert.That(_store.Find(destination.Id)!.ModelId).IsEqualTo("m");
    }

    [Test]
    public async Task SendToChatAsync_NewChat_CreatesItAndStartsATurn(CancellationToken cancellationToken)
    {
        // Arrange
        using var gated = new GatedChatClient();
#pragma warning disable IDISP001 // The fixture disposes every service it creates.
        var service = CreateService(gated);
#pragma warning restore IDISP001
        var source = await service.CreateAsync(cancellationToken: cancellationToken);
        var before = _store.List().Count;
        var plan = new SendToChatPlan(null, null, null, SameScope: true, "Start here.");

        // Act
        var result = await service.SendToChatAsync(source.Id, (await service.OpenAsync(source.Id, cancellationToken))!, plan, cancellationToken);
        await gated.Started.Bounded();

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(result.Output).StartsWith("Created and sent to");
        await Assert.That(_store.List()).Count().IsEqualTo(before + 1);
        var created = _store.List().Single(c => c.Id != source.Id);
        var chat = (await service.OpenAsync(created.Id, cancellationToken))!;
        await Assert.That(chat.IsReplying).IsTrue();
        gated.Release();
        await WaitForAsync(() => !chat.IsReplying);
        var reply = await Assert.That(chat.Entries.Where(e => e.Role == ChatRole.Assistant)).HasSingleItem();
        await Assert.That(reply.Text).IsEqualTo("Hello");
        var events = await _store.GetLog(created.Id).ReadAsync(cancellationToken);
        var end = await Assert.That(events.OfType<AssistantEndEvent>()).HasSingleItem();
        await Assert.That(end.Status).IsEqualTo(EntryStatus.Done);
    }

    [Test]
    public async Task SendToChatAsync_ChatThatIsBusy_QueuesTheMessage(CancellationToken cancellationToken)
    {
        // Arrange
        using var gated = new GatedChatClient();
#pragma warning disable IDISP001 // The fixture disposes every service it creates.
        var service = CreateService(gated);
#pragma warning restore IDISP001
        var source = await service.CreateAsync(cancellationToken: cancellationToken);
        var destination = await service.CreateAsync(cancellationToken: cancellationToken);
        var running = service.SendAsync(destination.Id, "work", TestTargets.Create("p", "m"), cancellationToken);
        await gated.Started.Bounded();

        // Act
        var result = await service.SendToChatAsync(source.Id, (await service.OpenAsync(source.Id, cancellationToken))!, Plan(destination.Id), cancellationToken);
        gated.Release();
        await running.Bounded();

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(result.Output).Contains("busy");
        var chat = (await service.OpenAsync(destination.Id, cancellationToken))!;
        await WaitForAsync(() => !chat.IsReplying && chat.Entries.Any(e => e.Origin == UserMessageOrigin.FromChat));
        await Assert.That(chat.Entries.Count(e => e.Role == ChatRole.User)).IsEqualTo(2);
    }

    [Test]
    public async Task SendToChatAsync_MessageThatAlreadyPassedThroughThreeChats_IsRefused(CancellationToken cancellationToken)
    {
        // Arrange
        var (source, destination) = await TwoChatsAsync(cancellationToken);
        var chat = (await _sut.OpenAsync(source.Id, cancellationToken))!;
        await _sut.SendToChatAsync(source.Id, chat, Plan(destination.Id) with { Message = "one" }, cancellationToken);
        var destinationChat = (await _sut.OpenAsync(destination.Id, cancellationToken))!;
        await WaitForAsync(() => !destinationChat.IsReplying);

        // Act
        var next = await _sut.CreateAsync(cancellationToken: cancellationToken);
        var hop2 = await _sut.SendToChatAsync(destination.Id, destinationChat, Plan(next.Id), cancellationToken);
        var nextChat = (await _sut.OpenAsync(next.Id, cancellationToken))!;
        await WaitForAsync(() => !nextChat.IsReplying);
        var last = await _sut.CreateAsync(cancellationToken: cancellationToken);
        var hop3 = await _sut.SendToChatAsync(next.Id, nextChat, Plan(last.Id), cancellationToken);
        var lastChat = (await _sut.OpenAsync(last.Id, cancellationToken))!;
        await WaitForAsync(() => !lastChat.IsReplying);
        var another = await _sut.CreateAsync(cancellationToken: cancellationToken);
        var hop4 = await _sut.SendToChatAsync(last.Id, lastChat, Plan(another.Id), cancellationToken);

        // Assert
        await Assert.That(hop2.IsError).IsFalse();
        await Assert.That(hop3.IsError).IsFalse();
        await Assert.That(hop4.IsError).IsTrue();
        await Assert.That(hop4.Output).Contains("without the user");
    }

    [Test]
    public async Task SendToChatAsync_ReplayedLog_KeepsTheSource(CancellationToken cancellationToken)
    {
        // Arrange
        var (source, destination) = await TwoChatsAsync(cancellationToken);
        await _sut.SendToChatAsync(source.Id, (await _sut.OpenAsync(source.Id, cancellationToken))!, Plan(destination.Id), cancellationToken);
        var chat = (await _sut.OpenAsync(destination.Id, cancellationToken))!;
        await WaitForAsync(() => !chat.IsReplying && chat.Entries.Any(e => e.Role == ChatRole.Assistant));

        // Act
        var events = await _store.GetLog(destination.Id).ReadAsync(cancellationToken);

        // Assert
        var single = await Assert.That(events.OfType<UserMessageEvent>()).HasSingleItem();
        await Assert.That(single.Source).IsEqualTo(new ChatSource(source.Id, source.Title, 1));
    }

    [Test]
    public async Task SendToChatAsync_NoModelConfigured_ReturnsAnErrorAndCreatesNoChat(CancellationToken cancellationToken)
    {
        // Arrange
        await _providers.RemoveAsync("p", cancellationToken);
        var source = await _sut.CreateAsync(cancellationToken: cancellationToken);
        var before = _store.List().Count;

        // Act
        var result = await _sut.SendToChatAsync(source.Id, (await _sut.OpenAsync(source.Id, cancellationToken))!, new SendToChatPlan(null, null, null, SameScope: true, "go"), cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(_store.List()).Count().IsEqualTo(before);
    }

    [Test]
    public async Task SendToChatAsync_SenderWithANegativeHopCountInItsLog_CountsFromZero(CancellationToken cancellationToken)
    {
        // Arrange
        var (source, destination) = await TwoChatsAsync(cancellationToken);
        var crafted = new UserMessageEvent(DateTimeOffset.UnixEpoch, Guid.NewGuid(), "do it", null, UserMessageOrigin.FromChat, new ChatSource("other", "Boss", -1000));
        await _store.GetLog(source.Id).AppendAsync([crafted], cancellationToken);
#pragma warning disable IDISP001 // The fixture disposes every service it creates.
        var service = CreateService(_client);
#pragma warning restore IDISP001
        var sourceChat = (await service.OpenAsync(source.Id, cancellationToken))!;

        // Act
        var result = await service.SendToChatAsync(source.Id, sourceChat, Plan(destination.Id), cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        var chat = (await service.OpenAsync(destination.Id, cancellationToken))!;
        await WaitForAsync(() => !chat.IsReplying && chat.Entries.Any(e => e.Role == ChatRole.Assistant));
        await Assert.That(chat.Entries.First(e => e.Role == ChatRole.User).Source!.Hops).IsEqualTo(1);
    }

    [Test]
    public async Task SendToChatAsync_SenderWithoutATitle_IsNamedByItsReference(CancellationToken cancellationToken)
    {
        // Arrange
        var (source, destination) = await TwoChatsAsync(cancellationToken);
        await _store.RenameAsync(source.Id, "  ", cancellationToken);

        // Act
        await _sut.SendToChatAsync(source.Id, (await _sut.OpenAsync(source.Id, cancellationToken))!, Plan(destination.Id), cancellationToken);

        // Assert
        var chat = (await _sut.OpenAsync(destination.Id, cancellationToken))!;
        await WaitForAsync(() => !chat.IsReplying && chat.Entries.Any(e => e.Role == ChatRole.Assistant));
        var user = chat.Entries.First(e => e.Role == ChatRole.User);
        await Assert.That(user.Source!.Title).IsEqualTo("chat:" + source.Id);
        await Assert.That(user.Text).StartsWith($"Message from the chat \"chat:{source.Id}\"");
    }

    [Test]
    public async Task SendToChatAsync_NewChat_TitlesItFromTheMessageNotTheAttribution(CancellationToken cancellationToken)
    {
        // Arrange
        var asked = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var titles = ITitleGenerator.Mock();
        titles.GenerateAsync(Any<ChatTarget>(), Any<string>(), Any<string>(), Any<CancellationToken>())
            .Returns((ChatTarget _, string message, string _, CancellationToken _) =>
            {
                asked.TrySetResult(message);
                return Task.FromResult<string?>("Parser work");
            });
#pragma warning disable IDISP001 // The fixture disposes every service it creates.
        var service = CreateService(_client, titles.Object);
#pragma warning restore IDISP001
        var source = await service.CreateAsync(cancellationToken: cancellationToken);

        // Act
        var result = await service.SendToChatAsync(source.Id, (await service.OpenAsync(source.Id, cancellationToken))!, new SendToChatPlan(null, null, null, SameScope: true, "Build the parser."), cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsFalse();
        await Assert.That(await asked.Task.Bounded()).IsEqualTo("Build the parser.");
        var created = service.Store.List().Single(c => c.Id != source.Id);
        await WaitForAsync(() => service.Store.Find(created.Id)?.Title == "Parser work");
    }

    [Test]
    public async Task SendToChatAsync_AlreadyCancelled_CreatesNoChat(CancellationToken cancellationToken)
    {
        // Arrange
        var source = await _sut.CreateAsync(cancellationToken: cancellationToken);
        var sourceChat = (await _sut.OpenAsync(source.Id, cancellationToken))!;
        var before = _store.List().Count;
        var cancelled = new CancellationToken(canceled: true);

        // Act
        Func<Task> act = () => _sut.SendToChatAsync(source.Id, sourceChat, new SendToChatPlan(null, null, null, SameScope: true, "go"), cancelled);

        // Assert
        await Assert.That(act).Throws<OperationCanceledException>();
        await Assert.That(_store.List()).Count().IsEqualTo(before);
    }

    [Test]
    public async Task SendToChatAsync_ChatThatIsBusyAndThenStopped_KeepsTheMessageForTheUserToRetry(CancellationToken cancellationToken)
    {
        // Arrange
        using var gated = new GatedChatClient();
#pragma warning disable IDISP001 // The fixture disposes every service it creates.
        var service = CreateService(gated);
#pragma warning restore IDISP001
        var source = await service.CreateAsync(cancellationToken: cancellationToken);
        var destination = await service.CreateAsync(cancellationToken: cancellationToken);
        var running = service.SendAsync(destination.Id, "work", TestTargets.Create("p", "m"), cancellationToken);
        await gated.Started.Bounded();
        await service.SendToChatAsync(source.Id, (await service.OpenAsync(source.Id, cancellationToken))!, Plan(destination.Id), cancellationToken);
        var chat = (await service.OpenAsync(destination.Id, cancellationToken))!;

        // Act
        chat.Stop();
        await running.Bounded();
        await WaitForAsync(() => !chat.IsReplying);

        // Assert
        await Assert.That(chat.TakeQueued()).IsEmpty();
        await Assert.That(chat.Entries[^1].Origin).IsEqualTo(UserMessageOrigin.FromChat);
        await Assert.That(chat.CanRetry).IsTrue();
        await Assert.That((await _store.GetLog(destination.Id).ReadAsync(cancellationToken)).OfType<UserMessageEvent>().Last().Source).IsNotNull();
        gated.Release();
    }

    [Test]
    public async Task ResolveSendToChat_ChatWithBroaderPermissions_IsNotTheSameScope(CancellationToken cancellationToken)
    {
        // Arrange
        var work = _temp.CreateDirectory("work");
        var source = await _sut.CreateAsync(work, cancellationToken);
        var destination = await _sut.CreateAsync(work, cancellationToken);
        await _sut.SetPermissionsAsync(destination.Id, new PermissionSettings(AccessLevel.Unrestricted, ApprovalMode.AutoApprove), cancellationToken);

        // Act
        var resolved = _sut.ResolveSendToChat(source.Id, ChatReferenceOf(destination.Id), null, "go");

        // Assert
        await Assert.That(resolved.Plan!.SameScope).IsFalse();
    }

    [Test]
    public async Task ResolveSendToChat_NewChatWhenSenderRestrictedPermissions_IsNotTheSameScope(CancellationToken cancellationToken)
    {
        // Arrange
        var work = _temp.CreateDirectory("work");
        var source = await _sut.CreateAsync(work, cancellationToken);
        await _sut.SetPermissionsAsync(source.Id, new PermissionSettings(AccessLevel.ReadOnly, ApprovalMode.AskFirst), cancellationToken);

        // Act
        var resolved = _sut.ResolveSendToChat(source.Id, "new", null, "go");

        // Assert
        await Assert.That(resolved.Plan!.SameScope).IsFalse();
    }

    private static string ChatReferenceOf(string id)
    {
        return "chat:" + id;
    }

    private static SendToChatPlan Plan(string destinationId)
    {
        return new(destinationId, "Story 2", null, SameScope: true, "Build the parser.");
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TestTimeouts.Default);
        while (!condition())
        {
            await Task.Delay(20, timeout.Token);
        }
    }

    private ChatService CreateService(IChatClient client, ITitleGenerator? titles = null)
    {
        var service = new ChatService(_store, (_, _) => Task.FromResult(client), NullLoggerFactory.Instance, TimeProvider.System, titles: titles, providers: _providers);
        _extra.Add(service);
        return service;
    }

    private async Task<(ChatInfo Source, ChatInfo Destination)> TwoChatsAsync(CancellationToken cancellationToken)
    {
        var source = await _sut.CreateAsync(cancellationToken: cancellationToken);
        await _store.RenameAsync(source.Id, "Story 1", cancellationToken);
        var destination = await _sut.CreateAsync(cancellationToken: cancellationToken);
        await _store.RenameAsync(destination.Id, "Story 2", cancellationToken);
        return (_store.Find(source.Id)!, _store.Find(destination.Id)!);
    }
}

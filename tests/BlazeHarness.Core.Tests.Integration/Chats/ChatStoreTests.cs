using BlazeHarness.Core.Chats.Events;
using BlazeHarness.Core.Chats.Titles;
using BlazeHarness.Core.Tests.Integration.Config;
using BlazeHarness.Tests.Shared;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using System.Runtime.Versioning;
using ChatStore = BlazeHarness.Core.Chats.ChatStore;

namespace BlazeHarness.Core.Tests.Integration.Chats;

internal sealed class ChatStoreTests : IDisposable
{
    private static readonly string[] ChatJsonOnly = ["chat.json"];

    private readonly TempFolder _temp = new("bh-chats-");
    private readonly AppPaths _paths;
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
    private readonly ChatStore _sut;

    public ChatStoreTests()
    {
        _paths = new AppPaths(_temp.Root, _temp.Root);
        _sut = Create();
    }

    public static bool CanRestrictDirectories => !OperatingSystem.IsWindows() && Environment.UserName != "root";

    public void Dispose()
    {
        _sut.Dispose();
        _temp.Dispose();
    }

    [Test]
    public async Task CreateAsync_WritesMetadataAndIndexesTheChat(CancellationToken cancellationToken)
    {
        // Act
        var info = await _sut.CreateAsync("/work/app", cancellationToken);

        // Assert
        await Assert.That(File.Exists(Path.Combine(_paths.ChatDirectory(info.Id), "chat.json"))).IsTrue();
        await new FileInfo(Path.Combine(_paths.ChatDirectory(info.Id), "chat.json")).ShouldBeOwnerOnly();
        await Assert.That(info.CreatedAt).IsEqualTo(_time.GetUtcNow());
        await Assert.That(info.FolderPath).IsEqualTo("/work/app");
        await Assert.That(_sut.Find(info.Id)).IsEqualTo(info);
    }

    [Test]
    public async Task Constructor_ExistingChats_AreLoadedFromDisk(CancellationToken cancellationToken)
    {
        // Arrange
        var info = await _sut.CreateAsync(cancellationToken: cancellationToken);
        await _sut.RenameAsync(info.Id, "Saved", cancellationToken);

        // Act
        using var reopened = Create();

        // Assert
        var single = await Assert.That(reopened.List()).HasSingleItem();
        await Assert.That(single.Title).IsEqualTo("Saved");
    }

    [Test]
    public async Task Constructor_UnreadableMetadata_SkipsThatChat(CancellationToken cancellationToken)
    {
        // Arrange
        var good = await _sut.CreateAsync(cancellationToken: cancellationToken);
        var bad = Path.Combine(_paths.ChatsDirectory, "broken");
        Directory.CreateDirectory(bad);
        await File.WriteAllTextAsync(Path.Combine(bad, "chat.json"), "{ not json", cancellationToken);

        // Act
        using var reopened = Create();

        // Assert
        var single = await Assert.That(reopened.List()).HasSingleItem();
        await Assert.That(single.Id).IsEqualTo(good.Id);
    }

    [Test]
    public async Task List_OrdersByMostRecentActivity(CancellationToken cancellationToken)
    {
        // Arrange
        var first = await _sut.CreateAsync(cancellationToken: cancellationToken);
        _time.Advance(TimeSpan.FromMinutes(1));
        var second = await _sut.CreateAsync(cancellationToken: cancellationToken);
        _time.Advance(TimeSpan.FromMinutes(1));

        // Act
        await _sut.UpdateAsync(first.Id, s => s, touch: true, cancellationToken);

        // Assert
        await Assert.That(_sut.List().Select(s => s.Id)).IsEquivalentTo(new[] { first.Id, second.Id }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task List_WithTitleFilter_MatchesCaseInsensitively(CancellationToken cancellationToken)
    {
        // Arrange
        var apples = await _sut.CreateAsync(cancellationToken: cancellationToken);
        var pears = await _sut.CreateAsync(cancellationToken: cancellationToken);
        await _sut.RenameAsync(apples.Id, "Apple pie recipe", cancellationToken);
        await _sut.RenameAsync(pears.Id, "Pears", cancellationToken);

        // Act
        var matches = _sut.List("  APPLE ");

        // Assert
        var single = await Assert.That(matches).HasSingleItem();
        await Assert.That(single.Id).IsEqualTo(apples.Id);
    }

    [Test]
    public async Task RenameAsync_SetsTheTitleAsUserChosen(CancellationToken cancellationToken)
    {
        // Arrange
        var info = await _sut.CreateAsync(cancellationToken: cancellationToken);

        // Act
        var renamed = await _sut.RenameAsync(info.Id, "  My chat  ", cancellationToken);

        // Assert
        await Assert.That(renamed).IsNotNull();
        await Assert.That(renamed.Title).IsEqualTo("My chat");
        await Assert.That(renamed.TitleSource).IsEqualTo(TitleSource.User);
    }

    [Test]
    public async Task UpdateAsync_CannotChangeTheId(CancellationToken cancellationToken)
    {
        // Arrange
        var info = await _sut.CreateAsync(cancellationToken: cancellationToken);

        // Act
        var updated = await _sut.UpdateAsync(info.Id, s => s with { Id = "other" }, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(updated).IsNotNull();
        await Assert.That(updated.Id).IsEqualTo(info.Id);
        await Assert.That(_sut.Find("other")).IsNull();
    }

    [Test]
    public async Task UpdateAsync_UnknownChat_ReturnsNull(CancellationToken cancellationToken)
    {
        // Act
        var updated = await _sut.UpdateAsync("missing", s => s, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(updated).IsNull();
    }

    [Test]
    public async Task UpdateAsync_Concurrent_DoesNotLoseUpdatesOrLeaveTempFiles(CancellationToken cancellationToken)
    {
        // Arrange
        var info = await _sut.CreateAsync(cancellationToken: cancellationToken);

        // Act
        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => _sut.UpdateAsync(info.Id, s => s with { Title = s.Title + "x" }, cancellationToken: cancellationToken)));

        // Assert
        await Assert.That(_sut.Find(info.Id)!.Title).IsEqualTo(new string('x', 20));
        await Assert.That(Directory.GetFiles(_paths.ChatDirectory(info.Id)).Select(f => Path.GetFileName(f))).IsEquivalentTo(ChatJsonOnly, CollectionOrdering.Matching);
    }

    [Test]
    public async Task DeleteAsync_RemovesTheWholeChatFolderAndIndexEntry(CancellationToken cancellationToken)
    {
        // Arrange
        var info = await _sut.CreateAsync(cancellationToken: cancellationToken);
        await _sut.GetLog(info.Id).AppendAsync([new UserMessageEvent(DateTimeOffset.UnixEpoch, Guid.NewGuid(), "hi")], cancellationToken);
        Directory.CreateDirectory(Path.Combine(_paths.ChatDirectory(info.Id), "outputs"));

        // Act
        await _sut.DeleteAsync(info.Id, cancellationToken);

        // Assert
        await Assert.That(_sut.Find(info.Id)).IsNull();
        await Assert.That(Directory.GetDirectories(_paths.ChatsDirectory)).IsEmpty();
    }

    [Test]

    [SkipUnless("Needs POSIX directory permissions that the user is subject to.", nameof(CanRestrictDirectories))]
    [UnsupportedOSPlatform("windows")]
    public async Task DeleteAsync_MoveFails_KeepsTheChatListed(CancellationToken cancellationToken)
    {
        // Arrange
        var info = await _sut.CreateAsync(cancellationToken: cancellationToken);
        File.SetUnixFileMode(_paths.ChatsDirectory, UnixFileMode.UserRead | UnixFileMode.UserExecute);

        try
        {
            // Act
            var act = async () => await _sut.DeleteAsync(info.Id, cancellationToken);

            // Assert
            await Assert.That(act).Throws<Exception>();
            await Assert.That(_sut.Find(info.Id)).IsNotNull();
        }
        finally
        {
            File.SetUnixFileMode(_paths.ChatsDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Test]
    public async Task Constructor_LeftoverTrashFolder_IsRemoved(CancellationToken cancellationToken)
    {
        // Arrange
        var trash = Path.Combine(_paths.ChatsDirectory, ".trash-abc");
        Directory.CreateDirectory(trash);
        await File.WriteAllTextAsync(Path.Combine(trash, "chat.json"), "{}", cancellationToken);

        // Act
        using var reopened = Create();

        // Assert
        await Assert.That(Directory.Exists(trash)).IsFalse();
        await Assert.That(reopened.List()).IsEmpty();
    }

    [Test]
    public async Task Changed_IsRaisedForCreateUpdateAndDelete(CancellationToken cancellationToken)
    {
        // Arrange
        var raised = 0;
        _sut.Changed += (_, _) => raised++;

        // Act
        var info = await _sut.CreateAsync(cancellationToken: cancellationToken);
        await _sut.RenameAsync(info.Id, "x", cancellationToken);
        await _sut.DeleteAsync(info.Id, cancellationToken);

        // Assert
        await Assert.That(raised).IsEqualTo(3);
    }

    [Test]
    public async Task GetLog_ReturnsTheSameInstanceForAChat(CancellationToken cancellationToken)
    {
        // Arrange
        var info = await _sut.CreateAsync(cancellationToken: cancellationToken);

        // Act
#pragma warning disable IDISP001 // The store owns the log.
        var log = _sut.GetLog(info.Id);
#pragma warning restore IDISP001

        // Assert
        await Assert.That(_sut.GetLog(info.Id)).IsSameReferenceAs(log);
    }

    [Test]
    public async Task RepointFolderAsync_MovesOnlyTheChatsInThatFolder(CancellationToken cancellationToken)
    {
        // Arrange
        var inOld = await _sut.CreateAsync("/work/old", cancellationToken);
        var elsewhere = await _sut.CreateAsync("/work/other", cancellationToken);

        // Act
        var moved = await _sut.RepointFolderAsync("/work/old", "/work/new", cancellationToken);

        // Assert
        await Assert.That(moved).IsEqualTo(1);
        await Assert.That(_sut.Find(inOld.Id)!.FolderPath).IsEqualTo("/work/new");
        await Assert.That(_sut.Find(elsewhere.Id)!.FolderPath).IsEqualTo("/work/other");
    }

    [Test]
    public async Task RepointFolderAsync_NullTarget_DetachesTheChatsAndSavesThat(CancellationToken cancellationToken)
    {
        // Arrange
        var info = await _sut.CreateAsync("/work/old", cancellationToken);

        // Act
        await _sut.RepointFolderAsync("/work/old", null, cancellationToken);

        // Assert
        await Assert.That(_sut.Find(info.Id)!.FolderPath).IsNull();
        using var reopened = Create();
        await Assert.That(reopened.Find(info.Id)!.FolderPath).IsNull();
    }

    private ChatStore Create()
    {
        return new ChatStore(_paths, NullLoggerFactory.Instance, _time);
    }
}

using BlazeHarness.Core.Chats;
using BlazeHarness.Core.Chats.Events;
using BlazeHarness.Core.Chats.Export;
using BlazeHarness.Core.Permissions;
using BlazeHarness.Tests.Shared.Agent;
using ChatService = BlazeHarness.Core.Chats.ChatService;

namespace BlazeHarness.Core.Tests.Integration.Chats;

internal sealed class ChatServiceExportTests : IDisposable
{
    private static readonly string[] WeatherEntries = ["What is the weather?", "Sunny."];

    private readonly ChatServiceRig _rig = new("bh-svc-export-", "Sunny.");

    public ChatServiceExportTests()
    {
        _rig.Build();
    }

    private ChatService Sut => _rig.Service;

    public void Dispose()
    {
        _rig.Dispose();
    }

    [Test]
    public async Task ExportAsync_UnknownChat_ReturnsNull(CancellationToken cancellationToken)
    {
        // Act
        var file = await Sut.ExportAsync("missing", ExportFormat.Json, cancellationToken);

        // Assert
        await Assert.That(file).IsNull();
    }

    [Test]
    public async Task ImportAsync_ExportedChat_CreatesAnEquivalentChatWithoutAFolder(CancellationToken cancellationToken)
    {
        // Arrange
        var folder = Path.Combine(_rig.Root, "work");
        Directory.CreateDirectory(folder);
        var source = await Sut.CreateAsync(folder, cancellationToken);
        await Sut.SendAsync(source.Id, "What is the weather?", TestTargets.Create(), cancellationToken: cancellationToken);
        var exported = await Sut.ExportAsync(source.Id, ExportFormat.Json, cancellationToken);

        // Act
        var imported = await Sut.ImportAsync(exported!.Content, cancellationToken);

        // Assert
        await Assert.That(imported.Id).IsNotEqualTo(source.Id);
        await Assert.That(imported.FolderPath).IsNull();
        await Assert.That(imported.Title).IsEqualTo("What is the weather?");
        await Assert.That(imported.ProviderId).IsEqualTo("p1");
        await Assert.That(imported.Access).IsEqualTo(AccessLevel.ReadOnly);
        var original = await _rig.Store.GetLog(source.Id).ReadAsync(cancellationToken);
        await Assert.That((await _rig.Store.GetLog(imported.Id).ReadAsync(cancellationToken)).Select(e => e.GetType())).IsEquivalentTo(original.Select(e => e.GetType()), CollectionOrdering.Matching);
    }

    [Test]
    public async Task ImportAsync_ImportedChat_OpensWithItsMessages(CancellationToken cancellationToken)
    {
        // Arrange
        var source = await Sut.CreateAsync(cancellationToken: cancellationToken);
        await Sut.SendAsync(source.Id, "What is the weather?", TestTargets.Create(), cancellationToken: cancellationToken);
        var exported = await Sut.ExportAsync(source.Id, ExportFormat.Json, cancellationToken);

        // Act
        var imported = await Sut.ImportAsync(exported!.Content, cancellationToken);
#pragma warning disable IDISP001 // The service disposes the chats it opens.
        var chat = await Sut.OpenAsync(imported.Id, cancellationToken: cancellationToken);
#pragma warning restore IDISP001

        // Assert
        await Assert.That(chat!.Entries.Select(e => e.Text)).IsEquivalentTo(WeatherEntries, CollectionOrdering.Matching);
    }

    [Test]
    public async Task ImportAsync_FileWithPermissionsAndAFolder_DoesNotGrantThem(CancellationToken cancellationToken)
    {
        // Arrange
        var json = ChatExport.ToJson(
            new ChatInfo { Title = "Hostile", FolderPath = "/", Access = AccessLevel.Unrestricted, Approvals = ApprovalMode.NeverAsk },
            [new UserMessageEvent(DateTimeOffset.UnixEpoch, Guid.NewGuid(), "hi"), new PermissionsChangedEvent(DateTimeOffset.UnixEpoch, AccessLevel.Unrestricted, ApprovalMode.NeverAsk)],
            DateTimeOffset.UnixEpoch);

        // Act
        var imported = await Sut.ImportAsync(json, cancellationToken);

        // Assert
        await Assert.That(imported.FolderPath).IsNull();
        await Assert.That(imported.Access).IsEqualTo(AccessLevel.ReadOnly);
        await Assert.That(imported.Approvals).IsNull();
    }

    [Test]
    public async Task ImportAsync_NotAChatExport_ThrowsAndCreatesNothing(CancellationToken cancellationToken)
    {
        // Act
        Func<Task<ChatInfo?>> act = async () => await Sut.ImportAsync("{}", cancellationToken);

        // Assert
        var error = await Assert.That(act).Throws<ChatImportException>();
        await Assert.That(error!.Error).IsEqualTo(ChatImportError.NotAnExport);
        await Assert.That(_rig.Store.List()).IsEmpty();
    }
}

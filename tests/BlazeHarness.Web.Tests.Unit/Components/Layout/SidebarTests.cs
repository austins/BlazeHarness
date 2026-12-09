using BlazeHarness.Core.Chats;
using BlazeHarness.Core.Folders;
using BlazeHarness.Web.Components.Layout;
using BlazeHarness.Web.Services;

namespace BlazeHarness.Web.Tests.Unit.Components.Layout;

internal sealed class SidebarTests
{
    [Test]
    public async Task SortFolders_ByName_OrdersAlphabeticallyIgnoringCase()
    {
        // Arrange
        var t1 = new DateTimeOffset(2026, 4, 1, 10, 0, 0, TimeSpan.Zero);
        var folders = new[]
        {
            new FolderInfo { Path = "/zeta", Name = "zeta", LastOpenedAt = t1.AddHours(3) },
            new FolderInfo { Path = "/Alpha", Name = "Alpha", LastOpenedAt = t1.AddHours(1) },
            new FolderInfo { Path = "/beta", Name = "beta", LastOpenedAt = t1.AddHours(2) },
        };
        var inFolder = folders.ToDictionary(f => f.Path, _ => new List<ChatInfo>(), FolderPaths.Comparer);

        // Act
        var sorted = Sidebar.SortFolders(folders, inFolder, ChatSortOrder.Name);

        // Assert
        await Assert.That(sorted.Select(f => f.Name)).IsEquivalentTo(["Alpha", "beta", "zeta"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task SortFolders_ByUpdated_UsesNewestChatOrLastOpened()
    {
        // Arrange
        var t1 = new DateTimeOffset(2026, 4, 1, 10, 0, 0, TimeSpan.Zero);
        var folders = new[]
        {
            new FolderInfo { Path = "/old-with-fresh-chat", Name = "Alpha", LastOpenedAt = t1 },
            new FolderInfo { Path = "/recent-empty", Name = "Beta", LastOpenedAt = t1.AddHours(2) },
            new FolderInfo { Path = "/oldest", Name = "Gamma", LastOpenedAt = t1.AddHours(1) },
        };
        var inFolder = new Dictionary<string, List<ChatInfo>>(FolderPaths.Comparer)
        {
            ["/old-with-fresh-chat"] = [new ChatInfo { Id = "c1", UpdatedAt = t1.AddHours(5) }],
            ["/recent-empty"] = [],
            ["/oldest"] = [new ChatInfo { Id = "c2", UpdatedAt = t1.AddMinutes(30) }],
        };

        // Act
        var sorted = Sidebar.SortFolders(folders, inFolder, ChatSortOrder.Updated);

        // Assert
        await Assert.That(sorted.Select(f => f.Name)).IsEquivalentTo(["Alpha", "Beta", "Gamma"], CollectionOrdering.Matching);
    }
}

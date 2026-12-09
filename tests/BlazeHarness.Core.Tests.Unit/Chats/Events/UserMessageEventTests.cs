using BlazeHarness.Core.Chats.Events;
using BlazeHarness.Core.Config;
using System.Text.Json;

namespace BlazeHarness.Core.Tests.Unit.Chats.Events;

internal sealed class UserMessageEventTests
{
    private static readonly Guid Id = Guid.Parse("11111111-1111-1111-1111-111111111111");

    [Test]
    public async Task Serialize_WithSteerOrigin_WritesItAsAString()
    {
        // Arrange
        ChatEvent sut = new UserMessageEvent(DateTimeOffset.UnixEpoch, Id, "hi", null, UserMessageOrigin.Steer);

        // Act
        var json = JsonSerializer.Serialize(sut, JsonDefaults.Compact);

        // Assert
        await Assert.That(json).Contains("\"origin\":\"steer\"");
    }

    [Test]
    public async Task Serialize_WithoutOrigin_LeavesItOut()
    {
        // Arrange
        ChatEvent sut = new UserMessageEvent(DateTimeOffset.UnixEpoch, Id, "hi");

        // Act
        var json = JsonSerializer.Serialize(sut, JsonDefaults.Compact);

        // Assert
        await Assert.That(json).DoesNotContain("origin");
    }

    [Test]
    public async Task Deserialize_WithSteerOrigin_ReadsItBack()
    {
        // Arrange
        ChatEvent original = new UserMessageEvent(DateTimeOffset.UnixEpoch, Id, "hi", null, UserMessageOrigin.Steer);
        var json = JsonSerializer.Serialize(original, JsonDefaults.Compact);

        // Act
        var sut = JsonSerializer.Deserialize<ChatEvent>(json, JsonDefaults.Compact);

        // Assert
        await Assert.That(sut).IsTypeOf<UserMessageEvent>();
        await Assert.That(((UserMessageEvent)sut!).Origin).IsEqualTo(UserMessageOrigin.Steer);
    }

    [Test]
    public async Task Deserialize_LineFromBeforeOriginExisted_LoadsWithNoOrigin()
    {
        // Arrange
        const string json = """{"type":"user","at":"1970-01-01T00:00:00+00:00","entryId":"11111111-1111-1111-1111-111111111111","text":"hi"}""";

        // Act
        var sut = JsonSerializer.Deserialize<ChatEvent>(json, JsonDefaults.Compact);

        // Assert
        await Assert.That(sut).IsTypeOf<UserMessageEvent>();
        var user = (UserMessageEvent)sut!;
        await Assert.That(user.Text).IsEqualTo("hi");
        await Assert.That(user.Origin).IsNull();
    }
}

using BlazeHarness.Core.Chats.Events;
using BlazeHarness.Core.Config;
using System.Text.Json;

namespace BlazeHarness.Core.Tests.Unit.Chats.Events;

internal sealed class UserMessageOriginConverterTests
{
    private const string Prefix = """{"type":"user","at":"1970-01-01T00:00:00+00:00","entryId":"11111111-1111-1111-1111-111111111111","text":"hi","origin":""";

    [Test]
    public async Task Serialize_SteerOrigin_WritesItsCamelCaseName()
    {
        // Arrange
        ChatEvent sut = new UserMessageEvent(DateTimeOffset.UnixEpoch, Guid.NewGuid(), "hi", null, UserMessageOrigin.Steer);

        // Act
        var json = JsonSerializer.Serialize(sut, JsonDefaults.Compact);

        // Assert
        await Assert.That(json).Contains("\"origin\":\"steer\"");
    }

    [Test]
    [Arguments("\"steer\"", UserMessageOrigin.Steer)]
    [Arguments("\"futureOrigin\"", UserMessageOrigin.Unknown)]
    [Arguments("\"99\"", UserMessageOrigin.Unknown)]
    public async Task Deserialize_OriginName_ReadsItOrFallsBackToUnknown(string origin, UserMessageOrigin expected)
    {
        // Act
        var sut = JsonSerializer.Deserialize<ChatEvent>(Prefix + origin + "}", JsonDefaults.Compact);

        // Assert
        await Assert.That(sut).IsTypeOf<UserMessageEvent>();
        await Assert.That(((UserMessageEvent)sut!).Origin).IsEqualTo(expected);
    }

    [Test]
    public async Task Deserialize_OriginThatIsNotAName_Throws()
    {
        // Act
        var act = () => JsonSerializer.Deserialize<ChatEvent>(Prefix + "5}", JsonDefaults.Compact);

        // Assert
        await Assert.That(act).Throws<JsonException>();
    }
}

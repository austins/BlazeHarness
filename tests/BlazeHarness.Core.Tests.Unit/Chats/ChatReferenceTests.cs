using BlazeHarness.Core.Chats;

namespace BlazeHarness.Core.Tests.Unit.Chats;

internal sealed class ChatReferenceTests
{
    [Test]
    public async Task IdOf_FormattedReference_ReturnsTheId()
    {
        // Act
        var id = ChatReference.IdOf(ChatReference.Format("0123abcd"));

        // Assert
        await Assert.That(id).IsEqualTo("0123abcd");
    }

    [Test]
    [Arguments("  chat:abc  ", "abc")]
    [Arguments("abc", "abc")]
    public async Task IdOf_PaddedOrBareText_ReturnsTheId(string text, string expected)
    {
        // Act
        var id = ChatReference.IdOf(text);

        // Assert
        await Assert.That(id).IsEqualTo(expected);
    }
}

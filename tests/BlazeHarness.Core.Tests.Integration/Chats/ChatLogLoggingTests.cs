using BlazeHarness.Tests.Shared;
using ChatLog = BlazeHarness.Core.Chats.ChatLog;

namespace BlazeHarness.Core.Tests.Integration.Chats;

internal sealed class ChatLogLoggingTests : IDisposable
{
    private const string Secret = "sk-SECRET-conversation-text";

    private readonly TempFolder _temp = new("bh-log-leak-");

    [Test]
    public async Task ReadAsync_CorruptLineHoldingPrivateText_LogsWithoutTheText(CancellationToken cancellationToken)
    {
        // Arrange
        var path = Path.Combine(_temp.Root, "messages.jsonl");
        await File.WriteAllTextAsync(path, $$"""{"type":"user","text":"{{Secret}}" nope""" + "\n", cancellationToken);
        var logger = Mock.Logger<ChatLog>();
        using var sut = new ChatLog(path, logger);

        // Act
        var events = await sut.ReadAsync(cancellationToken);

        // Assert
        await Assert.That(events).IsEmpty();
        await Assert.That(logger.Entries).IsNotEmpty();
        await Assert.That(logger.Entries).All(e => !e.Message.Contains(Secret, StringComparison.Ordinal) && (e.Exception == null || !e.Exception.ToString().Contains(Secret, StringComparison.Ordinal)));
    }

    public void Dispose()
    {
        _temp.Dispose();
    }
}

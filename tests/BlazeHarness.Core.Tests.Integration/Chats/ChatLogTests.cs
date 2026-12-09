using BlazeHarness.Core.Agent;
using BlazeHarness.Core.Agent.Events;
using BlazeHarness.Core.Chats.Events;
using BlazeHarness.Core.Tests.Integration.Config;
using BlazeHarness.Tests.Shared;
using Microsoft.Extensions.Logging.Abstractions;
using ChatLog = BlazeHarness.Core.Chats.ChatLog;

namespace BlazeHarness.Core.Tests.Integration.Chats;

internal sealed class ChatLogTests : IDisposable
{
    private readonly TempFolder _temp = new("bh-log-");
    private readonly string _path;
    private readonly ChatLog _sut;

    public ChatLogTests()
    {
        _path = Path.Combine(_temp.Root, "messages.jsonl");
        _sut = new ChatLog(_path, NullLogger.Instance);
    }

    public void Dispose()
    {
        _sut.Dispose();
        _temp.Dispose();
    }

    [Test]
    public async Task ReadAsync_NoFile_ReturnsNoEvents(CancellationToken cancellationToken)
    {
        // Act
        var events = await _sut.ReadAsync(cancellationToken);

        // Assert
        await Assert.That(events).IsEmpty();
    }

    [Test]
    public async Task AppendAsync_ThenRead_RoundTripsEveryEventType(CancellationToken cancellationToken)
    {
        // Arrange
        var at = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        var user = Guid.NewGuid();
        var reply = Guid.NewGuid();
        ChatEvent[] written =
        [
            new UserMessageEvent(at, user, "Hello\nworld \"quoted\" ✓"),
            new AssistantStartEvent(at, reply, "Local · fast"),
            new AssistantDeltaEvent(at, reply, "Hi", "thinking"),
            new AssistantEndEvent(at, reply, EntryStatus.Done, null, new UsageReported(12, 40, 3)),
            new CompactionEvent(at, Guid.NewGuid(), reply, "Summary\nof \"it\"", 9000, 700),
            new ContextTrimEvent(at, Guid.NewGuid(), reply, 9000, 4000),
            new RewindEvent(at, user),
        ];

        // Act
        await _sut.AppendAsync(written, cancellationToken);
        var read = await _sut.ReadAsync(cancellationToken);

        // Assert
        await Assert.That(read).IsEquivalentTo(written, CollectionOrdering.Matching);
        await Assert.That(await File.ReadAllLinesAsync(_path, cancellationToken)).Count().IsEqualTo(7);
        await new FileInfo(_path).ShouldBeOwnerOnly();
    }

    [Test]
    [Arguments("{\"at\":\"2026-01-02T03:04:05+00:00\",\"text\":\"no type\"}")]
    [Arguments("{\"type\":\"from-the-future\",\"at\":\"2026-01-02T03:04:05+00:00\"}")]
    public async Task ReadAsync_LineWithMissingOrUnknownType_SkipsItAndKeepsTheRest(string line, CancellationToken cancellationToken)
    {
        // Arrange
        var id = Guid.NewGuid();
        await _sut.AppendAsync([new UserMessageEvent(DateTimeOffset.UnixEpoch, id, "kept")], cancellationToken);
        await File.AppendAllTextAsync(_path, line + "\n", cancellationToken);

        // Act
        var read = await _sut.ReadAsync(cancellationToken);

        // Assert
        var single = await Assert.That(read).HasSingleItem();
        await Assert.That(single).IsTypeOf<UserMessageEvent>();
        await Assert.That(((UserMessageEvent)single).EntryId).IsEqualTo(id);
    }

    [Test]
    public async Task ReadAsync_TruncatedLastLine_SkipsItAndKeepsTheRest(CancellationToken cancellationToken)
    {
        // Arrange
        var id = Guid.NewGuid();
        await _sut.AppendAsync([new UserMessageEvent(DateTimeOffset.UnixEpoch, id, "kept")], cancellationToken);
        await File.AppendAllTextAsync(_path, "{\"type\":\"user\",\"at\":\"2026-01", cancellationToken);

        // Act
        var read = await _sut.ReadAsync(cancellationToken);

        // Assert
        var single = await Assert.That(read).HasSingleItem();
        await Assert.That(single).IsTypeOf<UserMessageEvent>();
        await Assert.That(((UserMessageEvent)single).Text).IsEqualTo("kept");
    }

    [Test]
    public async Task AppendAsync_AfterTruncatedLine_StartsOnAFreshLine(CancellationToken cancellationToken)
    {
        // Arrange
        Directory.CreateDirectory(_temp.Root);
        await File.WriteAllTextAsync(_path, "{\"type\":\"user\",\"at\":\"2026-01", cancellationToken);

        // Act
        await _sut.AppendAsync([new UserMessageEvent(DateTimeOffset.UnixEpoch, Guid.NewGuid(), "after")], cancellationToken);
        var read = await _sut.ReadAsync(cancellationToken);

        // Assert
        var single = await Assert.That(read).HasSingleItem();
        await Assert.That(single).IsTypeOf<UserMessageEvent>();
        await Assert.That(((UserMessageEvent)single).Text).IsEqualTo("after");
    }

    [Test]
    public async Task AppendAsync_Concurrent_NeverInterleavesLines(CancellationToken cancellationToken)
    {
        // Arrange
        var reply = Guid.NewGuid();

        // Act
        await Task.WhenAll(Enumerable.Range(0, 40).Select(i =>
            _sut.AppendAsync([new AssistantDeltaEvent(DateTimeOffset.UnixEpoch, reply, new string('x', 2000) + i, string.Empty)], cancellationToken)));
        var read = await _sut.ReadAsync(cancellationToken);

        // Assert
        await Assert.That(read).Count().IsEqualTo(40);
    }

    [Test]
    public async Task AppendAsync_LongToolResult_KeepsOnlyAPreviewInTheLog(CancellationToken cancellationToken)
    {
        // Arrange
        var output = new string('x', ChatLog.OutputFileThreshold + 1);

        // Act
        await _sut.AppendAsync([new ToolResultEvent(DateTimeOffset.UnixEpoch, Guid.NewGuid(), "c1", ToolCallStatus.Succeeded, output)], cancellationToken);

        // Assert
        await Assert.That((await File.ReadAllTextAsync(_path, cancellationToken)).Length).IsLessThan(2_000);
        var saved = await Assert.That(Directory.GetFiles(Path.Combine(_temp.Root, ChatLog.OutputsFolder))).HasSingleItem();
        await Assert.That(await File.ReadAllTextAsync(saved, cancellationToken)).IsEqualTo(output);
        await new FileInfo(saved).ShouldBeOwnerOnly();
    }

    [Test]
    public async Task ReadAsync_LongToolResult_ReturnsTheWholeText(CancellationToken cancellationToken)
    {
        // Arrange
        var output = string.Concat(Enumerable.Range(0, 3_000).Select(i => $"line {i}\n"));
        await _sut.AppendAsync([new ToolResultEvent(DateTimeOffset.UnixEpoch, Guid.NewGuid(), "c1", ToolCallStatus.Failed, output)], cancellationToken);

        // Act
        var read = await _sut.ReadAsync(cancellationToken);

        // Assert
        var single = await Assert.That(read).HasSingleItem();
        await Assert.That(single).IsTypeOf<ToolResultEvent>();
        var result = (ToolResultEvent)single;
        await Assert.That(result.Output).IsEqualTo(output);
        await Assert.That(result.Status).IsEqualTo(ToolCallStatus.Failed);
    }

    [Test]
    public async Task AppendAsync_ShortToolResult_StaysInTheLog(CancellationToken cancellationToken)
    {
        // Act
        await _sut.AppendAsync([new ToolResultEvent(DateTimeOffset.UnixEpoch, Guid.NewGuid(), "c1", ToolCallStatus.Succeeded, new string('x', ChatLog.OutputFileThreshold))], cancellationToken);

        // Assert
        await Assert.That(Directory.Exists(Path.Combine(_temp.Root, ChatLog.OutputsFolder))).IsFalse();
    }

    [Test]
    public async Task ReadAsync_SavedOutputMissing_ReturnsThePreviewWithANote(CancellationToken cancellationToken)
    {
        // Arrange
        await _sut.AppendAsync([new ToolResultEvent(DateTimeOffset.UnixEpoch, Guid.NewGuid(), "c1", ToolCallStatus.Succeeded, new string('x', ChatLog.OutputFileThreshold + 1))], cancellationToken);
        Directory.Delete(Path.Combine(_temp.Root, ChatLog.OutputsFolder), recursive: true);

        // Act
        var read = await _sut.ReadAsync(cancellationToken);

        // Assert
        var single = await Assert.That(read).HasSingleItem();
        await Assert.That(single).IsTypeOf<ToolResultEvent>();
        await Assert.That(((ToolResultEvent)single).Output).EndsWith("could not be read.]");
    }

    [Test]
    public async Task ReadAsync_OutputFileNamePointsOutsideTheFolder_IsNotRead(CancellationToken cancellationToken)
    {
        // Arrange
        Directory.CreateDirectory(_temp.Root);
        await File.WriteAllTextAsync(Path.Combine(_temp.Root, "secret.txt"), "secret", cancellationToken);
        await _sut.AppendAsync([new ToolResultEvent(DateTimeOffset.UnixEpoch, Guid.NewGuid(), "c1", ToolCallStatus.Succeeded, "preview", "../secret.txt")], cancellationToken);

        // Act
        var read = await _sut.ReadAsync(cancellationToken);

        // Assert
        var single = await Assert.That(read).HasSingleItem();
        await Assert.That(single).IsTypeOf<ToolResultEvent>();
        await Assert.That(((ToolResultEvent)single).Output).IsEqualTo("preview");
    }
}

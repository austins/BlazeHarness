using BlazeHarness.Core.Agent;
using BlazeHarness.Core.Chats.Events;
using BlazeHarness.Core.Compaction;
using BlazeHarness.Core.Providers;
using BlazeHarness.Core.Tools;
using BlazeHarness.Core.Tools.Files;
using BlazeHarness.Tests.Shared;
using BlazeHarness.Tests.Shared.Agent;
using BlazeHarness.Tests.Shared.Chats;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Time.Testing;

namespace BlazeHarness.Core.Tests.Unit.Agent;

internal sealed class ChatCompactionTests
{
    private static readonly string BigRead = new('x', 4_000);

    private readonly RecordingChatLog _log = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
    private int _clientsCreated;

    [Test]
    public async Task CompactAsync_AfterTwoExchanges_PutsAMarkerBeforeTheLastUserMessageAndKeepsTheHistory()
    {
        // Arrange
        using var client = Exchanges("sum");
        using var sut = Create(client);
        await Send(sut, "one", "two");

        // Act
        var compacted = await sut.CompactAsync(TestTargets.Create());

        // Assert
        await Assert.That(compacted).IsTrue();
        await Assert.That(sut.Entries.Select(e => e.Compaction is not null ? "marker" : e.Text)).IsEquivalentTo(["one", "a", "marker", "two", "b"], CollectionOrdering.Matching);
        await Assert.That(sut.Entries[2].Compaction!.Summary).IsEqualTo("sum");
        await Assert.That(sut.GetHistory()).Count().IsEqualTo(4);
    }

    [Test]
    public async Task CompactAsync_ExtractiveMode_MakesNoModelRequestAndNeedsNoClient()
    {
        // Arrange
        using var client = Exchanges();
        using var sut = CreateExtractive(client);
        await Send(sut, "one", "two");
        var clientsBefore = _clientsCreated;

        // Act
        var compacted = await sut.CompactAsync(TestTargets.Create());

        // Assert
        await Assert.That(compacted).IsTrue();
        await Assert.That(_clientsCreated).IsEqualTo(clientsBefore);
        await Assert.That(client.Requests).Count().IsEqualTo(2);
        await Assert.That(sut.Entries[2].Compaction!.Summary).Contains("[Opening asks]");
        await Assert.That(sut.Entries[2].Compaction!.Summary).Contains("- one");
    }

    [Test]
    public async Task CompactAsync_SavesTheCompaction()
    {
        // Arrange
        using var client = Exchanges("sum");
        using var sut = Create(client);
        await Send(sut, "one", "two");

        // Act
        await sut.CompactAsync(TestTargets.Create());

        // Assert
        var saved = _log.Events.OfType<CompactionEvent>().Single();
        await Assert.That(saved.Summary).IsEqualTo("sum");
        await Assert.That(saved.EntryId).IsEqualTo(sut.Entries[2].Id);
        await Assert.That(saved.FirstKeptEntryId).IsEqualTo(sut.Entries[3].Id);
        await Assert.That(saved.At).IsEqualTo(_time.GetUtcNow());
    }

    [Test]
    public async Task SendAsync_AfterCompacting_SendsTheSummaryInsteadOfTheOlderMessages()
    {
        // Arrange
        using var client = Exchanges("sum").Enqueue([ScriptedChatClient.Text("c")]);
        using var sut = Create(client);
        await Send(sut, "one", "two");
        await sut.CompactAsync(TestTargets.Create());

        // Act
        await sut.SendAsync("three", TestTargets.Create());

        // Assert
        var sent = client.Requests[^1];
        await Assert.That(sent.Select(m => m.Text)).Count().IsEqualTo(5);
        await Assert.That(sent[0].Text).Contains("sum");
        await Assert.That(sent.Skip(2).Select(m => m.Text)).IsEquivalentTo(["two", "b", "three"], CollectionOrdering.Matching);
        await Assert.That(sut.GetHistory()).Count().IsEqualTo(6);
    }

    [Test]
    public async Task CompactAsync_OnlyOneExchange_ReturnsFalseAndChangesNothing()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("a")]);
        using var sut = Create(client);
        await sut.SendAsync("one", TestTargets.Create());

        // Act
        var compacted = await sut.CompactAsync(TestTargets.Create());

        // Assert
        await Assert.That(compacted).IsFalse();
        await Assert.That(sut.Entries).Count().IsEqualTo(2);
        await Assert.That(client.Requests).Count().IsEqualTo(1);
    }

    [Test]
    public async Task CompactAsync_NoMessages_ReturnsFalse()
    {
        // Arrange
        using var client = new ScriptedChatClient();
        using var sut = Create(client);

        // Act
        var compacted = await sut.CompactAsync(TestTargets.Create());

        // Assert
        await Assert.That(compacted).IsFalse();
        await Assert.That(sut.CanCompact).IsFalse();
    }

    [Test]
    public async Task CompactAsync_TheModelFails_ThrowsAndLeavesTheConversationAlone()
    {
        // Arrange
        using var client = Exchanges().Enqueue([], new InvalidOperationException("boom"));
        using var sut = Create(client);
        await Send(sut, "one", "two");

        // Act
        var act = async () => await sut.CompactAsync(TestTargets.Create());

        // Assert
        await Assert.That(act).Throws<InvalidOperationException>();
        await Assert.That(sut.Entries).Count().IsEqualTo(4);
        await Assert.That(sut.Entries).All(e => e.Compaction == null);
        await Assert.That(sut.CanCompact).IsTrue();
    }

    [Test]
    public async Task SendAsync_ThePromptGrowsPastTheLimit_CompactsBeforeTheReply()
    {
        // Arrange
        var target = SmallWindow();
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("a")])
            .Enqueue([ScriptedChatClient.Text("sum")])
            .Enqueue([ScriptedChatClient.Text("b")]);
        using var sut = Create(client);
        await sut.SendAsync(new string('x', 800), target);

        // Act
        await sut.SendAsync("two", target);

        // Assert
        await Assert.That(sut.Entries.Select(e => e switch
        {
            { Compaction: not null } => "marker",
            { Text.Length: > 10 } => "long",
            _ => e.Text,
        })).IsEquivalentTo(["long", "marker", "a", "two", "b"], CollectionOrdering.Matching);
        await Assert.That(client.Requests).Count().IsEqualTo(3);
        await Assert.That(client.Requests[2][0].Text).Contains("sum");
        await Assert.That(client.Requests[2].Select(m => m.Text)).DoesNotContain(t => t.Length > 700 && !t.Contains("sum", StringComparison.Ordinal));
        await Assert.That(_log.Events.OfType<CompactionEvent>()).HasSingleItem();
    }

    [Test]
    public async Task Restore_ASavedCompaction_PutsTheMarkerBackAndSendsTheSummary(CancellationToken cancellationToken)
    {
        // Arrange
        using var first = Exchanges("sum");
        using var original = Create(first);
        await Send(original, "one", "two");
        await original.CompactAsync(TestTargets.Create());
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("c")]);
        using var sut = Create(client);

        // Act
        sut.Restore(await _log.ReadAsync(cancellationToken));
        await sut.SendAsync("three", TestTargets.Create());

        // Assert
        await Assert.That(sut.Entries.Select(e => e.Compaction is not null ? "marker" : e.Text)).IsEquivalentTo(["one", "a", "marker", "two", "b", "three", "c"], CollectionOrdering.Matching);
        await Assert.That(sut.Entries[2].Compaction!.Summary).IsEqualTo("sum");
        await Assert.That(client.Requests.Single()[0].Text).Contains("sum");
        await Assert.That(client.Requests.Single()).Count().IsEqualTo(5);
    }

    [Test]
    public async Task RetryAsync_AfterCompacting_KeepsTheCompaction()
    {
        // Arrange
        using var client = Exchanges("sum").Enqueue([], new InvalidOperationException("boom")).Enqueue([ScriptedChatClient.Text("c")]);
        using var sut = Create(client);
        await Send(sut, "one", "two");
        await sut.CompactAsync(TestTargets.Create());
        await sut.SendAsync("three", TestTargets.Create());

        // Act
        await sut.RetryAsync(TestTargets.Create());

        // Assert
        await Assert.That(sut.Entries.Select(e => e.Compaction is not null ? "marker" : e.Text)).IsEquivalentTo(["one", "a", "marker", "two", "b", "three", "c"], CollectionOrdering.Matching);
        await Assert.That(client.Requests[^1][0].Text).Contains("sum");
        await Assert.That(client.Requests[^1].Select(m => m.Text).Skip(2)).IsEquivalentTo(["two", "b", "three"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task EditAsync_AMessageBeforeTheMarker_DropsTheCompaction()
    {
        // Arrange
        using var client = Exchanges("sum").Enqueue([ScriptedChatClient.Text("a2")]);
        using var sut = Create(client);
        await Send(sut, "one", "two");
        await sut.CompactAsync(TestTargets.Create());

        // Act
        await sut.EditAsync(sut.Entries[0].Id, "one!", TestTargets.Create());

        // Assert
        await Assert.That(sut.Entries).All(e => e.Compaction == null);
        await Assert.That(client.Requests[^1].Select(m => m.Text)).IsEquivalentTo(["one!"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task EditAsync_TheFirstKeptMessage_KeepsTheCompaction()
    {
        // Arrange
        using var client = Exchanges("sum").Enqueue([ScriptedChatClient.Text("b2")]);
        using var sut = Create(client);
        await Send(sut, "one", "two");
        await sut.CompactAsync(TestTargets.Create());

        // Act
        await sut.EditAsync(sut.Entries[3].Id, "two!", TestTargets.Create());

        // Assert
        await Assert.That(sut.Entries.Select(e => e.Compaction is not null ? "marker" : e.Text)).IsEquivalentTo(["one", "a", "marker", "two!", "b2"], CollectionOrdering.Matching);
        await Assert.That(client.Requests[^1].Select(m => m.Text).Last()).IsEqualTo("two!");
        await Assert.That(client.Requests[^1][0].Text).Contains("sum");
    }

    [Test]
    public async Task GetContextStatus_AfterAReplyWithUsage_UsesTheReportedPromptSize()
    {
        // Arrange
        var usage = new UsageContent(new UsageDetails { InputTokenCount = 1000, OutputTokenCount = 10, CachedInputTokenCount = 250 });
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("a"), new ChatResponseUpdate(ChatRole.Assistant, [usage])]);
        using var sut = Create(client);
        await sut.SendAsync("one", TestTargets.Create());

        // Act
        var status = sut.GetContextStatus(TestTargets.Create());

        // Assert
        await Assert.That(status.Approximate).IsFalse();
        await Assert.That(status.Tokens).IsBetween(1000, 1020);
        await Assert.That(status.Window).IsEqualTo(8000);
        await Assert.That(status.Limit).IsEqualTo(5600);
        await Assert.That(status.CacheHitRate).IsEqualTo(0.25);
    }

    [Test]
    public async Task GetContextStatus_DuringAReply_UsesTheSizeReportedForItsLastRequest()
    {
        // Arrange
        var usage = new UsageContent(new UsageDetails { InputTokenCount = 50_000, OutputTokenCount = 10 });
        using var client = new ScriptedChatClient([ScriptedChatClient.Call("c0", "read"), new ChatResponseUpdate(ChatRole.Assistant, [usage])])
            .Enqueue([ScriptedChatClient.Text("fin")]);
        var running = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var read = new FakeTool("read", isReadOnly: true, async (_, ct) =>
        {
            running.TrySetResult();
            await release.Task.WaitAsync(TestTimeouts.Default, ct);
            return ToolResult.Ok("x");
        });
        using var sut = Create(client);
        sut.Tools = new ToolSet([read], new ToolContext(Path.GetTempPath()), TimeProvider.System);
        var send = sut.SendAsync("one", TestTargets.Create(contextWindow: 100_000));
        await running.Task.Bounded();

        // Act
        var status = sut.GetContextStatus(TestTargets.Create(contextWindow: 100_000));

        // Assert
        release.SetResult();
        await send.Bounded();
        await Assert.That(status.Approximate).IsFalse();
        await Assert.That(status.Tokens).IsEqualTo(50_000);
    }

    [Test]
    public async Task GetContextStatus_NoUsageReported_IsAnApproximateEstimateWithoutACacheRate()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("a")]);
        using var sut = Create(client);
        await sut.SendAsync(new string('x', 400), TestTargets.Create());

        // Act
        var status = sut.GetContextStatus(TestTargets.Create());

        // Assert
        await Assert.That(status.Approximate).IsTrue();
        await Assert.That(status.Tokens).IsBetween(100, 130);
        await Assert.That(status.CacheHitRate).IsNull();
    }

    [Test]
    public async Task GetContextStatus_NoUsageReported_CountsTheToolDefinitions()
    {
        // Arrange
        using var plainClient = new ScriptedChatClient([ScriptedChatClient.Text("a")]);
        using var toolClient = new ScriptedChatClient([ScriptedChatClient.Text("a")]);
        using var plain = Create(plainClient);
        using var withTools = Create(toolClient);
        withTools.Tools = new ToolSet([new ReadFileTool()], new ToolContext(Path.GetTempPath()), TimeProvider.System);
        await plain.SendAsync("hello", TestTargets.Create());
        await withTools.SendAsync("hello", TestTargets.Create());

        // Act
        var without = plain.GetContextStatus(TestTargets.Create());
        var with = withTools.GetContextStatus(TestTargets.Create());

        // Assert
        await Assert.That(with.Tokens).IsGreaterThan(without.Tokens + 20);
    }

    [Test]
    public async Task GetContextStatus_AfterCompacting_IsEstimatedFromTheSmallerPrompt()
    {
        // Arrange
        var usage = new UsageContent(new UsageDetails { InputTokenCount = 5000, OutputTokenCount = 10 });
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("a"), new ChatResponseUpdate(ChatRole.Assistant, [usage])])
            .Enqueue([ScriptedChatClient.Text("b"), new ChatResponseUpdate(ChatRole.Assistant, [usage])])
            .Enqueue([ScriptedChatClient.Text("sum")]);
        using var sut = Create(client);
        await Send(sut, "one", "two");
        await sut.CompactAsync(TestTargets.Create());

        // Act
        var status = sut.GetContextStatus(TestTargets.Create());

        // Assert
        await Assert.That(status.Approximate).IsTrue();
        await Assert.That(status.Tokens).IsLessThan(150);
    }

    [Test]
    public async Task SendAsync_TheLastReplyReportedAFullPrompt_CompactsAtTheStartOfTheNextReply()
    {
        // Arrange
        var usage = new UsageContent(new UsageDetails { InputTokenCount = 6_000, OutputTokenCount = 10 });
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("a"), new ChatResponseUpdate(ChatRole.Assistant, [usage])])
            .Enqueue([ScriptedChatClient.Text("sum")])
            .Enqueue([ScriptedChatClient.Text("b")]);
        using var sut = Create(client);
        await sut.SendAsync(new string('x', 8_000), TestTargets.Create());

        // Act
        await sut.SendAsync("two", TestTargets.Create());

        // Assert
        await Assert.That(sut.Entries.Any(e => e.Compaction != null)).IsTrue();
        await Assert.That(client.Requests).Count().IsEqualTo(3);
    }

    [Test]
    public async Task SendAsync_OldToolOutputFillsTheWindow_TrimsItAndSavesAMarkerWithoutASummary()
    {
        // Arrange
        using var client = ToolRounds(3);
        using var sut = CreateWithBigReads(client);

        // Act
        await sut.SendAsync("go", ToolWindow());

        // Assert
        var markerEntry = await Assert.That(sut.Entries.Where(e => e.Compaction != null)).HasSingleItem();
        var marker = markerEntry.Compaction!;
        await Assert.That(marker.OutputTrimmed).IsTrue();
        await Assert.That(marker.TokensAfter).IsLessThan(marker.TokensBefore);
        await Assert.That(_log.Events.OfType<ContextTrimEvent>()).HasSingleItem();
        await Assert.That(_log.Events.OfType<CompactionEvent>()).IsEmpty();
        await Assert.That(sut.Entries.SelectMany(e => e.ToolCalls)).All(c => c.Output == BigRead);
        await Assert.That(sut.GetHistory().SelectMany(m => m.Contents.OfType<FunctionResultContent>())).All(r => (string?)r.Result == BigRead);
        await Assert.That(client.Requests[^1].SelectMany(m => m.Contents.OfType<FunctionResultContent>())).Contains(r => OutputStub.IsStub((string?)r.Result));
    }

    [Test]
    public async Task SendAsync_AfterATrim_TheNextRequestKeepsTheSameStubs()
    {
        // Arrange
        using var client = ToolRounds(3).Enqueue([ScriptedChatClient.Text("more")]);
        using var sut = CreateWithBigReads(client);
        await sut.SendAsync("go", ToolWindow());
        var before = client.Requests[^1].SelectMany(m => m.Contents.OfType<FunctionResultContent>()).Select(r => (string?)r.Result).ToList();

        // Act
        await sut.SendAsync("next", ToolWindow());

        // Assert
        var after = client.Requests[^1].SelectMany(m => m.Contents.OfType<FunctionResultContent>()).Select(r => (string?)r.Result).ToList();
        await Assert.That(after.Take(before.Count)).IsEquivalentTo(before, CollectionOrdering.Matching);
        await Assert.That(_log.Events.OfType<ContextTrimEvent>()).HasSingleItem();
    }

    [Test]
    public async Task Restore_ASavedTrim_SendsTheSameRequestAsTheLiveChat(CancellationToken cancellationToken)
    {
        // Arrange
        using var live = ToolRounds(3).Enqueue([ScriptedChatClient.Text("more")]);
        using var original = CreateWithBigReads(live);
        await original.SendAsync("go", ToolWindow());
        var saved = await _log.ReadAsync(cancellationToken);
        using var restoredClient = new ScriptedChatClient([ScriptedChatClient.Text("more")]);
        using var restored = Create(restoredClient);
        restored.Restore(saved);

        // Act
        await original.SendAsync("next", ToolWindow());
        await restored.SendAsync("next", ToolWindow());

        // Assert
        await Assert.That(restored.Entries.Select(e => e.Compaction is not null ? "marker" : e.Text)).IsEquivalentTo(original.Entries.Select(e => e.Compaction is not null ? "marker" : e.Text), CollectionOrdering.Matching);
        await Assert.That(restored.Entries.Single(e => e.Compaction != null).Compaction!.OutputTrimmed).IsTrue();
        await Assert.That(TextOf(restoredClient.Requests[^1])).IsEquivalentTo(TextOf(live.Requests[^1]), CollectionOrdering.Matching);
    }

    [Test]
    public async Task GetContextStatus_AfterATrim_IsEstimatedFromTheSmallerRequest()
    {
        // Arrange
        using var client = ToolRounds(3);
        using var sut = CreateWithBigReads(client);
        await sut.SendAsync("go", ToolWindow());
        var marker = sut.Entries.Single(e => e.Compaction != null).Compaction!;

        // Act
        var status = sut.GetContextStatus(ToolWindow());

        // Assert
        await Assert.That(status.Approximate).IsTrue();
        await Assert.That(status.Tokens).IsLessThan(marker.TokensBefore);
    }

    [Test]
    public async Task CompactAsync_AfterATrim_AddsASummaryMarkerAndKeepsTheTrimMarker()
    {
        // Arrange
        using var client = ToolRounds(3).Enqueue([ScriptedChatClient.Text("sum")]);
        using var sut = CreateWithBigReads(client);
        await sut.SendAsync("go", ToolWindow());

        // Act
        var compacted = await sut.CompactAsync(ToolWindow());

        // Assert
        await Assert.That(compacted).IsTrue();
        await Assert.That(sut.Entries.Where(e => e.Compaction != null).Select(e => e.Compaction!.OutputTrimmed)).IsEquivalentTo([true, false]);
        await Assert.That(_log.Events.OfType<ContextTrimEvent>()).HasSingleItem();
        await Assert.That(_log.Events.OfType<CompactionEvent>()).HasSingleItem();
    }

    private static ChatTarget ToolWindow()
    {
        return TestTargets.Create(contextWindow: 4_000);
    }

    private static ScriptedChatClient ToolRounds(int rounds)
    {
        var client = new ScriptedChatClient([ScriptedChatClient.Call("c0", "read")]);
        for (var i = 1; i < rounds; i++)
        {
            client.Enqueue([ScriptedChatClient.Call("c" + i, "read")]);
        }

        return client.Enqueue([ScriptedChatClient.Text("fin")]);
    }

    private static List<string> TextOf(IEnumerable<ChatMessage> messages)
    {
        return [
            .. messages.Select(m => string.Concat(m.Contents.Select(c => c switch
            {
                TextContent text => text.Text,
                FunctionResultContent result => result.CallId + ":" + result.Result,
                FunctionCallContent call => call.CallId + "=" + call.Name,
                _ => string.Empty,
            }))),
        ];
    }

    private static ChatTarget SmallWindow()
    {
        var model = new ModelConfig { Id = "tiny", ContextWindow = 400 };
        var provider = new ProviderConfig { Id = "p1", DisplayName = "P1", BaseUrl = new Uri("http://localhost/v1"), Models = [model] };
        return new ChatTarget(provider, model, null);
    }

    private static ScriptedChatClient Exchanges(params string[] extra)
    {
        var client = new ScriptedChatClient([ScriptedChatClient.Text("a")]).Enqueue([ScriptedChatClient.Text("b")]);
        foreach (var text in extra)
        {
            client.Enqueue([ScriptedChatClient.Text(text)]);
        }

        return client;
    }

    private static async Task Send(Chat chat, params string[] messages)
    {
        foreach (var message in messages)
        {
            await chat.SendAsync(message, TestTargets.Create());
        }
    }

    private Chat Create(ScriptedChatClient client)
    {
        return new((_, _) => Task.FromResult<IChatClient>(client), _time, _log);
    }

    private Chat CreateWithBigReads(ScriptedChatClient client)
    {
        var read = new FakeTool("read", isReadOnly: true, (_, _) => Task.FromResult(ToolResult.Ok(BigRead)));
        return new Chat((_, _) => Task.FromResult<IChatClient>(client), _time, _log)
        {
            Tools = new ToolSet([read], new ToolContext(Path.GetTempPath()), TimeProvider.System),
        };
    }

    private Chat CreateExtractive(ScriptedChatClient client)
    {
        return new Chat(
            (_, _) =>
            {
                _clientsCreated++;
                return Task.FromResult<IChatClient>(client);
            },
            _time,
            _log)
        {
            CompactionModeSource = () => CompactionMode.Extractive,
        };
    }
}

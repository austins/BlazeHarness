using BlazeHarness.Core.Agent;
using BlazeHarness.Core.Folders;
using BlazeHarness.Core.Providers;
using BlazeHarness.Core.Tools;
using BlazeHarness.Tests.Shared;
using BlazeHarness.Tests.Shared.Agent;
using Microsoft.Extensions.AI;

namespace BlazeHarness.Core.Tests.Unit.Agent;

internal sealed class ChatTests
{
    private static readonly ChatTarget Fast = TestTargets.Create("p1", "fast", null);

    [Test]
    public async Task SendAsync_StreamsReply_AddsEntriesAndHistory()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("Hel"), ScriptedChatClient.Text("lo")]);
        using var sut = CreateChat(client);

        // Act
        await sut.SendAsync("hi", Fast);

        // Assert
        await Assert.That(sut.Entries.Select(e => (e.Role, e.Text, e.Status))).IsEquivalentTo(
            [
                (ChatRole.User, "hi", EntryStatus.Done),
                (ChatRole.Assistant, "Hello", EntryStatus.Done),
            ],
            CollectionOrdering.Matching);
        await Assert.That(sut.GetHistory().Select(m => m.Text)).IsEquivalentTo(["hi", "Hello"], CollectionOrdering.Matching);
        await Assert.That(sut.IsRunning).IsFalse();
        await Assert.That(sut.Entries[1].Label).IsEqualTo("P1 · fast");
    }

    [Test]
    public async Task SendAsync_ReplyWroteCallAsText_EndsThatResponseBeforeTheNextOne()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("<tool_call>x")]).Enqueue([ScriptedChatClient.Text("fine")]);
        using var sut = CreateChat(client);
        sut.Tools = new ToolSet([new FakeTool("read", isReadOnly: true)], new ToolContext(Path.GetTempPath()), TimeProvider.System);

        // Act
        await sut.SendAsync("hi", Fast);

        // Assert
        await Assert.That(sut.Entries.Select(e => (e.Text, e.Status))).IsEquivalentTo(new[] { ("hi", EntryStatus.Done), ("<tool_call>x", EntryStatus.Done), ("fine", EntryStatus.Done) }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task SendAsync_BlankText_DoesNothing()
    {
        // Arrange
        using var client = new ScriptedChatClient();
        using var sut = CreateChat(client);

        // Act
        await sut.SendAsync("   ", Fast);

        // Assert
        await Assert.That(sut.Entries).IsEmpty();
        await Assert.That(client.Requests).IsEmpty();
    }

    [Test]
    public async Task SendAsync_ClientFactoryThrows_MarksReplyFailed()
    {
        // Arrange
        using var sut = new Chat((_, _) => throw new InvalidOperationException("no key"), TimeProvider.System);

        // Act
        await sut.SendAsync("hi", Fast);

        // Assert
        await Assert.That(sut.Entries[1].Status).IsEqualTo(EntryStatus.Failed);
        await Assert.That(sut.Entries[1].Error).IsEqualTo("no key");
        await Assert.That(sut.CanRetry).IsTrue();
        await Assert.That(sut.IsRunning).IsFalse();
    }

    [Test]
    public async Task SendAsync_ClientFactoryThrows_LogsAWarningWithTheExceptionButNotItsMessage()
    {
        // Arrange
        var logger = Mock.Logger<Chat>();
        using var sut = new Chat((_, _) => throw new InvalidOperationException("no key"), TimeProvider.System, logger: logger);

        // Act
        await sut.SendAsync("hi", Fast);

        // Assert
        var entry = await Assert.That(logger.Entries).HasSingleItem();
        await Assert.That(entry.Message).IsEqualTo("A reply failed.");
        await Assert.That(entry.Message).DoesNotContain("no key");
        await Assert.That(entry.Exception).IsTypeOf<InvalidOperationException>();
        await Assert.That(entry.LogLevel).IsEqualTo(LogLevel.Warning);
    }

    [Test]
    public async Task SendAsync_Stopped_KeepsPartialReplyAsCancelled()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("so far")]);
        using var chat = CreateChat(client);
        chat.Changed += (_, _) =>
        {
            if (chat.Entries is [_, { Text: "so far" }])
            {
                chat.Stop();
            }
        };

        // Act
        await chat.SendAsync("hi", Fast);

        // Assert
        await Assert.That(chat.Entries[1].Status).IsEqualTo(EntryStatus.Cancelled);
        await Assert.That(chat.Entries[1].Text).IsEqualTo("so far");
        await Assert.That(chat.CanRetry).IsTrue();
    }

    [Test]
    public async Task RetryAsync_AfterFailure_DropsPartialReplyAndUsesNewTarget()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("par")], new InvalidOperationException("boom"))
            .Enqueue([ScriptedChatClient.Text("full answer")]);
        var targets = new List<string>();
        using var sut = CreateChat(client, t => targets.Add(t.Model.Id));
        await sut.SendAsync("hi", Fast);

        // Act
        await sut.RetryAsync(TestTargets.Create("p2", "smart", ThinkingLevel.High));

        // Assert
        await Assert.That(sut.Entries.Select(e => e.Text)).IsEquivalentTo(["hi", "full answer"], CollectionOrdering.Matching);
        await Assert.That(sut.Entries[1].Status).IsEqualTo(EntryStatus.Done);
        await Assert.That(sut.Entries[1].Label).IsEqualTo("P2 · smart · high");
        await Assert.That(sut.GetHistory().Select(m => m.Text)).IsEquivalentTo(["hi", "full answer"], CollectionOrdering.Matching);
        await Assert.That(client.Requests[1].Select(m => m.Text)).IsEquivalentTo(["hi"], CollectionOrdering.Matching);
        await Assert.That(targets).IsEquivalentTo(["fast", "smart"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task SendAsync_WithProjectContext_SendsItAsASystemMessageAndKeepsItOutOfHistory()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("ok")]);
        using var sut = CreateChat(client);
        sut.Project = new ProjectContext("/work/app", [new ProjectFile("/work/app/AGENTS.md", "Use tabs.", false)]);

        // Act
        await sut.SendAsync("hi", Fast);

        // Assert
        await Assert.That(client.Requests).HasSingleItem();
        await Assert.That(client.Requests[0].Select(m => m.Role)).IsEquivalentTo(new[] { ChatRole.System, ChatRole.User }, CollectionOrdering.Matching);
        await Assert.That(client.Requests[0][0].Text).Contains("Use tabs.");
        await Assert.That(client.Requests[0][0].Text).Contains("/work/app/AGENTS.md");
        await Assert.That(sut.GetHistory().Select(m => m.Role)).IsEquivalentTo(new[] { ChatRole.User, ChatRole.Assistant }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task SendAsync_WithCustomInstructions_SendsThemAfterTheBasePromptAndBeforeTheProject()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("ok")]);
        using var sut = CreateChat(client);
        sut.UseTools(null, "Base prompt.");
        sut.CustomInstructionsSource = () => "Reply briefly.";
        sut.Project = new ProjectContext("/work/app", [new ProjectFile("/work/app/AGENTS.md", "Use tabs.", false)]);

        // Act
        await sut.SendAsync("hi", Fast);

        // Assert
        var system = client.Requests[0][0].Text;
        await Assert.That(system).Contains("Reply briefly.");
        await Assert.That(system.IndexOf("Base prompt.", StringComparison.Ordinal)).IsLessThan(system.IndexOf("Reply briefly.", StringComparison.Ordinal));
        await Assert.That(system.IndexOf("Reply briefly.", StringComparison.Ordinal)).IsLessThan(system.IndexOf("Use tabs.", StringComparison.Ordinal));
        await Assert.That(sut.GetHistory().Select(m => m.Role)).IsEquivalentTo(new[] { ChatRole.User, ChatRole.Assistant }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task SendAsync_CustomInstructionsChangeBetweenReplies_TheNextReplyUsesTheNewText()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("one")]).Enqueue([ScriptedChatClient.Text("two")]);
        using var sut = CreateChat(client);
        string? instructions = "First.";
        sut.CustomInstructionsSource = () => instructions;
        await sut.SendAsync("a", Fast);

        // Act
        instructions = null;
        await sut.SendAsync("b", Fast);

        // Assert
        await Assert.That(client.Requests[0][0].Text).Contains("First.");
        await Assert.That(client.Requests[1].Select(m => m.Role)).DoesNotContain(ChatRole.System);
    }

    [Test]
    public async Task SendAsync_WithoutProjectContext_SendsNoSystemMessage()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("ok")]);
        using var sut = CreateChat(client);

        // Act
        await sut.SendAsync("hi", Fast);

        // Assert
        await Assert.That(client.Requests[0].Select(m => m.Role)).IsEquivalentTo(new[] { ChatRole.User }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task RetryAsync_AfterSuccess_DoesNothing()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("ok")]);
        using var sut = CreateChat(client);
        await sut.SendAsync("hi", Fast);

        // Act
        await sut.RetryAsync(Fast);

        // Assert
        await Assert.That(sut.Entries).Count().IsEqualTo(2);
        await Assert.That(client.Requests).HasSingleItem();
    }

    [Test]
    public async Task EditAsync_MiddleMessage_DropsItAndEverythingAfterAndAsksAgain()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("one")])
            .Enqueue([ScriptedChatClient.Text("two")])
            .Enqueue([ScriptedChatClient.Text("three")])
            .Enqueue([ScriptedChatClient.Text("new two")]);
        using var sut = CreateChat(client);
        await sut.SendAsync("a", Fast);
        await sut.SendAsync("b", Fast);
        await sut.SendAsync("c", Fast);
        var second = sut.Entries[2].Id;

        // Act
        await sut.EditAsync(second, "b2", TestTargets.Create("p2", "smart", null));

        // Assert
        await Assert.That(sut.Entries.Select(e => e.Text)).IsEquivalentTo(["a", "one", "b2", "new two"], CollectionOrdering.Matching);
        await Assert.That(sut.GetHistory().Select(m => m.Text)).IsEquivalentTo(["a", "one", "b2", "new two"], CollectionOrdering.Matching);
        await Assert.That(client.Requests[3].Select(m => m.Text)).IsEquivalentTo(["a", "one", "b2"], CollectionOrdering.Matching);
        await Assert.That(sut.Entries[3].Label).IsEqualTo("P2 · smart");
    }

    [Test]
    public async Task EditAsync_FirstMessage_RestartsTheConversation()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("one")])
            .Enqueue([ScriptedChatClient.Text("two")])
            .Enqueue([ScriptedChatClient.Text("fresh")]);
        using var sut = CreateChat(client);
        await sut.SendAsync("a", Fast);
        await sut.SendAsync("b", Fast);

        // Act
        await sut.EditAsync(sut.Entries[0].Id, "a2", Fast);

        // Assert
        await Assert.That(sut.Entries.Select(e => e.Text)).IsEquivalentTo(["a2", "fresh"], CollectionOrdering.Matching);
        await Assert.That(client.Requests[2].Select(m => m.Text)).IsEquivalentTo(["a2"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task EditAsync_AfterAFailedReplyWithNoText_KeepsHistoryAligned()
    {
        // Arrange
        using var client = new ScriptedChatClient([], new InvalidOperationException("boom"))
            .Enqueue([ScriptedChatClient.Text("one")])
            .Enqueue([ScriptedChatClient.Text("fixed")]);
        using var sut = CreateChat(client);
        await sut.SendAsync("a", Fast);
        await sut.SendAsync("b", Fast);

        // Act
        await sut.EditAsync(sut.Entries[2].Id, "b2", Fast);

        // Assert
        await Assert.That(sut.GetHistory().Select(m => m.Role)).IsEquivalentTo(new[] { ChatRole.User, ChatRole.Assistant, ChatRole.User, ChatRole.Assistant }, CollectionOrdering.Matching);
        await Assert.That(sut.GetHistory().Select(m => m.Text)).IsEquivalentTo(["a", "(No reply was produced.)", "b2", "fixed"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task SendAsync_AfterAReplyThatFailedWithNoText_NeverSendsTwoUserMessagesInARow()
    {
        // Arrange
        using var client = new ScriptedChatClient([], new InvalidOperationException("boom")).Enqueue([ScriptedChatClient.Text("ok")]);
        using var sut = CreateChat(client);
        await sut.SendAsync("a", Fast);

        // Act
        await sut.SendAsync("b", Fast);

        // Assert
        await Assert.That(client.Requests[^1].Select(m => m.Role)).IsEquivalentTo(new[] { ChatRole.User, ChatRole.Assistant, ChatRole.User }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task RetryAsync_AfterAReplyThatFailedWithNoText_LeavesNoPlaceholderBehind()
    {
        // Arrange
        using var client = new ScriptedChatClient([], new InvalidOperationException("boom")).Enqueue([ScriptedChatClient.Text("ok")]);
        using var sut = CreateChat(client);
        await sut.SendAsync("a", Fast);

        // Act
        await sut.RetryAsync(Fast);

        // Assert
        await Assert.That(sut.GetHistory().Select(m => m.Text)).IsEquivalentTo(["a", "ok"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task EditAsync_AssistantMessageOrUnknownId_DoesNothing()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("one")]);
        using var sut = CreateChat(client);
        await sut.SendAsync("a", Fast);

        // Act
        await sut.EditAsync(sut.Entries[1].Id, "x", Fast);
        await sut.EditAsync(Guid.NewGuid(), "x", Fast);

        // Assert
        await Assert.That(sut.Entries.Select(e => e.Text)).IsEquivalentTo(["a", "one"], CollectionOrdering.Matching);
        await Assert.That(client.Requests).HasSingleItem();
        await Assert.That(sut.CanEdit(sut.Entries[0].Id)).IsTrue();
        await Assert.That(sut.CanEdit(sut.Entries[1].Id)).IsFalse();
        await Assert.That(sut.CanEdit(Guid.NewGuid())).IsFalse();
    }

    [Test]
    public async Task EditAsync_BlankText_DoesNothing()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("one")]);
        using var sut = CreateChat(client);
        await sut.SendAsync("a", Fast);

        // Act
        await sut.EditAsync(sut.Entries[0].Id, "  ", Fast);

        // Assert
        await Assert.That(sut.Entries.Select(e => e.Text)).IsEquivalentTo(["a", "one"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task SendAsync_ModelChangedBetweenMessages_KeepsHistoryAndLabelsEachReply()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("one")])
            .Enqueue([ScriptedChatClient.Text("two")]);
        using var sut = CreateChat(client);

        // Act
        await sut.SendAsync("a", Fast);
        await sut.SendAsync("b", TestTargets.Create("p2", "smart", ThinkingLevel.Low));

        // Assert
        await Assert.That(client.Requests[1].Select(m => m.Text)).IsEquivalentTo(["a", "one", "b"], CollectionOrdering.Matching);
        await Assert.That(sut.Entries.Where(e => e.Role == ChatRole.Assistant).Select(e => e.Label!))
            .IsEquivalentTo(["P1 · fast", "P2 · smart · low"], CollectionOrdering.Matching);
    }

    private static Chat CreateChat(ScriptedChatClient client, Action<ChatTarget>? onTarget = null)
    {
        return new(
            (target, _) =>
            {
                onTarget?.Invoke(target);
                return Task.FromResult<IChatClient>(client);
            },
            TimeProvider.System);
    }
}

using BlazeHarness.Core.Agent;
using BlazeHarness.Core.Folders;
using BlazeHarness.Core.Providers;
using BlazeHarness.Core.Tools;
using BlazeHarness.Tests.Shared;
using BlazeHarness.Tests.Shared.Agent;
using Microsoft.Extensions.AI;

namespace BlazeHarness.Core.Tests.Unit.Agent;

public sealed class ChatTests
{
    private static readonly ChatTarget Fast = TestTargets.Create("p1", "fast", null);

    [Fact]
    public async Task SendAsync_StreamsReply_AddsEntriesAndHistory()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("Hel"), ScriptedChatClient.Text("lo")]);
        using var sut = CreateChat(client);

        // Act
        await sut.SendAsync("hi", Fast);

        // Assert
        sut.Entries.Select(e => (e.Role, e.Text, e.Status)).Should().Equal(
            (ChatRole.User, "hi", EntryStatus.Done),
            (ChatRole.Assistant, "Hello", EntryStatus.Done));
        sut.GetHistory().Select(m => m.Text).Should().Equal("hi", "Hello");
        sut.IsRunning.Should().BeFalse();
        sut.Entries[1].Label.Should().Be("P1 · fast");
    }

    [Fact]
    public async Task SendAsync_ReplyWroteCallAsText_EndsThatResponseBeforeTheNextOne()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("<tool_call>x")]).Enqueue([ScriptedChatClient.Text("fine")]);
        using var sut = CreateChat(client);
        sut.Tools = new ToolSet([new FakeTool("read", isReadOnly: true)], new ToolContext(Path.GetTempPath()), TimeProvider.System);

        // Act
        await sut.SendAsync("hi", Fast);

        // Assert
        sut.Entries.Select(e => (e.Text, e.Status)).Should().Equal(("hi", EntryStatus.Done), ("<tool_call>x", EntryStatus.Done), ("fine", EntryStatus.Done));
    }

    [Fact]
    public async Task SendAsync_BlankText_DoesNothing()
    {
        // Arrange
        using var client = new ScriptedChatClient();
        using var sut = CreateChat(client);

        // Act
        await sut.SendAsync("   ", Fast);

        // Assert
        sut.Entries.Should().BeEmpty();
        client.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task SendAsync_ClientFactoryThrows_MarksReplyFailed()
    {
        // Arrange
        using var sut = new Chat((_, _) => throw new InvalidOperationException("no key"), TimeProvider.System);

        // Act
        await sut.SendAsync("hi", Fast);

        // Assert
        sut.Entries[1].Status.Should().Be(EntryStatus.Failed);
        sut.Entries[1].Error.Should().Be("no key");
        sut.CanRetry.Should().BeTrue();
        sut.IsRunning.Should().BeFalse();
    }

    [Fact]
    public async Task SendAsync_ClientFactoryThrows_LogsAWarningWithTheExceptionButNotItsMessage()
    {
        // Arrange
        var logger = new LoggerFake<Chat>();
        using var sut = new Chat((_, _) => throw new InvalidOperationException("no key"), TimeProvider.System, logger: logger);

        // Act
        await sut.SendAsync("hi", Fast);

        // Assert
        var entry = logger.Entries.Should().ContainSingle().Subject;
        entry.Message.Should().Be("A reply failed.");
        entry.Message.Should().NotContain("no key");
        entry.Exception.Should().BeOfType<InvalidOperationException>();
        entry.LogLevel.Should().Be(LogLevel.Warning);
    }

    [Fact]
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
        chat.Entries[1].Status.Should().Be(EntryStatus.Cancelled);
        chat.Entries[1].Text.Should().Be("so far");
        chat.CanRetry.Should().BeTrue();
    }

    [Fact]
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
        sut.Entries.Select(e => e.Text).Should().Equal("hi", "full answer");
        sut.Entries[1].Status.Should().Be(EntryStatus.Done);
        sut.Entries[1].Label.Should().Be("P2 · smart · high");
        sut.GetHistory().Select(m => m.Text).Should().Equal("hi", "full answer");
        client.Requests[1].Select(m => m.Text).Should().Equal("hi");
        targets.Should().Equal("fast", "smart");
    }

    [Fact]
    public async Task SendAsync_WithProjectContext_SendsItAsASystemMessageAndKeepsItOutOfHistory()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("ok")]);
        using var sut = CreateChat(client);
        sut.Project = new ProjectContext("/work/app", [new ProjectFile("/work/app/AGENTS.md", "Use tabs.", false)]);

        // Act
        await sut.SendAsync("hi", Fast);

        // Assert
        client.Requests.Should().ContainSingle();
        client.Requests[0].Select(m => m.Role).Should().Equal(ChatRole.System, ChatRole.User);
        client.Requests[0][0].Text.Should().Contain("Use tabs.").And.Contain("/work/app/AGENTS.md");
        sut.GetHistory().Select(m => m.Role).Should().Equal(ChatRole.User, ChatRole.Assistant);
    }

    [Fact]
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
        system.Should().Contain("Reply briefly.");
        system.IndexOf("Base prompt.", StringComparison.Ordinal).Should().BeLessThan(system.IndexOf("Reply briefly.", StringComparison.Ordinal));
        system.IndexOf("Reply briefly.", StringComparison.Ordinal).Should().BeLessThan(system.IndexOf("Use tabs.", StringComparison.Ordinal));
        sut.GetHistory().Select(m => m.Role).Should().Equal(ChatRole.User, ChatRole.Assistant);
    }

    [Fact]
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
        client.Requests[0][0].Text.Should().Contain("First.");
        client.Requests[1].Select(m => m.Role).Should().NotContain(ChatRole.System);
    }

    [Fact]
    public async Task SendAsync_WithoutProjectContext_SendsNoSystemMessage()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("ok")]);
        using var sut = CreateChat(client);

        // Act
        await sut.SendAsync("hi", Fast);

        // Assert
        client.Requests[0].Select(m => m.Role).Should().Equal(ChatRole.User);
    }

    [Fact]
    public async Task RetryAsync_AfterSuccess_DoesNothing()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("ok")]);
        using var sut = CreateChat(client);
        await sut.SendAsync("hi", Fast);

        // Act
        await sut.RetryAsync(Fast);

        // Assert
        sut.Entries.Should().HaveCount(2);
        client.Requests.Should().ContainSingle();
    }

    [Fact]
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
        sut.Entries.Select(e => e.Text).Should().Equal("a", "one", "b2", "new two");
        sut.GetHistory().Select(m => m.Text).Should().Equal("a", "one", "b2", "new two");
        client.Requests[3].Select(m => m.Text).Should().Equal("a", "one", "b2");
        sut.Entries[3].Label.Should().Be("P2 · smart");
    }

    [Fact]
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
        sut.Entries.Select(e => e.Text).Should().Equal("a2", "fresh");
        client.Requests[2].Select(m => m.Text).Should().Equal("a2");
    }

    [Fact]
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
        sut.GetHistory().Select(m => m.Role).Should().Equal(ChatRole.User, ChatRole.Assistant, ChatRole.User, ChatRole.Assistant);
        sut.GetHistory().Select(m => m.Text).Should().Equal("a", "(No reply was produced.)", "b2", "fixed");
    }

    [Fact]
    public async Task SendAsync_AfterAReplyThatFailedWithNoText_NeverSendsTwoUserMessagesInARow()
    {
        // Arrange
        using var client = new ScriptedChatClient([], new InvalidOperationException("boom")).Enqueue([ScriptedChatClient.Text("ok")]);
        using var sut = CreateChat(client);
        await sut.SendAsync("a", Fast);

        // Act
        await sut.SendAsync("b", Fast);

        // Assert
        client.Requests[^1].Select(m => m.Role).Should().Equal(ChatRole.User, ChatRole.Assistant, ChatRole.User);
    }

    [Fact]
    public async Task RetryAsync_AfterAReplyThatFailedWithNoText_LeavesNoPlaceholderBehind()
    {
        // Arrange
        using var client = new ScriptedChatClient([], new InvalidOperationException("boom")).Enqueue([ScriptedChatClient.Text("ok")]);
        using var sut = CreateChat(client);
        await sut.SendAsync("a", Fast);

        // Act
        await sut.RetryAsync(Fast);

        // Assert
        sut.GetHistory().Select(m => m.Text).Should().Equal("a", "ok");
    }

    [Fact]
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
        sut.Entries.Select(e => e.Text).Should().Equal("a", "one");
        client.Requests.Should().ContainSingle();
        sut.CanEdit(sut.Entries[0].Id).Should().BeTrue();
        sut.CanEdit(sut.Entries[1].Id).Should().BeFalse();
        sut.CanEdit(Guid.NewGuid()).Should().BeFalse();
    }

    [Fact]
    public async Task EditAsync_BlankText_DoesNothing()
    {
        // Arrange
        using var client = new ScriptedChatClient([ScriptedChatClient.Text("one")]);
        using var sut = CreateChat(client);
        await sut.SendAsync("a", Fast);

        // Act
        await sut.EditAsync(sut.Entries[0].Id, "  ", Fast);

        // Assert
        sut.Entries.Select(e => e.Text).Should().Equal("a", "one");
    }

    [Fact]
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
        client.Requests[1].Select(m => m.Text).Should().Equal("a", "one", "b");
        sut.Entries.Where(e => e.Role == ChatRole.Assistant).Select(e => e.Label)
            .Should().Equal("P1 · fast", "P2 · smart · low");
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

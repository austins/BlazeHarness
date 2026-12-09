using BlazeHarness.Core.Agent;
using Microsoft.Extensions.AI;

namespace BlazeHarness.Core.Tests.Unit.Agent;

internal sealed class ChatSearchTests
{
    [Test]
    public async Task Find_TextMatchesIgnoringCase_ReturnsThoseMessagesInOrder()
    {
        // Arrange
        var first = new ChatEntry(ChatRole.User, "Where is the Config file?");
        var other = new ChatEntry(ChatRole.Assistant, "Nothing relevant.");
        var last = new ChatEntry(ChatRole.Assistant, "It is called CONFIG.json");

        // Act
        var found = ChatSearch.Find([first, other, last], "config");

        // Assert
        await Assert.That(found).IsEquivalentTo(new[] { first.Id, last.Id }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task Find_ToolCallNameOrArguments_MatchesTheMessage()
    {
        // Arrange
        var byName = new ChatEntry(ChatRole.Assistant);
        byName.AddToolCall(new ToolCallEntry("1", "read_file", "{}", string.Empty));
        var byArguments = new ChatEntry(ChatRole.Assistant);
        byArguments.AddToolCall(new ToolCallEntry("2", "list", "{\"path\":\"src/Program.cs\"}", string.Empty));
        var neither = new ChatEntry(ChatRole.Assistant, "plain");

        // Act
        var named = ChatSearch.Find([byName, byArguments, neither], "read_file");
        var argued = ChatSearch.Find([byName, byArguments, neither], "program.cs");

        // Assert
        await Assert.That(named).IsEquivalentTo(new[] { byName.Id }, CollectionOrdering.Matching);
        await Assert.That(argued).IsEquivalentTo(new[] { byArguments.Id }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task Find_ThinkingText_IsNotSearched()
    {
        // Arrange
        var entry = new ChatEntry(ChatRole.Assistant, "Answer");
        entry.AppendReasoning("secret plan");

        // Act
        var found = ChatSearch.Find([entry], "secret");

        // Assert
        await Assert.That(found).IsEmpty();
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("   ")]
    public async Task Find_NullOrBlankQuery_MatchesNothing(string? query)
    {
        // Arrange
        var entry = new ChatEntry(ChatRole.User, "hello");

        // Act
        var found = ChatSearch.Find([entry], query);

        // Assert
        await Assert.That(found).IsEmpty();
    }

    [Test]
    public async Task Find_QueryWithSurroundingSpaces_IsTrimmed()
    {
        // Arrange
        var entry = new ChatEntry(ChatRole.User, "hello world");

        // Act
        var found = ChatSearch.Find([entry], "  world ");

        // Assert
        await Assert.That(found).IsEquivalentTo(new[] { entry.Id }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task Find_AnswerOfAnAskUserCall_MatchesButOtherToolOutputDoesNot()
    {
        // Arrange
        var asked = new ChatEntry(ChatRole.Assistant);
        asked.AddToolCall(new ToolCallEntry("1", "ask_user", """{"question":"Which?"}""", string.Empty) { Output = "The user answered: use Postgres" });
        var read = new ChatEntry(ChatRole.Assistant);
        read.AddToolCall(new ToolCallEntry("2", "read_file", "{}", string.Empty) { Output = "Postgres is mentioned here" });

        // Act
        var found = ChatSearch.Find([asked, read], "postgres");

        // Assert
        await Assert.That(found).IsEquivalentTo(new[] { asked.Id }, CollectionOrdering.Matching);
    }
}

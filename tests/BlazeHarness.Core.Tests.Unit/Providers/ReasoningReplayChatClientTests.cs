using BlazeHarness.Core.Providers;
using Microsoft.Extensions.AI;

namespace BlazeHarness.Core.Tests.Unit.Providers;

internal sealed class ReasoningReplayChatClientTests
{
    [Test]
    public async Task WithReasoning_UserMessageInBetween_KeepsTheEarlierThinking()
    {
        // Arrange
        List<ChatMessage> messages = [new(ChatRole.User, "hi"), Step("c1"), Result("c1"), new(ChatRole.User, "more"), Step("c2"), Result("c2")];

        // Act
        var result = ReasoningReplayChatClient.WithReasoning(messages);

        // Assert
        await Assert.That(result[1].RawRepresentation).IsNotNull();
        await Assert.That(result[4].RawRepresentation).IsNotNull();
    }

    [Test]
    public async Task WithReasoning_NoThinking_LeavesTheMessage()
    {
        // Arrange
        List<ChatMessage> messages = [new(ChatRole.User, "hi"), new(ChatRole.Assistant, "answer")];

        // Act
        var result = ReasoningReplayChatClient.WithReasoning(messages);

        // Assert
        await Assert.That(result[1]).IsSameReferenceAs(messages[1]);
    }

    private static ChatMessage Step(string callId)
    {
        return new(ChatRole.Assistant, [new TextReasoningContent("thinking"), new FunctionCallContent(callId, "read")]);
    }

    private static ChatMessage Result(string callId)
    {
        return new(ChatRole.Tool, [new FunctionResultContent(callId, "ok")]);
    }
}

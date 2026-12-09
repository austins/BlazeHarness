using BlazeHarness.Core.Compaction;
using Microsoft.Extensions.AI;

namespace BlazeHarness.Core.Tests.Unit.Compaction;

internal sealed class TokenEstimateTests
{
    [Test]
    [Arguments("", 0)]
    [Arguments("a", 1)]
    [Arguments("abcd", 1)]
    [Arguments("abcde", 2)]
    public async Task Of_Text_IsAboutOneTokenPerFourCharactersRoundedUp(string text, int expected)
    {
        // Act
        var result = TokenEstimate.Of(text);

        // Assert
        await Assert.That(result).IsEqualTo(expected);
    }

    [Test]
    public async Task Of_ANullText_IsZero()
    {
        // Act
        var result = TokenEstimate.Of((string?)null);

        // Assert
        await Assert.That(result).IsEqualTo(0);
    }

    [Test]
    public async Task Of_AToolCall_CountsItsNameAndArguments()
    {
        // Arrange
        var call = new ChatMessage(ChatRole.Assistant, [new FunctionCallContent("1", "read_file", new Dictionary<string, object?> { ["path"] = new string('p', 400) })]);
        var plain = new ChatMessage(ChatRole.Assistant, "x");

        // Act
        var result = TokenEstimate.Of(call);

        // Assert
        await Assert.That(result).IsGreaterThan(100);
        await Assert.That(result).IsGreaterThan(TokenEstimate.Of(plain));
    }

    [Test]
    public async Task Of_AToolResult_CountsItsOutput()
    {
        // Arrange
        var message = new ChatMessage(ChatRole.Tool, [new FunctionResultContent("1", new string('x', 4_000))]);

        // Act
        var result = TokenEstimate.Of(message);

        // Assert
        await Assert.That(result).IsGreaterThanOrEqualTo(1_000);
    }

    [Test]
    public async Task Of_AnImage_CountsAFlatAmount()
    {
        // Arrange
        var message = new ChatMessage(ChatRole.User, [new DataContent(new byte[100_000], "image/png")]);

        // Act
        var result = TokenEstimate.Of(message);

        // Assert
        await Assert.That(result).IsBetween(1_000, 1_100);
    }

    [Test]
    public async Task Of_MessageWithThinking_CountsTheThinking()
    {
        // Arrange
        var withThinking = new ChatMessage(ChatRole.Assistant, [new TextReasoningContent(new string('t', 4_000)), new TextContent("answer")]);
        var without = new ChatMessage(ChatRole.Assistant, "answer");

        // Act
        var result = TokenEstimate.Of(withThinking) - TokenEstimate.Of(without);

        // Assert
        await Assert.That(result).IsEqualTo(TokenEstimate.Of(new string('t', 4_000)));
    }

    [Test]
    public async Task Of_Messages_IsTheSumOfTheMessages()
    {
        // Arrange
        List<ChatMessage> messages = [new(ChatRole.User, "abcd"), new(ChatRole.Assistant, "abcdefgh")];

        // Act
        var result = TokenEstimate.Of(messages);

        // Assert
        await Assert.That(result).IsEqualTo(TokenEstimate.Of(messages[0]) + TokenEstimate.Of(messages[1]));
    }
}

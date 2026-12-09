using BlazeHarness.Core.Agent.Questions;

namespace BlazeHarness.Core.Tests.Unit.Agent.Questions;

internal sealed class UserAnswerTests
{
    [Test]
    public async Task ForModel_Chose_QuotesTheLabelsAndAppendsTheNote()
    {
        // Act
        var text = UserAnswer.Chose(["A", "B"], " because ").ForModel();

        // Assert
        await Assert.That(text).IsEqualTo("The user chose: \"A\", \"B\". They added: because");
    }

    [Test]
    public async Task ForModel_EachKind_UsesTheSharedWording()
    {
        // Assert
        await Assert.That(UserAnswer.Chose(["A"]).ForModel()).StartsWith(AnswerText.ChosePrefix);
        await Assert.That(UserAnswer.Answered("hello").ForModel()).IsEqualTo(AnswerText.AnsweredPrefix + "hello");
        await Assert.That(UserAnswer.Skip().ForModel()).IsEqualTo(AnswerText.Skipped);
        await Assert.That(UserAnswer.LeaveToModel().ForModel()).IsEqualTo(AnswerText.YouDecide);
    }

    [Test]
    public async Task TryRead_ForModelOutput_RoundTrips()
    {
        // Arrange
        UserAnswer[] answers = [UserAnswer.Chose(["A"]), UserAnswer.Chose(["A", "B"], "note"), UserAnswer.Answered("free text"), UserAnswer.Skip(), UserAnswer.LeaveToModel()];

        // Act
        var read = answers.Select(a => UserAnswer.TryRead(a.ForModel())).ToList();

        // Assert
        await Assert.That(read.Select(a => (a!.Kind, string.Join("|", a.Selected), a.Text))).IsEquivalentTo(answers.Select(a => (a.Kind, string.Join("|", a.Selected), a.Text)), CollectionOrdering.Matching);
    }

    [Test]
    [Arguments("")]
    [Arguments("Error: nope")]
    [Arguments(AnswerText.Stopped)]
    [Arguments(AnswerText.Interrupted)]
    public async Task TryRead_NotAnAnswer_ReturnsNull(string output)
    {
        // Act
        var answer = UserAnswer.TryRead(output);

        // Assert
        await Assert.That(answer).IsNull();
    }

    [Test]
    public async Task Display_EachKind_IsShortAndReadable()
    {
        // Assert
        await Assert.That(UserAnswer.Chose(["A", "B"], "why").Display).IsEqualTo("A, B — why");
        await Assert.That(UserAnswer.Chose(["A"]).Display).IsEqualTo("A");
        await Assert.That(UserAnswer.Answered("text").Display).IsEqualTo("text");
        await Assert.That(UserAnswer.Skip().Display).IsEqualTo("Skipped");
        await Assert.That(UserAnswer.LeaveToModel().Display).IsEqualTo("You decide");
    }
}

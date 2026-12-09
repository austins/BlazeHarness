using BlazeHarness.Core.Tools;
using System.Text.Json;

namespace BlazeHarness.Core.Tests.Unit.Tools;

internal sealed class AskUserToolTests
{
    private readonly AskUserTool _sut = new();

    [Test]
    public async Task Parse_QuestionWithOptions_ReadsLabelsDescriptionsAndMultiSelect()
    {
        // Arrange
        var arguments = ToolArguments.Parse("""{"question":" Which one? ","options":[{"label":"A","description":"first"},{"label":"B"}],"multi_select":true}""");

        // Act
        var question = AskUserTool.Parse(arguments);

        // Assert
        await Assert.That(question.Question).IsEqualTo("Which one?");
        await Assert.That(question.Options.Select(o => (o.Label, o.Description))).IsEquivalentTo(new (string, string?)[] { ("A", "first"), ("B", null) }, CollectionOrdering.Matching);
        await Assert.That(question.MultiSelect).IsTrue();
    }

    [Test]
    public async Task Parse_NoOptions_IsAnOpenQuestion()
    {
        // Act
        var question = AskUserTool.Parse(ToolArguments.Parse("""{"question":"Why?","multi_select":true}"""));

        // Assert
        await Assert.That(question.Options).IsEmpty();
        await Assert.That(question.MultiSelect).IsFalse();
    }

    [Test]
    public async Task Parse_OptionsAsPlainStrings_AreAccepted()
    {
        // Act
        var question = AskUserTool.Parse(ToolArguments.Parse("""{"question":"Which?","options":["A","B"],"multi_select":"false"}"""));

        // Assert
        await Assert.That(question.Options.Select(o => o.Label)).IsEquivalentTo(["A", "B"], CollectionOrdering.Matching);
        await Assert.That(question.MultiSelect).IsFalse();
    }

    [Test]
    public async Task Parse_OptionsWrittenAsAJsonString_AreAccepted()
    {
        // Act
        var question = AskUserTool.Parse(ToolArguments.Parse("""{"question":"Which?","options":"[{\"label\":\"A\"},{\"label\":\"B\"}]"}"""));

        // Assert
        await Assert.That(question.Options.Select(o => o.Label)).IsEquivalentTo(["A", "B"], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments("""{"question":""}""")]
    [Arguments("""{"question":"   "}""")]
    [Arguments("""{"options":["A","B"]}""")]
    [Arguments("""{"question":"Which?","options":["A"]}""")]
    [Arguments("""{"question":"Which?","options":["A","a"]}""")]
    [Arguments("""{"question":"Which?","options":["A","B","C","D","E","F","G","H","I"]}""")]
    [Arguments("""{"question":"Which?","options":[{"label":"A"},{"description":"no label"}]}""")]
    public async Task Parse_InvalidArguments_ThrowsAnArgumentException(string json)
    {
        // Act
        var act = () => AskUserTool.Parse(ToolArguments.Parse(json));

        // Assert
        await Assert.That(act).Throws<ToolArgumentException>();
    }

    [Test]
    public async Task Parse_EightOptions_IsAllowed()
    {
        // Arrange
        var options = string.Join(',', Enumerable.Range(1, 8).Select(i => $"\"Option {i}\""));

        // Act
        var question = AskUserTool.Parse(ToolArguments.Parse($$"""{"question":"Which?","options":[{{options}}]}"""));

        // Assert
        await Assert.That(question.Options).Count().IsEqualTo(8);
    }

    [Test]
    public async Task Parse_LongQuestionOrLabel_ThrowsAnArgumentException()
    {
        // Arrange
        var longQuestion = new string('q', 2001);
        var longLabel = new string('l', 101);

        // Act
        var question = () => AskUserTool.Parse(ToolArguments.Parse($$"""{"question":"{{longQuestion}}"}"""));
        var label = () => AskUserTool.Parse(ToolArguments.Parse($$"""{"question":"Which?","options":["A","{{longLabel}}"]}"""));

        // Assert
        await Assert.That(question).Throws<ToolArgumentException>();
        await Assert.That(label).Throws<ToolArgumentException>();
    }

    [Test]
    public async Task TryParse_InvalidArguments_ReturnsNull()
    {
        // Act
        var question = AskUserTool.TryParse("""{"question":"Which?","options":["A"]}""");

        // Assert
        await Assert.That(question).IsNull();
    }

    [Test]
    public async Task Summarize_LongMultiLineQuestion_IsOneLineCutAtAHundredCharacters()
    {
        // Arrange
        using var document = JsonDocument.Parse(JsonSerializer.Serialize(new { question = "first\nsecond " + new string('x', 200) }));

        // Act
        var summary = _sut.Summarize(document.RootElement);

        // Assert
        await Assert.That(summary)
            .StartsWith("first second ")
            .And.EndsWith("…")
            .And.DoesNotContain("\n");
        await Assert.That(summary.Length).IsEqualTo(101);
    }

    [Test]
    public async Task ExecuteAsync_WhenCalledDirectly_ReturnsAnError(CancellationToken cancellationToken)
    {
        // Act
        var result = await _sut.ExecuteAsync(ToolArguments.Parse("""{"question":"Why?"}"""), new ToolContext(Path.GetTempPath()), cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
    }

    [Test]
    public async Task Definition_IsReadOnlyWithoutATimeout()
    {
        // Assert
        await Assert.That(_sut.IsReadOnly).IsTrue();
        await Assert.That(_sut.Timeout).IsEqualTo(Timeout.InfiniteTimeSpan);
        await Assert.That(_sut.Name).IsEqualTo("ask_user");
        await Assert.That(_sut.InputSchema).Contains("multi_select");
    }
}

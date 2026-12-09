using BlazeHarness.Core.Skills;

namespace BlazeHarness.Core.Tests.Unit.Skills;

internal sealed class SkillFrontmatterTests
{
    [Test]
    public async Task Parse_NameAndDescription_ReadsBothAndTheBody()
    {
        // Arrange
        const string Text = "---\nname: pdf-tools\ndescription: Work with PDFs.\n---\n# Heading\n\nDo it.\n";

        // Act
        var result = SkillFrontmatter.Parse(Text);

        // Assert
        await Assert.That(result).IsEqualTo(new SkillFile("pdf-tools", "Work with PDFs.", "# Heading\n\nDo it.", null));
    }

    [Test]
    [Arguments("true", true)]
    [Arguments("TRUE", true)]
    [Arguments("false", false)]
    [Arguments("yes", false)]
    public async Task Parse_DisableModelInvocation_IsTrueOnlyForTrue(string value, bool expected)
    {
        // Arrange
        var text = $"---\nname: a\ndescription: B.\ndisable-model-invocation: {value}\n---\nbody";

        // Act
        var result = SkillFrontmatter.Parse(text);

        // Assert
        await Assert.That(result.DisableModelInvocation).IsEqualTo(expected);
    }

    [Test]
    [Arguments("description: \"Say \\\"hi\\\": now\"", "Say \"hi\": now")]
    [Arguments("description: 'It''s fine'", "It's fine")]
    [Arguments("description: plain: text with colon", "plain: text with colon")]
    public async Task Parse_QuotedAndPlainValues_AreUnquoted(string line, string expected)
    {
        // Arrange
        var text = $"---\nname: a\n{line}\n---\nbody";

        // Act
        var result = SkillFrontmatter.Parse(text);

        // Assert
        await Assert.That(result.Description).IsEqualTo(expected);
    }

    [Test]
    [Arguments("description: >\n  First line\n  second line\n")]
    [Arguments("description: |-\n  First line\n  second line\n")]
    [Arguments("description: First line\n  second line\n")]
    public async Task Parse_ValueOverSeveralLines_IsJoinedOnOneLine(string field)
    {
        // Arrange
        var text = $"---\nname: a\n{field}---\nbody";

        // Act
        var result = SkillFrontmatter.Parse(text);

        // Assert
        await Assert.That(result.Description).IsEqualTo("First line second line");
    }

    [Test]
    public async Task Parse_CrLfAndBom_AreHandled()
    {
        // Arrange
        const string Text = "\uFEFF---\r\nname: a\r\ndescription: Does it.\r\n---\r\nbody\r\n";

        // Act
        var result = SkillFrontmatter.Parse(Text);

        // Assert
        await Assert.That(result).IsEqualTo(new SkillFile("a", "Does it.", "body", null));
    }

    [Test]
    public async Task Parse_OtherFieldsAndNestedMaps_AreIgnored()
    {
        // Arrange
        const string Text = "---\nname: a\nmetadata:\n  author: me\n  description: not this one\ndescription: The real one.\nlicense: MIT\n---\nbody";

        // Act
        var result = SkillFrontmatter.Parse(Text);

        // Assert
        await Assert.That(result.Description).IsEqualTo("The real one.");
    }

    [Test]
    public async Task Parse_MissingDescription_LeavesItNull()
    {
        // Arrange
        const string Text = "---\nname: a\n---\nbody";

        // Act
        var result = SkillFrontmatter.Parse(Text);

        // Assert
        await Assert.That(result.Description).IsNull();
        await Assert.That(result.Error).IsNull();
    }

    [Test]
    [Arguments("no front matter here")]
    [Arguments("---\nname: a\ndescription: never closed\n")]
    public async Task Parse_BrokenFrontMatter_ReportsAnError(string text)
    {
        // Act
        var result = SkillFrontmatter.Parse(text);

        // Assert
        await Assert.That(result.Error).IsNotNullOrEmpty();
    }
}

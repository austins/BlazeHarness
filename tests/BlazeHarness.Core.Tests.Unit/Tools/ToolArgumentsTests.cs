using BlazeHarness.Core.Tools;

namespace BlazeHarness.Core.Tests.Unit.Tools;

internal sealed class ToolArgumentsTests
{
    [Test]
    public async Task RequiredString_Present_ReturnsIt()
    {
        // Arrange
        var sut = ToolArguments.Parse("""{"path":"a.txt"}""");

        // Act
        var result = sut.RequiredString("path");

        // Assert
        await Assert.That(result).IsEqualTo("a.txt");
    }

    [Test]
    public async Task RequiredString_Missing_Throws()
    {
        // Arrange
        var sut = ToolArguments.Parse("{}");

        // Act
        var act = () => sut.RequiredString("path");

        // Assert
        await Assert.That(act).Throws<ToolArgumentException>().WithMessageMatching("*'path'*required*");
    }

    [Test]
    public async Task RequiredString_WrongType_Throws()
    {
        // Arrange
        var sut = ToolArguments.Parse("""{"path":5}""");

        // Act
        var act = () => sut.RequiredString("path");

        // Assert
        await Assert.That(act).Throws<ToolArgumentException>().WithMessageMatching("*must be a string*");
    }

    [Test]
    public async Task OptionalString_Null_ReturnsNull()
    {
        // Arrange
        var sut = ToolArguments.Parse("""{"path":null}""");

        // Act
        var result = sut.OptionalString("path");

        // Assert
        await Assert.That(result).IsNull();
    }

    [Test]
    [Arguments("""{"n":3}""", 3)]
    [Arguments("{}", null)]
    public async Task OptionalInt_ValidOrAbsent_ReturnsIt(string json, int? expected)
    {
        // Arrange
        var sut = ToolArguments.Parse(json);

        // Act
        var result = sut.OptionalInt("n", 1, 10);

        // Assert
        await Assert.That(result).IsEqualTo(expected);
    }

    [Test]
    [Arguments("""{"n":0}""")]
    [Arguments("""{"n":11}""")]
    [Arguments("""{"n":1.5}""")]
    [Arguments("""{"n":"3"}""")]
    public async Task OptionalInt_OutOfRangeOrWrongType_Throws(string json)
    {
        // Arrange
        var sut = ToolArguments.Parse(json);

        // Act
        var act = () => sut.OptionalInt("n", 1, 10);

        // Assert
        await Assert.That(act).Throws<ToolArgumentException>();
    }

    [Test]
    public async Task OptionalBool_AbsentOrWrongType_UsesDefaultOrThrows()
    {
        // Arrange
        var absent = ToolArguments.Parse("{}");
        var wrong = ToolArguments.Parse("""{"all":"yes"}""");

        // Act
        var result = absent.OptionalBool("all", defaultValue: true);
        var act = () => wrong.OptionalBool("all");

        // Assert
        await Assert.That(result).IsTrue();
        await Assert.That(act).Throws<ToolArgumentException>();
    }

    [Test]
    public async Task Parse_InvalidJson_Throws()
    {
        // Act
        var act = () => ToolArguments.Parse("{oops");

        // Assert
        await Assert.That(act).Throws<ToolArgumentException>().WithMessageMatching("*not valid JSON*");
    }

    [Test]
    public async Task Parse_BlankText_MeansNoArguments()
    {
        // Act
        var result = ToolArguments.Parse("  ").OptionalString("path");

        // Assert
        await Assert.That(result).IsNull();
    }
}

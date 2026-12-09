using BlazeHarness.Core.Tools;
using BlazeHarness.Core.Tools.Shell;

namespace BlazeHarness.Core.Tests.Unit.Tools.Shell;

internal sealed class ShellOutputTests
{
    private readonly ShellOutput _sut = new();

    [Test]
    public async Task ToString_SmallOutput_ReturnsEveryLine()
    {
        // Act
        _sut.AppendLine("a");
        _sut.AppendLine("b");

        // Assert
        await Assert.That(_sut.ToString()).IsEqualTo("a\nb\n");
    }

    [Test]
    public async Task AppendLine_WithLineReceiver_PassesEachLineOn()
    {
        // Arrange
        List<string> seen = [];
        var sut = new ShellOutput(seen.Add);

        // Act
        sut.AppendLine("a");
        sut.AppendLine("b");

        // Assert
        await Assert.That(seen).IsEquivalentTo(["a", "b"], CollectionOrdering.Matching);
        await Assert.That(sut.ToString()).IsEqualTo("a\nb\n");
    }

    [Test]
    public async Task ToString_OutputOverTheLimits_KeepsTheStartAndTheEndAndCountsWhatWasLeftOut()
    {
        // Arrange
        var total = 0;

        // Act
        for (var i = 0; i < 20_000; i++)
        {
            var line = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            _sut.AppendLine(line);
            total += line.Length + 1;
        }

        // Assert
        var text = _sut.ToString();
        var omitted = total - ShellOutput.HeadLimit - ShellOutput.TailLimit;
        await Assert.That(text)
            .StartsWith("0\n1\n2\n")
            .And.EndsWith("19999\n")
            .And.Contains($"[{omitted} characters left out]");
        await Assert.That(text.Length).IsLessThan(ToolSet.MaxOutputCharacters);
    }

    [Test]
    public async Task ToString_SingleLineLongerThanTheLimits_StillStaysBounded()
    {
        // Act
        _sut.AppendLine(new string('x', 100_000));

        // Assert
        await Assert.That(_sut.ToString().Length).IsLessThan(ToolSet.MaxOutputCharacters);
    }

    [Test]
    public async Task ToString_ManyShortLines_TailIsExactlyTheLastCharacters()
    {
        // Arrange
        var everything = new System.Text.StringBuilder();

        // Act
        for (var i = 0; i < 30_000; i++)
        {
            var line = "line " + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            _sut.AppendLine(line);
            everything.Append(line).Append('\n');
        }

        // Assert
        var text = _sut.ToString();
        var all = everything.ToString();
        await Assert.That(text).StartsWith(all[..ShellOutput.HeadLimit]);
        await Assert.That(text).EndsWith(all[^ShellOutput.TailLimit..]);
        await Assert.That(text.Length).IsLessThan(ShellOutput.HeadLimit + ShellOutput.TailLimit + 100);
    }
}

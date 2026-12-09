using BlazeHarness.Core.Agent;

namespace BlazeHarness.Core.Tests.Unit.Agent;

internal sealed class OutputTailTests
{
    private readonly OutputTail _sut = new();

    [Test]
    public async Task Text_MoreLinesThanTheLimit_KeepsOnlyTheLastOnes()
    {
        // Act
        for (var i = 1; i <= OutputTail.MaxLines + 3; i++)
        {
            _sut.Append($"line {i}");
        }

        // Assert
        var lines = _sut.Text.Split('\n');
        await Assert.That(lines).Count().IsEqualTo(OutputTail.MaxLines);
        await Assert.That(lines[0]).IsEqualTo("line 4");
        await Assert.That(lines[^1]).IsEqualTo($"line {OutputTail.MaxLines + 3}");
    }

    [Test]
    public async Task Append_ProgressLineThatRedrawsItself_KeepsWhatATerminalWouldShow()
    {
        // Act
        _sut.Append("10%\r50%\r100%\r");

        // Assert
        await Assert.That(_sut.Text).IsEqualTo("100%");
    }

    [Test]
    public async Task Append_LongLine_IsCutWithAnEllipsis()
    {
        // Act
        _sut.Append(new string('x', OutputTail.MaxLineCharacters + 50));

        // Assert
        await Assert.That(_sut.Text).IsEqualTo(new string('x', OutputTail.MaxLineCharacters) + "…");
    }

    [Test]
    public async Task Text_NothingAppended_IsEmpty()
    {
        // Assert
        await Assert.That(_sut.Text).IsEmpty();
    }
}

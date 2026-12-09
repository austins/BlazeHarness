using BlazeHarness.Core.Web.Content.Office;

namespace BlazeHarness.Core.Tests.Unit.Web.Content.Office;

internal sealed class OfficeTextBuilderTests
{
    private readonly OfficeTextBuilder _sut = new();

    [Test]
    public async Task AddBlock_Blocks_AreSeparatedByABlankLine()
    {
        // Act
        _sut.AddBlock("one");
        _sut.AddBlock("two");

        // Assert
        await Assert.That(_sut.ToString()).IsEqualTo("one\n\ntwo");
    }

    [Test]
    public async Task AddBlock_EmptyBlock_IsIgnored()
    {
        // Act
        _sut.AddBlock("one");
        _sut.AddBlock(string.Empty);
        _sut.AddBlock("two");

        // Assert
        await Assert.That(_sut.ToString()).IsEqualTo("one\n\ntwo");
    }

    [Test]
    public async Task AddListItem_ConsecutiveItems_SitTogether()
    {
        // Act
        _sut.AddListItem("- a");
        _sut.AddListItem("- b");
        _sut.AddBlock("para");
        _sut.AddListItem("- c");

        // Assert
        await Assert.That(_sut.ToString()).IsEqualTo("- a\n- b\n\npara\n\n- c");
    }

    [Test]
    [Arguments(0, "# t")]
    [Arguments(3, "### t")]
    [Arguments(9, "###### t")]
    public async Task AddHeading_Level_IsClamped(int level, string expected)
    {
        // Act
        _sut.AddHeading(level, "t");

        // Assert
        await Assert.That(_sut.ToString()).IsEqualTo(expected);
        await Assert.That(_sut.Headings).IsEquivalentTo(new[] { expected }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task AddHeading_MoreThanTheLimit_KeepsTheFirstOnesInTheOutline()
    {
        // Act
        for (var i = 0; i < 100; i++)
        {
            _sut.AddHeading(2, $"h{i}");
        }

        // Assert
        await Assert.That(_sut.Headings).Count().IsEqualTo(80);
        await Assert.That(_sut.Headings[0]).IsEqualTo("## h0");
        await Assert.That(_sut.ToString()).Contains("## h99");
    }

    [Test]
    public async Task HasText_OnlyHeadingMarkersAndWhitespace_IsFalse()
    {
        // Act
        _sut.AddHeading(1, " ");

        // Assert
        await Assert.That(_sut.HasText).IsFalse();
    }

    [Test]
    public async Task HasText_Text_IsTrue()
    {
        // Act
        _sut.AddBlock("hello");

        // Assert
        await Assert.That(_sut.HasText).IsTrue();
    }

    [Test]
    public async Task Full_ReachesTheLimit_IsTrue()
    {
        // Arrange
        await Assert.That(_sut.Full).IsFalse();

        // Act
        _sut.AddBlock(new string('x', OfficeTextBuilder.MaxCharacters));

        // Assert
        await Assert.That(_sut.Full).IsTrue();
    }
}

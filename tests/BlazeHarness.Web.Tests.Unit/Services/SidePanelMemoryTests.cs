using BlazeHarness.Web.Services;

namespace BlazeHarness.Web.Tests.Unit.Services;

internal sealed class SidePanelMemoryTests
{
    private readonly SidePanelMemory _sut = new();

    [Test]
    public async Task For_SameChat_ReturnsSameState()
    {
        // Arrange
        var first = _sut.For("a");
        first.OpenTab = SidePanelTab.Changes;

        // Act
        var again = _sut.For("a");
        var other = _sut.For("b");

        // Assert
        await Assert.That(again).IsSameReferenceAs(first);
        await Assert.That(other).IsNotSameReferenceAs(first);
        await Assert.That(other.OpenTab).IsNull();
    }

    [Test]
    public async Task Adopt_NewChatGetsId_KeepsItsState()
    {
        // Arrange
        var memory = new ChatPanelMemory();

        // Act
        _sut.Adopt("new", memory);

        // Assert
        await Assert.That(_sut.For("new")).IsSameReferenceAs(memory);
    }

    [Test]
    public async Task For_MoreChatsThanCapacity_ForgetsLeastRecentlyUsed()
    {
        // Arrange
        var oldest = _sut.For("oldest");
        var used = _sut.For("used");
        for (var i = 0; i < SidePanelMemory.Capacity - 2; i++)
        {
            _sut.For($"chat{i}");
        }

        _sut.For("used");

        // Act
        _sut.For("one more");

        // Assert
        await Assert.That(_sut.For("used")).IsSameReferenceAs(used);
        await Assert.That(_sut.For("oldest")).IsNotSameReferenceAs(oldest);
    }
}

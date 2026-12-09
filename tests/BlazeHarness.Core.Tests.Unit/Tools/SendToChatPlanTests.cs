using BlazeHarness.Core.Tools;

namespace BlazeHarness.Core.Tests.Unit.Tools;

internal sealed class SendToChatPlanTests
{
    [Test]
    public async Task Reason_ExistingChat_NamesItByTitleAndId()
    {
        // Arrange
        var sut = new SendToChatPlan("abc", "Story 2", "/work", SameScope: true, "hello");

        // Act
        var reason = sut.Reason;

        // Assert
        await Assert.That(reason)
            .Contains("\"Story 2\"")
            .And.Contains("chat:abc")
            .And.Contains("/work")
            .And.DoesNotContain("hello");
    }

    [Test]
    public async Task Reason_TwoChatsWithTheSameTitle_DiffersSoAnApprovalIsForOneOfThem()
    {
        // Arrange
        var first = new SendToChatPlan("abc", "Story 2", "/work", SameScope: true, "hello");
        var second = first with { ChatId = "def" };

        // Act
        var same = first.Reason == second.Reason;

        // Assert
        await Assert.That(same).IsFalse();
    }

    [Test]
    public async Task Reason_NewChat_SaysItCreatesOne()
    {
        // Arrange
        var sut = new SendToChatPlan(null, null, null, SameScope: false, "hello");

        // Act
        var reason = sut.Reason;

        // Assert
        await Assert.That(reason).Contains("a new chat in no folder");
    }
}

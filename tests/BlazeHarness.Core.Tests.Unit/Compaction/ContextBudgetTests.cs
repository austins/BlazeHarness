using BlazeHarness.Core.Compaction;
using BlazeHarness.Core.Providers;

namespace BlazeHarness.Core.Tests.Unit.Compaction;

internal sealed class ContextBudgetTests
{
    [Test]
    public async Task Limit_IsAFractionOfTheWindowLeftAfterTheResponse()
    {
        // Arrange
        var model = new ModelConfig { Id = "m", ContextWindow = 100_000, MaxOutputTokens = 10_000 };

        // Act
        var result = ContextBudget.Limit(model);

        // Assert
        await Assert.That(result).IsEqualTo(72_000);
    }

    [Test]
    public async Task Limit_WithoutAKnownWindow_IsZero()
    {
        // Arrange
        var model = new ModelConfig { Id = "m", ContextWindow = 0, MaxOutputTokens = 4_000 };

        // Act
        var result = ContextBudget.Limit(model);

        // Assert
        await Assert.That(result).IsEqualTo(0);
    }

    [Test]
    [Arguments(0)]
    [Arguments(60_000)]
    public async Task Limit_WithNoOutputCapOrOneThatLeavesNoRoom_ReservesHalfTheWindow(int maxOutput)
    {
        // Arrange
        var model = new ModelConfig { Id = "m", ContextWindow = 100_000, MaxOutputTokens = maxOutput };

        // Act
        var result = ContextBudget.Limit(model);

        // Assert
        await Assert.That(result).IsEqualTo(40_000);
    }
}

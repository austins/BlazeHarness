using BlazeHarness.Core.Agent;
using BlazeHarness.Core.Agent.Events;

namespace BlazeHarness.Core.Tests.Unit.Agent;

internal sealed class UsageTotalsTests
{
    [Test]
    public async Task Of_TimedResponses_AddsTokensAndComputesSpeeds()
    {
        // Arrange
        var usages = new[]
        {
            new UsageReported(1000, 101, 400, TimeToFirstToken: TimeSpan.FromSeconds(2), GenerationTime: TimeSpan.FromSeconds(10)),
            new UsageReported(500, 51, 0, TimeToFirstToken: TimeSpan.FromSeconds(1), GenerationTime: TimeSpan.FromSeconds(5)),
        };

        // Act
        var totals = UsageTotals.Of(usages);

        // Assert
        await Assert.That(totals.Responses).IsEqualTo(2);
        await Assert.That(totals.PromptTokens).IsEqualTo(1500);
        await Assert.That(totals.CacheHitRate!.Value).IsEqualTo(400d / 1500).Within(1e-9);
        await Assert.That(totals.DecodeTokensPerSecond!.Value).IsEqualTo(10d).Within(1e-9);
        await Assert.That(totals.PrefillTokensPerSecond!.Value).IsEqualTo(1100d / 3).Within(1e-9);
        await Assert.That(totals.TimeToFirstToken).IsEqualTo(TimeSpan.FromSeconds(1.5));
        await Assert.That(totals.GenerationTime).IsEqualTo(TimeSpan.FromSeconds(15));
    }

    [Test]
    public async Task Of_UntimedResponses_LeavesSpeedsNull()
    {
        // Arrange
        var usages = new[] { new UsageReported(10, 4, 2) };

        // Act
        var totals = UsageTotals.Of(usages);

        // Assert
        await Assert.That(totals.DecodeTokensPerSecond).IsNull();
        await Assert.That(totals.PrefillTokensPerSecond).IsNull();
        await Assert.That(totals.TimeToFirstToken).IsNull();
    }
}

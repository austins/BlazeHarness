using BlazeHarness.Core.Attachments;
using BlazeHarness.Core.Providers;

namespace BlazeHarness.Core.Tests.Unit.Attachments;

internal sealed class AttachmentPolicyTests
{
    private static readonly ModelConfig Small = new() { Id = "m", ContextWindow = 8000 };

    [Test]
    public async Task Plan_Image_IsSentAsAnImageEvenForAHugeFile()
    {
        // Act
        var plan = AttachmentPolicy.Plan([Image("a1", 5_000_000)], Small);

        // Assert
        var item = await Assert.That(plan).HasSingleItem();
        await Assert.That(item.Delivery).IsEqualTo(AttachmentDelivery.Image);
    }

    [Test]
    public async Task Deliveries_MixedFiles_FollowTheSameRulesAsPlan()
    {
        // Act: the window allows about 3200 bytes of text.
        var deliveries = AttachmentPolicy.Deliveries([(false, 2_000), (true, 9_000_000), (false, 2_000), (false, 100)], Small);

        // Assert
        await Assert.That(deliveries).IsEquivalentTo(new[] { AttachmentDelivery.Inline, AttachmentDelivery.Image, AttachmentDelivery.OnDemand, AttachmentDelivery.Inline }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task Plan_SmallText_IsInline()
    {
        // Act
        var plan = AttachmentPolicy.Plan([Text("a1", 1_000)], Small);

        // Assert
        await Assert.That(plan.Single().Delivery).IsEqualTo(AttachmentDelivery.Inline);
    }

    [Test]
    public async Task Plan_TextOverATenthOfTheWindow_IsReadOnDemand()
    {
        // Act: 8000 / 10 = 800 tokens, about 3200 bytes.
        var plan = AttachmentPolicy.Plan([Text("a1", 4_000)], Small);

        // Assert
        await Assert.That(plan.Single().Delivery).IsEqualTo(AttachmentDelivery.OnDemand);
    }

    [Test]
    public async Task Plan_SeveralTextFiles_ShareOneBudgetAndALargeFileDoesNotUseItUp()
    {
        // Act
        var plan = AttachmentPolicy.Plan([Text("a1", 2_000), Text("a2", 2_000), Text("a3", 100)], Small);

        // Assert
        await Assert.That(plan.Select(p => p.Delivery)).IsEquivalentTo(new[] { AttachmentDelivery.Inline, AttachmentDelivery.OnDemand, AttachmentDelivery.Inline }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task InlineTokenBudget_UnknownWindow_UsesAFixedAmount()
    {
        // Act
        var budget = AttachmentPolicy.InlineTokenBudget(new ModelConfig { Id = "m" });

        // Assert
        await Assert.That(budget).IsEqualTo(4_000);
    }

    [Test]
    [Arguments(InputTypes.Text, false)]
    [Arguments(InputTypes.Text | InputTypes.Image, true)]
    public async Task AcceptsImages_Input_MatchesTheImageFlag(InputTypes input, bool expected)
    {
        // Act
        var accepts = AttachmentPolicy.AcceptsImages(new ModelConfig { Id = "m", Input = input });

        // Assert
        await Assert.That(accepts).IsEqualTo(expected);
    }

    private static AttachmentInfo Image(string id, long size)
    {
        return new(id, id + ".png", "image/png", size, 0);
    }

    private static AttachmentInfo Text(string id, long size)
    {
        return new(id, id + ".txt", "text/plain", size, 10);
    }
}

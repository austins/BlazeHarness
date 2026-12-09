namespace BlazeHarness.Web.Tests.E2E.Components.Ui;

internal sealed class ToastHostTests : TestBase
{
    [Test]
    [Arguments(1280)]
    [Arguments(390)]
    public async Task CopyMessage_ToastShown_UsesCompactCenteredRowAndCanBeDismissed(int width)
    {
        // Arrange
        await Page.SetViewportSizeAsync(width, 844);
        await Page.EmulateMediaAsync(new PageEmulateMediaOptions { ReducedMotion = ReducedMotion.Reduce });
        await Page.AddInitScriptAsync(
            "Object.defineProperty(navigator, 'clipboard', { value: { writeText: () => Promise.resolve() } });");
        await LaunchAsync();
        await Page.GetByPlaceholder("Message the model").FillAsync("Hi");
        await Page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Send" }).ClickAsync();
        var message = Page.Locator("[data-role=user]");
        await Expect(Page.Locator("[data-role=assistant]")).ToHaveAttributeAsync("data-status", "done");
        await message.HoverAsync();

        // Act
        await message.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Copy this message" }).ClickAsync();

        // Assert
        var toast = Page.Locator(".toast");
        await Expect(toast).ToBeVisibleAsync();
        var text = toast.Locator(".toast-message");
        await Expect(text).ToHaveTextAsync("Message copied.");
        await Expect(text).ToHaveCSSAsync("content-visibility", "visible");
        var dismiss = toast.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Dismiss", Exact = true });
        var textBox = (await text.BoundingBoxAsync())!;
        var dismissBox = (await dismiss.BoundingBoxAsync())!;
        var toastBox = (await toast.BoundingBoxAsync())!;
        var rootSize = await Page.Locator("html").EvaluateAsync<float>("element => parseFloat(getComputedStyle(element).fontSize)");
        await Assert.That(textBox.Y + (textBox.Height / 2)).IsEqualTo(dismissBox.Y + (dismissBox.Height / 2)).Within(1);
        await Assert.That(toastBox.Height).IsLessThan(4 * rootSize);
        await Assert.That(dismissBox.Width).IsGreaterThanOrEqualTo(2 * rootSize);
        await Assert.That(dismissBox.Height).IsGreaterThanOrEqualTo(2 * rootSize);
        await Assert.That(await Page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).IsLessThanOrEqualTo(width);

        await dismiss.FocusAsync();
        await Page.Keyboard.PressAsync("Enter");
        await Expect(toast).ToHaveCountAsync(0);
    }
}

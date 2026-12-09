namespace BlazeHarness.Web.Tests.E2E.Components.Conversation;

internal sealed class MessageViewTests : TestBase
{
    [Test]
    [Arguments("ru")]
    [Arguments("zh-Hans")]
    public async Task MessageTimes_SelectedLanguage_UsesAppLocaleAndBrowserTimeZone(string culture)
    {
        // Arrange
        await LaunchAsync();
        await Page.GetByPlaceholder("Message the model").FillAsync("Hi");
        await Page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Send" }).ClickAsync();
        await Expect(Page.Locator("[data-role=assistant]")).ToHaveAttributeAsync("data-status", "done");
        await Page.Context.AddCookiesAsync(
        [
            new Cookie
            {
                Name = ".AspNetCore.Culture",
                Value = Uri.EscapeDataString($"c={culture}|uic={culture}"),
                Url = Factory.ClientOptions.BaseAddress.AbsoluteUri,
            },
        ]);

        // Act
        await ReloadAsync();
        await Expect(Page.Locator("html")).ToHaveAttributeAsync("lang", culture);
        var timestamp = Page.Locator("[data-role=user] .msg-time");
        var created = (await timestamp.GetAttributeAsync("datetime"))!;
        string[] instants = [created, "2000-01-01T12:34:56Z"];
        foreach (var instant in instants)
        {
            await timestamp.EvaluateAsync("(element, instant) => element.setAttribute('datetime', instant)", instant);
            var expected = await Page.EvaluateAsync<string[]>(
                """
                ({ culture, instant }) => {
                    const when = new Date(instant);
                    const options = when.toDateString() === new Date().toDateString()
                        ? { hour: "numeric", minute: "2-digit" }
                        : { month: "short", day: "numeric", hour: "numeric", minute: "2-digit" };
                    return [
                        new Intl.DateTimeFormat(culture, options).format(when),
                        new Intl.DateTimeFormat(culture, { dateStyle: "full", timeStyle: "medium" }).format(when)
                    ];
                }
                """,
                new { culture, instant });

            // Assert
            await Expect(timestamp).ToHaveTextAsync(expected[0]);
            await Expect(timestamp).ToHaveAttributeAsync("title", expected[1]);
        }
    }

    [Test]
    [Arguments(1280, ColorScheme.Light)]
    [Arguments(390, ColorScheme.Light)]
    [Arguments(1280, ColorScheme.Dark)]
    [Arguments(390, ColorScheme.Dark)]
    public async Task UserMessage_HoverAndKeyboardFocus_ActionsStayLeftOfAlignedTimestamp(int width, ColorScheme colorScheme)
    {
        // Arrange
        await Page.SetViewportSizeAsync(width, 844);
        await Page.EmulateMediaAsync(new PageEmulateMediaOptions { ReducedMotion = ReducedMotion.Reduce, ColorScheme = colorScheme });
        await LaunchAsync();
        await Page.GetByPlaceholder("Message the model").FillAsync("Hi");
        await Page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Send" }).ClickAsync();
        var reply = Page.Locator("[data-role=assistant]");
        await Expect(reply).ToHaveAttributeAsync("data-status", "done");
        var message = Page.Locator("[data-role=user]");
        var bubble = message.Locator(".msg-content");
        var footer = message.Locator(".msg-meta");
        var timestamp = footer.Locator(".msg-time");
        var copy = message.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Copy this message" });
        var edit = message.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Edit and resend this message" });
        await Expect(edit).ToHaveCountAsync(1);
        await Page.Mouse.MoveAsync(0, 0);
        await Expect(copy).ToHaveCSSAsync("opacity", "0");
        await Expect(timestamp).ToBeVisibleAsync();
        var bubbleBox = (await bubble.BoundingBoxAsync())!;
        var bodyBox = (await bubble.Locator(".msg-body").BoundingBoxAsync())!;
        var footerBox = (await footer.BoundingBoxAsync())!;
        var messageBox = (await message.BoundingBoxAsync())!;
        var replyBox = (await reply.BoundingBoxAsync())!;
        var timestampBox = (await timestamp.BoundingBoxAsync())!;
        var padding = await bubble.EvaluateAsync<float>(
            "element => { const style = getComputedStyle(element); return parseFloat(style.paddingTop) + parseFloat(style.paddingBottom); }");

        // Act
        await bubble.HoverAsync();

        // Assert
        await Expect(copy).ToHaveCSSAsync("opacity", "1");
        await Expect(edit).ToHaveCSSAsync("opacity", "1");
        await Expect(message).ToHaveCSSAsync("background-color", "rgba(0, 0, 0, 0)");
        await Assert.That(footerBox.Y).IsGreaterThanOrEqualTo(bubbleBox.Y + bubbleBox.Height);
        await Assert.That(bubbleBox.Height).IsEqualTo(bodyBox.Height + padding).Within(1);
        await Assert.That(bubbleBox.Width).IsLessThan(footerBox.Width);
        await Assert.That(timestampBox.X + timestampBox.Width).IsEqualTo(bubbleBox.X + bubbleBox.Width).Within(1);
        await Assert.That(Box((await timestamp.BoundingBoxAsync())!)).IsEqualTo(Box(timestampBox));
        var copyBox = (await copy.BoundingBoxAsync())!;
        var editBox = (await edit.BoundingBoxAsync())!;
        await Assert.That(copyBox.X + copyBox.Width).IsLessThanOrEqualTo(editBox.X);
        await Assert.That(editBox.X + editBox.Width).IsLessThanOrEqualTo(timestampBox.X);
        await Assert.That(Box((await message.BoundingBoxAsync())!)).IsEqualTo(Box(messageBox));
        await Assert.That(Box((await reply.BoundingBoxAsync())!)).IsEqualTo(Box(replyBox));
        await Assert.That(await Page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).IsLessThanOrEqualTo(width);

        await Page.GetByPlaceholder("Message the model").HoverAsync();
        await Expect(copy).ToHaveCSSAsync("opacity", "0");
        await copy.FocusAsync();
        await Expect(copy).ToHaveCSSAsync("opacity", "1");
        await Assert.That(Box((await timestamp.BoundingBoxAsync())!)).IsEqualTo(Box(timestampBox));
        await Page.Keyboard.PressAsync("Tab");
        await Expect(edit).ToBeFocusedAsync();
        await Page.Keyboard.PressAsync("Enter");
        await Expect(Page.GetByPlaceholder("Message the model")).ToHaveValueAsync("Hi");
        await Expect(message).ToHaveAttributeAsync("data-editing", "true");
        await Expect(bubble).ToHaveCSSAsync("outline-style", "solid");
        await Expect(bubble).ToHaveCSSAsync("outline-offset", "-2px");
        var editingBox = (await bubble.BoundingBoxAsync())!;
        await Assert.That(editingBox.Width).IsEqualTo(bubbleBox.Width);
        await Assert.That(editingBox.Height).IsEqualTo(bubbleBox.Height);

        var editor = Page.Locator(".composer-box");
        var notice = editor.GetByRole(AriaRole.Status);
        var cancel = notice.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Cancel", Exact = true });
        await Expect(notice).ToContainTextAsync("Editing a message.");
        await Expect(cancel).ToBeVisibleAsync();
        await Expect(cancel.Locator(".icon")).ToHaveCountAsync(1);
        await Expect(cancel).Not.ToHaveCSSAsync("border-top-color", "rgba(0, 0, 0, 0)");
        await Expect(notice).Not.ToHaveCSSAsync("background-color", await editor.EvaluateAsync<string>("element => getComputedStyle(element).backgroundColor"));
        var editorBox = (await editor.BoundingBoxAsync())!;
        var noticeBox = (await notice.BoundingBoxAsync())!;
        var cancelBox = (await cancel.BoundingBoxAsync())!;
        var inputBox = (await editor.Locator("textarea").BoundingBoxAsync())!;
        await Assert.That(noticeBox.Y).IsGreaterThanOrEqualTo(editorBox.Y);
        await Assert.That(noticeBox.Y + noticeBox.Height).IsLessThanOrEqualTo(inputBox.Y);
        await Assert.That(cancelBox.X).IsGreaterThanOrEqualTo(noticeBox.X);
        await Assert.That(cancelBox.X + cancelBox.Width).IsLessThanOrEqualTo(noticeBox.X + noticeBox.Width);
        await Assert.That(cancelBox.Height).IsGreaterThanOrEqualTo(32);
        if (width == 1280)
        {
            await Assert.That(noticeBox.Height).IsLessThanOrEqualTo(40);
        }

        await Assert.That(await Page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).IsLessThanOrEqualTo(width);

        await cancel.FocusAsync();
        await Page.Keyboard.PressAsync("Enter");
        await Expect(notice).ToHaveCountAsync(0);
        await Expect(bubble).ToHaveCSSAsync("outline-style", "none");
    }

    [Test]
    [Arguments(1280)]
    [Arguments(390)]
    public async Task UserMessage_LongUnbrokenText_WrapsInsideTheBubble(int width)
    {
        // Arrange
        await Page.SetViewportSizeAsync(width, 844);
        await LaunchAsync();

        // Act
        await Page.GetByPlaceholder("Message the model").FillAsync(new string('x', 500));
        await Page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Send" }).ClickAsync();
        await Expect(Page.Locator("[data-role=assistant]")).ToHaveAttributeAsync("data-status", "done");

        // Assert
        var body = Page.Locator("[data-role=user] .msg-body");
        var overflow = await body.EvaluateAsync<int>("element => element.scrollWidth - element.clientWidth");
        await Assert.That(overflow).IsLessThanOrEqualTo(1);
        await Assert.That(await Page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).IsLessThanOrEqualTo(width);
    }

    [Test]
    [Arguments(1280, true)]
    [Arguments(390, true)]
    [Arguments(1280, false)]
    [Arguments(390, false)]
    public async Task AssistantMessage_StatisticsOpened_ShowsDetailsWithoutMovingTheMessage(int width, bool hasSpeed)
    {
        // Arrange
        await Page.SetViewportSizeAsync(width, 844);
        await Page.EmulateMediaAsync(new PageEmulateMediaOptions { ReducedMotion = ReducedMotion.Reduce });
        await LaunchAsync();
        await Page.GetByPlaceholder("Message the model").FillAsync(hasSpeed ? "Timed statistics" : "Single-token statistics");
        await Page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Send" }).ClickAsync();
        var message = Page.Locator("[data-role=assistant]");
        await Expect(message).ToHaveAttributeAsync("data-status", "done");
        var statistics = message.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Message statistics" });
        var panel = Page.GetByRole(AriaRole.Dialog, new PageGetByRoleOptions { Name = "Message statistics" });
        await Page.GetByPlaceholder("Message the model").HoverAsync();
        await Expect(statistics).ToBeVisibleAsync();
        await Expect(statistics.Locator("svg")).ToHaveCountAsync(hasSpeed ? 0 : 1);
        await Expect(statistics).ToHaveAttributeAsync("title", new System.Text.RegularExpressions.Regex("Prompt: 10 tokens, 3 from the cache"));
        await Expect(message.Locator(".msg-time")).ToBeVisibleAsync();
        await Expect(panel).Not.ToBeVisibleAsync();
        if (hasSpeed)
        {
            await Expect(statistics).ToContainTextAsync("t/s");
        }
        else
        {
            await Expect(statistics.Locator(".mono")).ToHaveCountAsync(0);
            await Expect(statistics).ToHaveAccessibleNameAsync("Message statistics");
        }

        var messageBox = (await message.BoundingBoxAsync())!;

        // Act
        await statistics.FocusAsync();
        await Page.Keyboard.PressAsync("Enter");

        // Assert
        await Expect(panel).ToBeVisibleAsync();
        await Expect(panel).ToContainTextAsync("Prompt: 10 tokens, 3 from the cache");
        await Expect(panel).ToContainTextAsync(hasSpeed ? "Output: 12 tokens" : "Output: 1 token");
        await Expect(panel).ToContainTextAsync("First output after");
        if (hasSpeed)
        {
            await Expect(panel).ToContainTextAsync("Reasoning: 2 tokens");
            await Expect(panel).ToContainTextAsync("Output generated at");
            await Expect(panel).ToContainTextAsync("Output streamed in");
        }

        await Assert.That(Box((await message.BoundingBoxAsync())!)).IsEqualTo(Box(messageBox));
        var panelBox = (await panel.BoundingBoxAsync())!;
        await Assert.That(panelBox.X).IsGreaterThanOrEqualTo(0);
        await Assert.That(panelBox.X + panelBox.Width).IsLessThanOrEqualTo(width);
        await Assert.That(await Page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).IsLessThanOrEqualTo(width);

        await Page.Keyboard.PressAsync("Escape");
        await Expect(panel).Not.ToBeVisibleAsync();
        await Expect(statistics).ToBeFocusedAsync();
        await Page.Keyboard.PressAsync("Tab");
        await Expect(message.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Copy this message" })).ToBeFocusedAsync();
        await statistics.ClickAsync();
        await Expect(panel).ToBeVisibleAsync();
        await Page.GetByPlaceholder("Message the model").ClickAsync();
        await Expect(panel).Not.ToBeVisibleAsync();
    }

    protected override string[]? ChunksFor(string body)
    {
        var singleToken = body.Contains("Single-token statistics", StringComparison.Ordinal);
        if (!singleToken && !body.Contains("Timed statistics", StringComparison.Ordinal))
        {
            return base.ChunksFor(body);
        }

        var completionTokens = singleToken ? 1 : 12;
        var reasoningTokens = singleToken ? 0 : 2;
        return
        [
            Chunk("""{"content":"Hello"}""", null),
            Chunk("""{"content":" from the fake model."}""", null),
            Chunk("{}", "stop"),
            $$"""{"id":"1","object":"chat.completion.chunk","model":"fake-model","choices":[],"usage":{"prompt_tokens":10,"completion_tokens":{{completionTokens}},"total_tokens":{{10 + completionTokens}},"prompt_tokens_details":{"cached_tokens":3},"completion_tokens_details":{"reasoning_tokens":{{reasoningTokens}} } } }""",
        ];
    }

    private static (float X, float Y, float Width, float Height) Box(LocatorBoundingBoxResult box)
    {
        return (box.X, box.Y, box.Width, box.Height);
    }
}

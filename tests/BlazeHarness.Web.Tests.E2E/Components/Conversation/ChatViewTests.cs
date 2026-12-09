using BlazeHarness.Core.Folders;
using BlazeHarness.Core.Mcp.Config;
using BlazeHarness.Core.Skills;

namespace BlazeHarness.Web.Tests.E2E.Components.Conversation;

internal sealed class ChatViewTests : TestBase
{
    [Test]
    public async Task NewChat_Pickers_KeepChoicesAfterTheFirstMessage(CancellationToken cancellationToken)
    {
        // Arrange
        var config = Factory.Services.GetRequiredService<McpConfigFile>();
        await config.SaveAsync(
            """{"mcpServers":{"example":{"url":"https://example.com/mcp","disabled":true}}}""",
            cancellationToken);
        var skillFolder = ProjectFolder.Combine(".agents", "skills", "example-skill");
        Directory.CreateDirectory(skillFolder);
        await File.WriteAllTextAsync(
            Path.Combine(skillFolder, "SKILL.md"),
            "---\nname: example-skill\ndescription: A test skill\n---\nTest instructions.",
            cancellationToken);
        Factory.Services.GetRequiredService<SkillCatalog>().Refresh();
        await Factory.Services.GetRequiredService<FolderRegistry>().OpenAsync(ProjectFolder.Root, cancellationToken);
        await LaunchAsync("/?folder=" + Uri.EscapeDataString(ProjectFolder.Root));

        // Act
        await Page.GetByTitle("MCP servers whose tools this chat can use").ClickAsync();
        await Expect(Page.GetByLabel("example", new PageGetByLabelOptions { Exact = true })).Not.ToBeCheckedAsync();
        await Page.Keyboard.PressAsync("Escape");
        await Page.GetByTitle("Skills this chat can load").ClickAsync();
        await Page.GetByLabel("example-skill", new PageGetByLabelOptions { Exact = true }).UncheckAsync();
        await Page.Keyboard.PressAsync("Escape");
        await SendAsync("Say hello");
        await Expect(Page.Locator("[data-role=assistant]")).ToContainTextAsync("Hello from the fake model.");
        await Expect(Page.Locator("[data-role=assistant]")).ToHaveAttributeAsync("data-status", "done");
        await ReloadAsync();
        await Page.GetByTitle("Skills this chat can load").ClickAsync();

        // Assert
        await Expect(Page.GetByLabel("example-skill", new PageGetByLabelOptions { Exact = true })).Not.ToBeCheckedAsync();
    }

    [Test]
    public async Task Send_Message_ShowsTheStreamedReply()
    {
        // Arrange
        await LaunchAsync();

        // Act
        await SendAsync("Say hello");

        // Assert
        await Expect(Page.Locator("[data-role=user]")).ToContainTextAsync("Say hello");
        await Expect(Page.Locator("[data-role=assistant]")).ToContainTextAsync("Hello from the fake model.");
        await Expect(Page.Locator("[data-role=assistant]")).ToHaveAttributeAsync("data-status", "done");
    }

    [Test]
    [Arguments(1280, false)]
    [Arguments(390, false)]
    [Arguments(1280, true)]
    [Arguments(390, true)]
    public async Task ChatPickers_GloballyDisabledItemEnabled_ShowsChatOverride(int width, bool existingChat, CancellationToken cancellationToken)
    {
        // Arrange
        const string hint = "Disabled globally; enabled for this chat";
        var config = Factory.Services.GetRequiredService<McpConfigFile>();
        await config.SaveAsync(
            """{"mcpServers":{"example":{"url":"https://example.com/mcp","disabled":true}}}""",
            cancellationToken);
        var skillFolder = ProjectFolder.Combine(".agents", "skills", "example-skill");
        Directory.CreateDirectory(skillFolder);
        await File.WriteAllTextAsync(
            Path.Combine(skillFolder, "SKILL.md"),
            "---\nname: example-skill\ndescription: A test skill\n---\nTest instructions.",
            cancellationToken);
        var catalog = Factory.Services.GetRequiredService<SkillCatalog>();
        await catalog.SetDisabledAsync("example-skill", true, cancellationToken);
        await Factory.Services.GetRequiredService<FolderRegistry>().OpenAsync(ProjectFolder.Root, cancellationToken);
        await Page.SetViewportSizeAsync(width, 844);
        await LaunchAsync("/?folder=" + Uri.EscapeDataString(ProjectFolder.Root));
        if (existingChat)
        {
            await SendAsync("Say hello");
            await Expect(Page.Locator("[data-role=assistant]")).ToHaveAttributeAsync("data-status", "done");
        }

        var pickers = new[]
        {
            (Title: "MCP servers whose tools this chat can use", Label: "MCP servers", Name: "example"),
            (Title: "Skills this chat can load", Label: "Skills", Name: "example-skill"),
        };

        foreach (var picker in pickers)
        {
            await Page.GetByTitle(picker.Title).ClickAsync();
            var panel = Page.GetByRole(AriaRole.Dialog, new PageGetByRoleOptions { Name = picker.Label, Exact = true });
            var row = panel.Locator("label").Filter(new LocatorFilterOptions
            {
                Has = Page.GetByText(picker.Name, new PageGetByTextOptions { Exact = true }),
            });
            var checkbox = row.GetByRole(AriaRole.Checkbox);
            var note = row.GetByText(hint, new LocatorGetByTextOptions { Exact = true });
            await Expect(checkbox).Not.ToBeCheckedAsync();
            await Expect(note).ToHaveCountAsync(0);

            // Act
            await checkbox.CheckAsync();

            // Assert
            await Expect(checkbox).ToBeCheckedAsync();
            await Expect(note).ToBeVisibleAsync();
            var noteBox = (await note.BoundingBoxAsync())!;
            await Assert.That(noteBox.X).IsGreaterThanOrEqualTo(0);
            await Assert.That(noteBox.X + noteBox.Width).IsLessThanOrEqualTo(width);
            await Assert.That(await Page.EvaluateAsync<int>("() => document.documentElement.scrollWidth")).IsLessThanOrEqualTo(width);
            await checkbox.UncheckAsync();
            await Expect(note).ToHaveCountAsync(0);
            await checkbox.CheckAsync();
            await Expect(note).ToBeVisibleAsync();
            await Page.Keyboard.PressAsync("Escape");
        }

        await Assert.That(config.Servers.Single().Disabled).IsTrue();
        await Assert.That(catalog.IsDisabledGlobally("example-skill")).IsTrue();
        if (existingChat)
        {
            await ReloadAsync();
            foreach (var picker in pickers)
            {
                await Page.GetByTitle(picker.Title).ClickAsync();
                await Expect(Page.GetByRole(AriaRole.Dialog, new PageGetByRoleOptions { Name = picker.Label, Exact = true }).GetByText(hint)).ToBeVisibleAsync();
                await Page.Keyboard.PressAsync("Escape");
            }
        }

        await config.SetDisabledAsync("example", false, cancellationToken);
        await catalog.SetDisabledAsync("example-skill", false, cancellationToken);
        foreach (var picker in pickers)
        {
            await Page.GetByTitle(picker.Title).ClickAsync();
            var panel = Page.GetByRole(AriaRole.Dialog, new PageGetByRoleOptions { Name = picker.Label, Exact = true });
            await Expect(panel.GetByText(hint)).ToHaveCountAsync(0);
            await Expect(panel.GetByRole(AriaRole.Checkbox, new LocatorGetByRoleOptions { Name = picker.Name, Exact = true })).ToBeCheckedAsync();
            await Page.Keyboard.PressAsync("Escape");
        }
    }

    [Test]
    public async Task FindShortcut_CtrlF_OpensTheFindBar()
    {
        // Arrange
        await LaunchAsync();
        await SendAsync("Say hello");
        await Expect(Page.Locator("[data-role=assistant]")).ToContainTextAsync("Hello from the fake model.");

        // Act
        await Page.Keyboard.PressAsync("Control+f");

        // Assert
        await Expect(Page.GetByRole(AriaRole.Search, new PageGetByRoleOptions { Name = "Find in this chat" })).ToBeVisibleAsync();
        await Expect(Page.GetByPlaceholder("Find in this chat")).ToBeFocusedAsync();
    }

    [Test]
    public async Task Find_LiteralQueryAfterUnicodeText_HighlightsTheOriginalMatches()
    {
        // Arrange
        await LaunchAsync();
        await SendAsync("İaxb A.b a.b");
        await Expect(Page.Locator("[data-role=user]")).ToContainTextAsync("İaxb A.b a.b");
        await Page.Keyboard.PressAsync("Control+f");

        // Act
        await Page.GetByPlaceholder("Find in this chat").FillAsync("a.b");

        // Assert
        await Page.WaitForFunctionAsync("() => CSS.highlights.get('bh-find')?.size > 0");
        var matches = await Page.EvaluateAsync<string[]>("() => Array.from(CSS.highlights.get('bh-find'), range => range.toString())");
        await Assert.That(matches).IsEquivalentTo(["A.b", "a.b"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task AttachFilesButton_Click_OpensTheFileChooser()
    {
        // Arrange
        await LaunchAsync();

        // Act
        var chooser = await Page.RunAndWaitForFileChooserAsync(
            () => Page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Attach files" }).ClickAsync());

        // Assert
        await Assert.That(chooser).IsNotNull();
    }

    [Test]
    public async Task ToolApproval_Deny_LeavesTheFileUnwrittenAndTheChatContinues(CancellationToken cancellationToken)
    {
        // Arrange
        await Factory.Services.GetRequiredService<FolderRegistry>().OpenAsync(ProjectFolder.Root, cancellationToken);
        await LaunchAsync("/?folder=" + Uri.EscapeDataString(ProjectFolder.Root));

        // Act
        await SendAsync("Write a file");
        await Expect(Page.Locator(".tool-approval")).ToBeVisibleAsync();
        await Page.Locator(".tool-approval").GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Deny" }).ClickAsync();

        // Assert
        await Expect(Page.Locator("[data-role=assistant]").Last).ToContainTextAsync("The file was not written.");
        await Expect(Page.Locator("[data-role=assistant]").Last).ToHaveAttributeAsync("data-status", "done");
        await Expect(Page.Locator(".tool-approval")).ToHaveCountAsync(0);
        await Assert.That(File.Exists(ProjectFolder.Combine("note.txt"))).IsFalse();
    }

    [Test]
    public async Task SkillSuggestions_EscapeThenBackspace_ShowOnlyTheListForTheNewText(CancellationToken cancellationToken)
    {
        // Arrange
        var skillFolder = ProjectFolder.Combine(".agents", "skills", "example-skill");
        Directory.CreateDirectory(skillFolder);
        await File.WriteAllTextAsync(
            Path.Combine(skillFolder, "SKILL.md"),
            "---\nname: example-skill\ndescription: A test skill\n---\nTest instructions.",
            cancellationToken);
        Factory.Services.GetRequiredService<SkillCatalog>().Refresh();
        await Factory.Services.GetRequiredService<FolderRegistry>().OpenAsync(ProjectFolder.Root, cancellationToken);
        await LaunchAsync("/?folder=" + Uri.EscapeDataString(ProjectFolder.Root));
        var input = Page.GetByRole(AriaRole.Textbox, new() { Name = "Message", Exact = true });
        var list = Page.Locator(".composer-suggestions");
        await input.PressSequentiallyAsync("/ex");
        await Expect(list).ToHaveAttributeAsync("data-for", "/ex");
        await input.PressAsync("ArrowDown");
        await Expect(input).ToHaveAttributeAsync("aria-activedescendant", "skill-suggestion-example-skill");
        await Expect(list.GetByRole(AriaRole.Option)).ToHaveAttributeAsync("aria-selected", "true");
        await input.PressAsync("Escape");
        await Expect(list).ToBeHiddenAsync();
        await Expect(input).Not.ToHaveAttributeAsync("aria-activedescendant", "skill-suggestion-example-skill");

        // Records whether the list ever shows while it still holds the suggestions for other text.
        await Page.EvaluateAsync(
            """
            () => {
                window.staleShown = false;
                const list = document.querySelector(".composer-suggestions");
                const input = document.querySelector(".composer-input");
                new MutationObserver(() => {
                    if (!list.hidden && !input.value.endsWith(list.dataset.for)) {
                        window.staleShown = true;
                    }
                }).observe(list, { attributes: true, attributeFilter: ["hidden", "data-for"] });
            }
            """);

        // Act
        await input.PressAsync("Backspace");

        // Assert
        await Expect(list).ToBeVisibleAsync();
        await Expect(list).ToHaveAttributeAsync("data-for", "/e");
        await Assert.That(await Page.EvaluateAsync<bool>("() => window.staleShown")).IsFalse();
    }

    [Test]
    public async Task SkillSuggestions_TabWithNoneHighlighted_MovesFocusAndKeepsTheText(CancellationToken cancellationToken)
    {
        // Arrange
        var skillFolder = ProjectFolder.Combine(".agents", "skills", "example-skill");
        Directory.CreateDirectory(skillFolder);
        await File.WriteAllTextAsync(
            Path.Combine(skillFolder, "SKILL.md"),
            "---\nname: example-skill\ndescription: A test skill\n---\nTest instructions.",
            cancellationToken);
        Factory.Services.GetRequiredService<SkillCatalog>().Refresh();
        await Factory.Services.GetRequiredService<FolderRegistry>().OpenAsync(ProjectFolder.Root, cancellationToken);
        await LaunchAsync("/?folder=" + Uri.EscapeDataString(ProjectFolder.Root));
        var input = Page.GetByPlaceholder("Message the model");
        var list = Page.Locator(".composer-suggestions");
        await input.PressSequentiallyAsync("/ex");
        await Expect(list).ToBeVisibleAsync();
        await Expect(list).ToHaveAttributeAsync("data-for", "/ex");

        // Act
        await input.PressAsync("Tab");

        // Assert
        await Expect(input).Not.ToBeFocusedAsync();
        await Expect(input).ToHaveValueAsync("/ex");
    }

    [Test]
    public async Task ImageAttachment_EnterOnTheLink_OpensTheLightbox()
    {
        // Arrange
        await LaunchAsync();
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
        await Page.Locator(".composer input[type=file]").SetInputFilesAsync(new FilePayload { Name = "pixel.png", MimeType = "image/png", Buffer = png });
        await Expect(Page.Locator(".composer-files .chip-name")).ToHaveTextAsync("pixel.png");
        await SendAsync("Look");
        await Expect(Page.Locator("[data-role=assistant]")).ToHaveAttributeAsync("data-status", "done");
        var link = Page.Locator("[data-role=user] a:has(img.msg-image)");

        // Act
        await link.FocusAsync();
        await Page.Keyboard.PressAsync("Enter");

        // Assert
        await Expect(Page.Locator("dialog.lightbox[open]")).ToBeVisibleAsync();
    }

    protected override string[]? ChunksFor(string body)
    {
        if (body.Contains("\"role\":\"tool\"", StringComparison.Ordinal))
        {
            return [Chunk("""{"content":"The file was not written."}""", null)];
        }

        if (body.Contains("\"tools\"", StringComparison.Ordinal) && body.Contains("Write a file", StringComparison.Ordinal))
        {
            return
            [
                Chunk("""{"tool_calls":[{"index":0,"id":"call_1","type":"function","function":{"name":"write_file","arguments":"{\"path\":\"note.txt\",\"content\":\"hi\"}"}}]}""", null),
                Chunk("{}", "tool_calls"),
            ];
        }

        return base.ChunksFor(body);
    }

    private async Task SendAsync(string text)
    {
        await Page.GetByPlaceholder("Message the model").FillAsync(text);
        await Page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Send" }).ClickAsync();
    }
}

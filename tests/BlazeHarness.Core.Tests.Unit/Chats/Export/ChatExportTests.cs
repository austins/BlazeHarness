using BlazeHarness.Core.Agent;
using BlazeHarness.Core.Chats.Events;
using BlazeHarness.Core.Chats.Export;
using System.Text.Json;

namespace BlazeHarness.Core.Tests.Unit.Chats.Export;

internal sealed class ChatExportTests
{
    [Test]
    public async Task Export_Markdown_WritesTheConversationWithToolCallsCollapsed()
    {
        // Arrange
        var info = SampleChat.Info();

        // Act
        var file = ChatExport.Export(info, SampleChat.Events(), ExportFormat.Markdown, SampleChat.Time);

        // Assert
        await Assert.That(file.FileName).IsEqualTo("fix-the-build.md");
        await Assert.That(file.ContentType).IsEqualTo("text/markdown");
        await Assert.That(file.Content)
            .StartsWith("# Fix the build\n\nStarted 2026-03-04 10:30 UTC\n\n## You\n\nWhy does it fail?\n\n*Attached: log.txt*\n\n")
            .And.Contains("## Assistant · P1 / fast")
            .And.Contains("<details>\n<summary>Thinking</summary>\n\nLet me look.\n\n</details>")
            .And.Contains("<summary><code>read_file</code> build.sh · Done</summary>")
            .And.Contains("A missing file.");
    }

    [Test]
    public async Task Export_Markdown_ToolOutputWithBackticks_IsFencedLonger()
    {
        // Arrange
        var info = SampleChat.Info();

        // Act
        var content = ChatExport.Export(info, SampleChat.Events(), ExportFormat.Markdown, SampleChat.Time).Content;

        // Assert
        await Assert.That(content).Contains("````text\necho ```hi```\n````");
    }

    [Test]
    public async Task Export_Markdown_ToolArguments_ArePrettyPrinted()
    {
        // Arrange
        var info = SampleChat.Info();

        // Act
        var content = ChatExport.Export(info, SampleChat.Events(), ExportFormat.Markdown, SampleChat.Time).Content;

        // Assert
        await Assert.That(content).Contains("```json\n{\n  \"path\": \"build.sh\"\n}\n```");
    }

    [Test]
    public async Task Export_Markdown_AfterRewind_LeavesOutTheRemovedMessages()
    {
        // Arrange
        var events = SampleChat.Events();
        events.Add(new RewindEvent(SampleChat.Time, Guid.Empty));
        events.Add(new UserMessageEvent(SampleChat.Time, SampleChat.SecondUser, "Start over"));

        // Act
        var content = ChatExport.Export(SampleChat.Info(), events, ExportFormat.Markdown, SampleChat.Time).Content;

        // Assert
        await Assert.That(content)
            .Contains("Start over")
            .And.DoesNotContain("Why does it fail?")
            .And.DoesNotContain("read_file");
    }

    [Test]
    public async Task Export_Markdown_AfterCompaction_ShowsTheSummaryBeforeTheKeptMessages()
    {
        // Arrange
        var events = SampleChat.Events();
        events.Add(new UserMessageEvent(SampleChat.Time, SampleChat.SecondUser, "Next question"));
        events.Add(new CompactionEvent(SampleChat.Time, Guid.NewGuid(), SampleChat.SecondUser, "We fixed the build.", 900, 100));

        // Act
        var content = ChatExport.Export(SampleChat.Info(), events, ExportFormat.Markdown, SampleChat.Time).Content;

        // Assert
        await Assert.That(content).Contains("<summary>Summary</summary>\n\nWe fixed the build.");
        await Assert.That(content.IndexOf("We fixed the build.", StringComparison.Ordinal)).IsLessThan(content.IndexOf("Next question", StringComparison.Ordinal));
        await Assert.That(content.IndexOf("A missing file.", StringComparison.Ordinal)).IsLessThan(content.IndexOf("We fixed the build.", StringComparison.Ordinal));
    }

    [Test]
    public async Task Export_Markdown_AfterATrim_NotesWhereOlderToolOutputWasTrimmed()
    {
        // Arrange
        var events = SampleChat.Events();
        events.Add(new UserMessageEvent(SampleChat.Time, SampleChat.SecondUser, "Next question"));
        events.Add(new ContextTrimEvent(SampleChat.Time, Guid.NewGuid(), SampleChat.SecondUser, 900, 100));

        // Act
        var content = ChatExport.Export(SampleChat.Info(), events, ExportFormat.Markdown, SampleChat.Time).Content;

        // Assert
        await Assert.That(content).Contains("*Older tool output was trimmed at this point to save context.*");
        await Assert.That(content).DoesNotContain("<summary>Summary</summary>");
        await Assert.That(content.IndexOf("A missing file.", StringComparison.Ordinal)).IsLessThan(content.IndexOf("trimmed at this point", StringComparison.Ordinal));
        await Assert.That(content.IndexOf("trimmed at this point", StringComparison.Ordinal)).IsLessThan(content.IndexOf("Next question", StringComparison.Ordinal));
    }

    [Test]
    [Arguments(EntryStatus.Failed, "> The reply failed: boom")]
    [Arguments(EntryStatus.Cancelled, "> The reply was stopped.")]
    public async Task Export_Markdown_UnfinishedReply_SaysSo(EntryStatus status, string note)
    {
        // Arrange
        var id = Guid.NewGuid();
        List<ChatEvent> events =
        [
            new AssistantStartEvent(SampleChat.Time, id, null),
            new AssistantEndEvent(SampleChat.Time, id, status, "boom", null),
        ];

        // Act
        var content = ChatExport.Export(SampleChat.Info(), events, ExportFormat.Markdown, SampleChat.Time).Content;

        // Assert
        await Assert.That(content).Contains(note);
    }

    [Test]
    public async Task Export_Markdown_ReplyWithoutEnd_SaysItWasCutOff()
    {
        // Arrange
        List<ChatEvent> events = [new AssistantStartEvent(SampleChat.Time, Guid.NewGuid(), null)];

        // Act
        var content = ChatExport.Export(SampleChat.Info(), events, ExportFormat.Markdown, SampleChat.Time).Content;

        // Assert
        await Assert.That(content).Contains("> The reply was cut off.");
    }

    [Test]
    [Arguments("Fix the build!", "fix-the-build.md")]
    [Arguments("  ../../Étude: a/b  ", "étude-a-b.md")]
    [Arguments("日本語のメモ", "日本語のメモ.md")]
    [Arguments("हिन्दी नोट्स", "हिन्दी-नोट्स.md")]
    [Arguments("C:\\x<y>|z?*\"", "c-x-y-z.md")]
    [Arguments("🎉 Party", "party.md")]
    [Arguments("", "chat.md")]
    public async Task Export_Title_BecomesASafeFileName(string title, string expected)
    {
        // Arrange
        var info = SampleChat.Info(title);

        // Act
        var file = ChatExport.Export(info, SampleChat.Events(), ExportFormat.Markdown, SampleChat.Time);

        // Assert
        await Assert.That(file.FileName).IsEqualTo(expected);
    }

    [Test]
    public async Task Export_LongTitle_GivesAShortFileName()
    {
        // Arrange
        var info = SampleChat.Info(new string('a', 500));

        // Act
        var file = ChatExport.Export(info, SampleChat.Events(), ExportFormat.Markdown, SampleChat.Time);

        // Assert
        await Assert.That(file.FileName).Length().IsEqualTo(53);
    }

    [Test]
    public async Task Export_Json_HoldsTheEventsAndLeavesOutMachineSpecificSettings()
    {
        // Arrange
        var info = SampleChat.Info();

        // Act
        var file = ChatExport.Export(info, SampleChat.Events(), ExportFormat.Json, SampleChat.Time);

        // Assert
        await Assert.That(file.FileName).IsEqualTo("fix-the-build.json");
        await Assert.That(file.ContentType).IsEqualTo("application/json");
        using var document = JsonDocument.Parse(file.Content);
        var root = document.RootElement;
        await Assert.That(root.GetProperty("format").GetString()).IsEqualTo("blazeharness-chat");
        await Assert.That(root.GetProperty("version").GetInt32()).IsEqualTo(1);
        await Assert.That(root.GetProperty("chat").GetProperty("title").GetString()).IsEqualTo("Fix the build");
        await Assert.That(root.GetProperty("events").GetArrayLength()).IsEqualTo(8);
        await Assert.That(file.Content).DoesNotContain("secret-project");
        await Assert.That(file.Content).DoesNotContain("Unrestricted");
    }

    [Test]
    public async Task Export_Markdown_AskUserCall_QuotesTheQuestionAndTheAnswerInTheOpen()
    {
        // Arrange
        var events = SampleChat.Events();
        var reply = Guid.NewGuid();
        events.Add(new AssistantStartEvent(SampleChat.Time, reply, null));
        events.Add(new ToolCallEvent(SampleChat.Time, reply, "q1", "ask_user", """{"question":"Which database?","options":[{"label":"Postgres","description":"relational"},{"label":"SQLite"}]}""", "Which database?"));
        events.Add(new ToolResultEvent(SampleChat.Time, reply, "q1", ToolCallStatus.Succeeded, "The user chose: \"Postgres\". They added: for joins", null));
        events.Add(new AssistantEndEvent(SampleChat.Time, reply, EntryStatus.Done, null, null));

        // Act
        var content = ChatExport.Export(SampleChat.Info(), events, ExportFormat.Markdown, SampleChat.Time).Content;

        // Assert
        await Assert.That(content).Contains("> **The assistant asked:** Which database?\n>\n> - Postgres: relational\n> - SQLite\n>\n> **Your answer:** Postgres — for joins\n");
        await Assert.That(content).DoesNotContain("<code>ask_user</code>");
    }

    [Test]
    public async Task Export_Markdown_UnansweredAskUserCall_SaysWhyThereIsNoAnswer()
    {
        // Arrange
        var events = SampleChat.Events();
        var reply = Guid.NewGuid();
        events.Add(new AssistantStartEvent(SampleChat.Time, reply, null));
        events.Add(new ToolCallEvent(SampleChat.Time, reply, "q1", "ask_user", """{"question":"Why?"}""", "Why?"));
        events.Add(new ToolResultEvent(SampleChat.Time, reply, "q1", ToolCallStatus.Cancelled, "The run was stopped before the user answered.", null));
        events.Add(new AssistantEndEvent(SampleChat.Time, reply, EntryStatus.Cancelled, null, null));

        // Act
        var content = ChatExport.Export(SampleChat.Info(), events, ExportFormat.Markdown, SampleChat.Time).Content;

        // Assert
        await Assert.That(content).Contains("> **The assistant asked:** Why?\n>\n> *No answer: The run was stopped before the user answered.*\n");
    }
}

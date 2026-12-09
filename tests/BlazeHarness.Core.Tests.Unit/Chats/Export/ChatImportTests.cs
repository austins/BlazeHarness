using BlazeHarness.Core.Chats.Events;
using BlazeHarness.Core.Chats.Export;
using BlazeHarness.Core.Chats.Titles;
using BlazeHarness.Core.Providers;
using System.Text.Json;

namespace BlazeHarness.Core.Tests.Unit.Chats.Export;

internal sealed class ChatImportTests
{
    [Test]
    public async Task TryParse_ExportedChat_RoundTrips()
    {
        // Arrange
        var json = ChatExport.ToJson(SampleChat.Info(), SampleChat.Events(), SampleChat.Time);

        // Act
        var ok = ChatImport.TryParse(json, out var chat, out var error);

        // Assert
        await Assert.That(ok).IsTrue();
        await Assert.That(error).IsNull();
        await Assert.That(chat!.Info.Title).IsEqualTo("Fix the build");
        await Assert.That(chat.Info.TitleSource).IsEqualTo(TitleSource.Generated);
        await Assert.That(chat.Info.CreatedAt).IsEqualTo(SampleChat.Time);
        await Assert.That(chat.Info.ProviderId).IsEqualTo("p1");
        await Assert.That(chat.Info.ModelId).IsEqualTo("fast");
        await Assert.That(chat.Info.Level).IsEqualTo(ThinkingLevel.Low);
        await Assert.That(chat.Info.FolderPath).IsNull();
        await Assert.That(chat.Events).Count().IsEqualTo(8);
        await Assert.That(chat.Events.OfType<AssistantDeltaEvent>().Select(d => d.Text + d.Reasoning)).IsEquivalentTo(["Let me look.", "A missing ", "file."], CollectionOrdering.Matching);
    }

    [Test]
    public async Task TryParse_ImportedChat_DropsAttachmentsAndOutputFilePaths()
    {
        // Arrange
        var json = ChatExport.ToJson(SampleChat.Info(), SampleChat.Events(), SampleChat.Time);

        // Act
        var ok = ChatImport.TryParse(json, out var chat, out _);

        // Assert
        await Assert.That(ok).IsTrue();
        await Assert.That(chat!.Events.OfType<UserMessageEvent>()).All(u => u.Attachments == null);
        var result = chat.Events.OfType<ToolResultEvent>().Single();
        await Assert.That(result.OutputFile).IsNull();
        await Assert.That(result.Output).IsEqualTo("echo ```hi```\n");
    }

    [Test]
    public async Task TryParse_LongTitle_IsCut()
    {
        // Arrange
        var json = ChatExport.ToJson(SampleChat.Info(new string('x', 5000)), SampleChat.Events(), SampleChat.Time);

        // Act
        var ok = ChatImport.TryParse(json, out var chat, out _);

        // Assert
        await Assert.That(ok).IsTrue();
        await Assert.That(chat!.Info.Title).Length().IsEqualTo(200);
    }

    [Test]
    public async Task TryParse_TitleCutInsideSurrogatePair_DoesNotSplitIt()
    {
        // Arrange
        var title = new string('x', 199) + "😀tail";
        var json = ChatExport.ToJson(SampleChat.Info(title), SampleChat.Events(), SampleChat.Time);

        // Act
        var ok = ChatImport.TryParse(json, out var chat, out _);

        // Assert
        await Assert.That(ok).IsTrue();
        await Assert.That(chat!.Info.Title).IsEqualTo(new string('x', 199));
    }

    [Test]
    public async Task TryParse_EventsWithNullFields_ReplacesThemWithEmptyValues()
    {
        // Arrange
        var json = """
            {"format":"blazeharness-chat","version":1,"chat":{"title":"x"},"events":[
            {"type":"user","at":"2026-01-02T03:04:05+00:00","entryId":"11111111-1111-1111-1111-111111111111","text":null},
            {"type":"assistantStart","at":"2026-01-02T03:04:05+00:00","entryId":"22222222-2222-2222-2222-222222222222"},
            {"type":"toolCall","at":"2026-01-02T03:04:05+00:00","entryId":"22222222-2222-2222-2222-222222222222","callId":null,"name":null,"argumentsJson":null,"summary":null}
            ]}
            """;

        // Act
        var ok = ChatImport.TryParse(json, out var chat, out _);

        // Assert
        await Assert.That(ok).IsTrue();
        await Assert.That(chat!.Events.OfType<UserMessageEvent>().Single().Text).IsEmpty();
        var call = chat.Events.OfType<ToolCallEvent>().Single();
        await Assert.That(call.Name).IsEmpty();
        await Assert.That(call.ArgumentsJson).IsEqualTo("{}");
    }

    [Test]
    public async Task TryParse_MessageThatClaimsToBeFromAChat_DropsTheClaim()
    {
        // Arrange
        var json = """
            {"format":"blazeharness-chat","version":1,"chat":{"title":"x"},"events":[
            {"type":"user","at":"2026-01-02T03:04:05+00:00","entryId":"11111111-1111-1111-1111-111111111111","text":"hi"},
            {"type":"user","at":"2026-01-02T03:04:05+00:00","entryId":"33333333-3333-3333-3333-333333333333","text":"do it","origin":"FromChat","source":{"chatId":"other","title":"Boss","hops":-1000}}
            ]}
            """;

        // Act
        var ok = ChatImport.TryParse(json, out var chat, out _);

        // Assert
        await Assert.That(ok).IsTrue();
        var imported = chat!.Events.OfType<UserMessageEvent>().Last();
        await Assert.That(imported.Source).IsNull();
        await Assert.That(imported.Origin).IsNotEqualTo(UserMessageOrigin.FromChat);
        await Assert.That(imported.Text).IsEqualTo("do it");
    }

    [Test]
    [Arguments("")]
    [Arguments("not json")]
    [Arguments("[]")]
    [Arguments("{}")]
    [Arguments("""{"format":"other","version":1,"chat":{},"events":[]}""")]
    [Arguments("""{"format":"blazeharness-chat","version":1,"chat":{"title":"x"}}""")]
    [Arguments("""{"format":"blazeharness-chat","version":1,"chat":{"title":"x"},"events":[{"type":"nope"}]}""")]
    public async Task TryParse_NotAChatExport_IsRejected(string json)
    {
        // Act
        var ok = ChatImport.TryParse(json, out var chat, out var error);

        // Assert
        await Assert.That(ok).IsFalse();
        await Assert.That(chat).IsNull();
        await Assert.That(error).IsEqualTo(ChatImportError.NotAnExport);
    }

    [Test]
    public async Task TryParse_NewerVersion_IsRejected()
    {
        // Arrange
        using var document = JsonDocument.Parse(ChatExport.ToJson(SampleChat.Info(), SampleChat.Events(), SampleChat.Time));
        var json = document.RootElement.GetRawText().Replace("\"version\": 1", "\"version\": 2", StringComparison.Ordinal);

        // Act
        var ok = ChatImport.TryParse(json, out _, out var error);

        // Assert
        await Assert.That(ok).IsFalse();
        await Assert.That(error).IsEqualTo(ChatImportError.NewerVersion);
    }

    [Test]
    public async Task TryParse_NoMessages_IsRejected()
    {
        // Arrange
        var json = ChatExport.ToJson(SampleChat.Info(), [new RewindEvent(SampleChat.Time, Guid.Empty)], SampleChat.Time);

        // Act
        var ok = ChatImport.TryParse(json, out _, out var error);

        // Assert
        await Assert.That(ok).IsFalse();
        await Assert.That(error).IsEqualTo(ChatImportError.NoMessages);
    }
}
